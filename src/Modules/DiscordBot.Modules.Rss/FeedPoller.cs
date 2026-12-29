using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Fetching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Modules.Rss;

public sealed class FeedPollJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger<FeedPollJob> logger)
    : PeriodicJob(scopes, gateway, time, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(30);

    protected override Task RunAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<FeedPoller>().RunAsync(cancellationToken);
}

/// <summary>Fetches due feeds and posts new entries. All progress is in the database, so a restart loses nothing.</summary>
public sealed partial class FeedPoller(
    IDbContextFactory<RssDbContext> contexts,
    IModuleStateService modules,
    IGatewayStatus gateway,
    IGuildDirectory guilds,
    IDiscordPublisher publisher,
    FeedFetcher fetcher,
    FeedStore store,
    TimeProvider time,
    ILogger<FeedPoller> logger)
{
    public const int MaxPostsPerRun = 5;

    /// <summary>After this many failures in a row, a subscription is paused.</summary>
    public const int MaxFailures = 5;

    private const int ParallelRequests = 5;

    private static readonly TimeSpan _firstRetryDelay = TimeSpan.FromMinutes(10);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var guildIds = await modules.GetEnabledGuildsAsync(RssModule.Id, cancellationToken);
        await ForgetInactiveAsync(guildIds, cancellationToken);
        await Parallel.ForEachAsync(
            await FindDueFeedsAsync(guildIds, cancellationToken),
            new ParallelOptions { MaxDegreeOfParallelism = ParallelRequests, CancellationToken = cancellationToken },
            FetchAsync);

        // Without a connection, entries are collected and posted later.
        if (gateway.IsConnected)
        {
            await DeliverAsync(guildIds, cancellationToken);
        }
    }

    /// <summary>
    /// Whatever is published while a subscription is paused, the module is turned off or the bot has left the server
    /// is not posted later.
    /// </summary>
    private async Task ForgetInactiveAsync(IReadOnlyList<ulong> guildIds, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Subscriptions
            .Where(subscription => subscription.LastItemId != null
                && (subscription.Paused || !guildIds.Contains(subscription.GuildId)))
            .ExecuteUpdateAsync(
                update => update.SetProperty(subscription => subscription.LastItemId, (long?)null), cancellationToken);
    }

    private async Task<List<Feed>> FindDueFeedsAsync(IReadOnlyList<ulong> guildIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var active = context.Subscriptions
            .Where(subscription => !subscription.Paused && guildIds.Contains(subscription.GuildId));
        return await context.Feeds.AsNoTracking()
            .Where(feed =>
                (feed.NextPollAt <= now && active.Any(subscription => subscription.FeedId == feed.Id))
                // Resumed subscriptions need their new position soon, so that as little as possible is skipped.
                || (feed.FailureCount == 0 && active.Any(
                    subscription => subscription.FeedId == feed.Id && subscription.LastItemId == null)))
            .OrderBy(feed => feed.NextPollAt)
            .ToListAsync(cancellationToken);
    }

    private async ValueTask FetchAsync(Feed due, CancellationToken cancellationToken)
    {
        try
        {
            var result = await fetcher.FetchAsync(due.Url, due.ETag, due.LastModified, cancellationToken);
            await SaveAsync(due.Url, result, cancellationToken);
            if (result.Error is not null)
            {
                LogFetchFailed(due.Id, result.Error.Code, due.FailureCount + 1);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One feed must not stop the others.
            LogFetchCrashed(exception, due.Id);
            await SaveAsync(due.Url, new FetchResult(Error: new Error(ErrorCodes.Unexpected)), cancellationToken);
        }
    }

    private async Task SaveAsync(string url, FetchResult result, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await FeedStore.LockAsync(context, url, cancellationToken) is { } feed)
        {
            await store.ApplyAsync(context, feed, result, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task DeliverAsync(IReadOnlyList<ulong> guildIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var pending = await context.Subscriptions.AsNoTracking()
            .Where(subscription => !subscription.Paused && guildIds.Contains(subscription.GuildId)
                && (subscription.RetryAt == null || subscription.RetryAt <= now)
                && context.FeedItems.Any(item =>
                    item.FeedId == subscription.FeedId && item.Id > subscription.LastItemId))
            .OrderBy(subscription => subscription.Id)
            .ToListAsync(cancellationToken);

        foreach (var subscription in pending)
        {
            try
            {
                await DeliverAsync(context, subscription, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogDeliveryCrashed(exception, subscription.Id);
            }
        }
    }

    private async Task DeliverAsync(RssDbContext context, Subscription subscription, CancellationToken cancellationToken)
    {
        var feed = await context.Feeds.AsNoTracking()
            .SingleAsync(found => found.Id == subscription.FeedId, cancellationToken);
        var items = await context.FeedItems.AsNoTracking()
            .Where(item => item.FeedId == feed.Id && item.Id > subscription.LastItemId)
            .OrderBy(item => item.Id)
            .Take(MaxPostsPerRun)
            .ToListAsync(cancellationToken);

        var position = subscription.LastItemId;
        foreach (var item in items)
        {
            var sent = await SendAsync(subscription, feed, item, cancellationToken);
            if (!sent.Succeeded && sent.Error.Code == ErrorCodes.DiscordRejected)
            {
                // Trying again would never work and would hold back all later entries.
                LogRejected(item.Id, subscription.Id);
            }
            else if (!sent.Succeeded)
            {
                if (PublishErrors.IsPermanent(sent.Error))
                {
                    await SaveFailureAsync(context, subscription, sent.Error);
                }

                return;
            }

            // Not cancelled, because the message is already visible. If the subscription was paused, resumed or
            // removed in the meantime, nothing is changed and the rest is left to the next run.
            var saved = await context.Subscriptions
                .Where(found => found.Id == subscription.Id && found.LastItemId == position && !found.Paused
                    && found.ChannelId == subscription.ChannelId)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(found => found.LastItemId, item.Id)
                        .SetProperty(found => found.FailureCount, 0)
                        .SetProperty(found => found.LastError, (string?)null)
                        .SetProperty(found => found.RetryAt, (DateTimeOffset?)null),
                    CancellationToken.None);
            if (saved == 0)
            {
                return;
            }

            position = item.Id;
        }
    }

    private async Task<Result> SendAsync(
        Subscription subscription, Feed feed, FeedItem item, CancellationToken cancellationToken)
    {
        // Deleted roles would appear as "@unknown-role".
        var roleIds = guilds.FindRoles(subscription.GuildId, subscription.ChannelId, subscription.MentionRoleIds)
            ?.Select(role => role.Id).ToList() ?? subscription.MentionRoleIds;
        var sent = await publisher.SendAsync(
            subscription.GuildId, subscription.ChannelId,
            FeedMessages.Create(feed, item, time.GetUtcNow(), subscription.GuildId, roleIds),
            cancellationToken: cancellationToken);
        if (sent.Error?.Code == ErrorCodes.DiscordRejected)
        {
            sent = await publisher.SendAsync(
                subscription.GuildId, subscription.ChannelId,
                FeedMessages.Create(feed, item, time.GetUtcNow(), subscription.GuildId, roleIds, simple: true),
                cancellationToken: cancellationToken);
        }

        return sent.Succeeded ? Result.Success : sent.Error;
    }

    private async Task SaveFailureAsync(RssDbContext context, Subscription subscription, Error error)
    {
        var failures = subscription.FailureCount + 1;
        // Leaves an administrator some time to correct the permissions.
        var retryAt = time.GetUtcNow() + (_firstRetryDelay * Math.Pow(2, failures - 1));
        await context.Subscriptions
            .Where(found => found.Id == subscription.Id && found.ChannelId == subscription.ChannelId && !found.Paused)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(found => found.FailureCount, failures)
                    .SetProperty(found => found.LastError, error.Code)
                    .SetProperty(found => found.RetryAt, retryAt)
                    .SetProperty(found => found.Paused, failures >= MaxFailures),
                CancellationToken.None);
        LogDeliveryFailed(subscription.Id, error.Code, failures);
    }

    [LoggerMessage(LogLevel.Information, "Feed {FeedId} could not be read: {Code} (failure {Count})")]
    private partial void LogFetchFailed(long feedId, string code, int count);

    [LoggerMessage(LogLevel.Error, "Feed {FeedId} could not be processed")]
    private partial void LogFetchCrashed(Exception exception, long feedId);

    [LoggerMessage(LogLevel.Error, "Entries for subscription {SubscriptionId} could not be posted")]
    private partial void LogDeliveryCrashed(Exception exception, long subscriptionId);

    [LoggerMessage(LogLevel.Warning, "Entry {ItemId} was skipped for subscription {SubscriptionId}, because Discord rejects it")]
    private partial void LogRejected(long itemId, long subscriptionId);

    [LoggerMessage(LogLevel.Information, "Posting for subscription {SubscriptionId} failed: {Code} (failure {Count})")]
    private partial void LogDeliveryFailed(long subscriptionId, string code, int count);
}
