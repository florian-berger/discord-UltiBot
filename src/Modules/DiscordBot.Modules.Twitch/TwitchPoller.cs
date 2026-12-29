using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Twitch.Api;
using DiscordBot.Modules.Twitch.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Modules.Twitch;

public sealed class TwitchPollJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger<TwitchPollJob> logger)
    : PeriodicJob(scopes, gateway, time, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(60);

    protected override Task RunAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<TwitchPoller>().RunAsync(cancellationToken);
}

/// <summary>Whether the last check worked, for the website.</summary>
public sealed class TwitchStatus
{
    public Error? LastError { get; set; }
}

/// <summary>
/// Checks who is live and posts notifications. All progress is in the database, so nobody is notified again after a
/// restart.
/// </summary>
public sealed partial class TwitchPoller(
    IDbContextFactory<TwitchDbContext> contexts,
    IModuleStateService modules,
    IGatewayStatus gateway,
    IGuildDirectory guilds,
    IDiscordPublisher publisher,
    ITwitchApi twitch,
    TwitchMessages messages,
    TwitchStatus status,
    TimeProvider time,
    ILogger<TwitchPoller> logger)
{
    /// <summary>After this time, a notification is no longer useful.</summary>
    public static readonly TimeSpan MaxDelay = TimeSpan.FromHours(1);

    /// <summary>Between two attempts, if someone has to change something in Discord first.</summary>
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMinutes(10);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var guildIds = await modules.GetEnabledGuildsAsync(TwitchModule.Id, cancellationToken);
        List<string> observed;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            observed = await context.Streamers
                .Where(streamer => context.Subscriptions.Any(subscription =>
                    subscription.StreamerId == streamer.Id && !subscription.Paused
                    && guildIds.Contains(subscription.GuildId)))
                .OrderBy(streamer => streamer.Id)
                .Select(streamer => streamer.TwitchUserId)
                .ToListAsync(cancellationToken);
        }

        Error? error = null;
        foreach (var userIds in observed.Chunk(ITwitchApi.MaxIds))
        {
            var live = await twitch.GetLiveStreamsAsync(userIds, cancellationToken);
            if (!live.Succeeded)
            {
                // Nothing is known about these streamers now, so their last state is kept.
                error = live.Error;
                continue;
            }

            var streams = await SaveAsync(userIds, live.Value, cancellationToken);
            // Without a connection, the notifications are posted by one of the next runs.
            if (gateway.IsConnected)
            {
                await NotifyAsync(guildIds, streams, cancellationToken);
            }
        }

        status.LastError = error;
    }

    /// <returns>The current streams by the ID of the streamer in the database.</returns>
    private async Task<Dictionary<long, LiveStream>> SaveAsync(
        string[] userIds, IReadOnlyList<LiveStream> live, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var streamers = await context.Streamers
            .Where(streamer => userIds.Contains(streamer.TwitchUserId))
            .ToListAsync(cancellationToken);
        var streams = new Dictionary<long, LiveStream>();
        var started = new List<Streamer>();
        foreach (var streamer in streamers)
        {
            if (live.FirstOrDefault(stream => stream.UserId == streamer.TwitchUserId) is not { } stream)
            {
                streamer.IsLive = false;
                continue;
            }

            if (streamer.SetLive(stream, now))
            {
                started.Add(streamer);
            }

            // Not for an outdated answer.
            if (streamer.LastStreamId == stream.Id)
            {
                streams[streamer.Id] = stream;
            }
        }

        // Saved before the profile images are loaded, which may fail.
        await context.SaveChangesAsync(cancellationToken);
        if (started.Count > 0
            && (await twitch.GetUsersAsync([.. started.Select(streamer => streamer.TwitchUserId)], cancellationToken))
                .Value is { } users)
        {
            foreach (var user in users)
            {
                started.Single(streamer => streamer.TwitchUserId == user.Id).ProfileImageUrl = user.ImageUrl;
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        return streams;
    }

    private async Task NotifyAsync(
        IReadOnlyList<ulong> guildIds, Dictionary<long, LiveStream> streams, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var earliestStart = now - MaxDelay;
        var liveIds = streams.Keys.ToList();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var pending = await (
            from subscription in context.Subscriptions.AsNoTracking()
            join streamer in context.Streamers.AsNoTracking() on subscription.StreamerId equals streamer.Id
            where liveIds.Contains(streamer.Id) && guildIds.Contains(subscription.GuildId) && !subscription.Paused
                && subscription.LastSessionId != streamer.SessionId
                && streamer.SessionStartedAt > subscription.ActiveSince && streamer.SessionStartedAt >= earliestStart
                && (subscription.RetryAt == null || subscription.RetryAt <= now)
            orderby subscription.Id
            select new { Subscription = subscription, Streamer = streamer }).ToListAsync(cancellationToken);

        foreach (var item in pending)
        {
            try
            {
                await NotifyAsync(
                    context, item.Subscription, item.Streamer, streams[item.Streamer.Id], cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One server must not stop the others.
                LogCrashed(exception, item.Subscription.Id);
            }
        }
    }

    private async Task NotifyAsync(
        TwitchDbContext context, Subscription subscription, Streamer streamer, LiveStream stream,
        CancellationToken cancellationToken)
    {
        // Deleted roles would appear as "@unknown-role".
        var roleIds = guilds.FindRoles(subscription.GuildId, subscription.ChannelId, subscription.MentionRoleIds)
            ?.Select(role => role.Id).ToList() ?? subscription.MentionRoleIds;
        var sent = await SendAsync(simple: false);
        if (sent.Error?.Code == ErrorCodes.DiscordRejected)
        {
            sent = await SendAsync(simple: true);
        }

        // Not cancelled, because the message is already visible.
        var saved = context.Subscriptions.Where(found => found.Id == subscription.Id);
        if (sent.Succeeded)
        {
            await saved.ExecuteUpdateAsync(
                update => update
                    .SetProperty(found => found.LastSessionId, streamer.SessionId)
                    .SetProperty(found => found.LastError, (string?)null)
                    .SetProperty(found => found.RetryAt, (DateTimeOffset?)null),
                CancellationToken.None);
        }
        else if (PublishErrors.IsPermanent(sent.Error))
        {
            LogFailed(subscription.Id, sent.Error.Code);
            var retryAt = time.GetUtcNow() + _retryDelay;
            // Unless someone has chosen another channel in the meantime.
            await saved.Where(found => found.ChannelId == subscription.ChannelId).ExecuteUpdateAsync(
                update => update
                    .SetProperty(found => found.LastError, sent.Error.Code)
                    .SetProperty(found => found.RetryAt, retryAt),
                CancellationToken.None);
        }

        async Task<Result<ulong>> SendAsync(bool simple) => await publisher.SendAsync(
            subscription.GuildId, subscription.ChannelId,
            await messages.CreateAsync(streamer, stream, subscription, roleIds, simple, cancellationToken),
            cancellationToken: cancellationToken);
    }

    [LoggerMessage(LogLevel.Error, "The notification for subscription {SubscriptionId} could not be posted")]
    private partial void LogCrashed(Exception exception, long subscriptionId);

    [LoggerMessage(LogLevel.Information, "Posting for subscription {SubscriptionId} failed: {Code}")]
    private partial void LogFailed(long subscriptionId, string code);
}
