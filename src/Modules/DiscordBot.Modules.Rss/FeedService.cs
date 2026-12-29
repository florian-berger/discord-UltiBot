using System.Globalization;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Fetching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DiscordBot.Modules.Rss;

/// <param name="ChannelId">Null if the channel is hidden from the reader or no longer exists.</param>
/// <param name="Roles">Roles to notify, without deleted ones.</param>
/// <param name="Error">Why the feed cannot be read, or why nothing can be posted in the channel.</param>
public sealed record SubscriptionInfo(
    long Id, string Name, string Url, string? SiteUrl, ulong? ChannelId, string? ChannelName,
    IReadOnlyList<MentionableRole> Roles, bool Paused, Error? Error);

/// <summary>Everything users can do with feeds, for the website and the commands.</summary>
public sealed class FeedService(
    IDbContextFactory<RssDbContext> contexts,
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IDiscordPublisher publisher,
    IAuditLog auditLog,
    FeedFetcher fetcher,
    FeedStore store,
    IOptions<RssOptions> options,
    TimeProvider time)
{
    /// <summary>Sorted by name. Also contains feeds in hidden channels, but without naming the channel.</summary>
    public async Task<Result<IReadOnlyList<SubscriptionInfo>>> GetAllAsync(
        Actor actor, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RssModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var found = await (
            from subscription in context.Subscriptions.AsNoTracking()
            join feed in context.Feeds.AsNoTracking() on subscription.FeedId equals feed.Id
            where subscription.GuildId == actor.GuildId
            select new { Subscription = subscription, Feed = feed }).ToListAsync(cancellationToken);
        return found
            .Select(entry => CreateInfo(actor, entry.Subscription, entry.Feed))
            .OrderBy(info => info.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(info => info.Id)
            .ToList();
    }

    /// <summary>Reads the feed immediately, so that the user learns about problems. Existing entries are not posted.</summary>
    public async Task<Result<SubscriptionInfo>> AddAsync(
        Actor actor, ulong channelId, string? url, IReadOnlyCollection<ulong> roleIds,
        CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(actor, channelId, roleIds, cancellationToken);
        if (!access.Succeeded)
        {
            return access.Error;
        }

        if (FeedUrl.Normalize(url) is not { } address)
        {
            return new Error(RssErrors.InvalidUrl);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await CheckNewAsync(context, actor.GuildId, channelId, address, cancellationToken) is { } problem)
        {
            return problem;
        }

        // Before the transaction, so that a slow server does not block anything.
        var fetched = await fetcher.FetchAsync(address, null, null, cancellationToken);
        if (fetched.Error is not null)
        {
            return fetched.Error;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        // One after the other within a guild, so that the limit is reliable.
        await context.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({(long)actor.GuildId})", cancellationToken);
        if (await CheckNewAsync(context, actor.GuildId, channelId, address, cancellationToken) is { } newProblem)
        {
            return newProblem;
        }

        await store.CreateIfMissingAsync(context, address, cancellationToken);
        if (await FeedStore.LockAsync(context, address, cancellationToken) is not { } feed)
        {
            return new Error(ErrorCodes.Unexpected);
        }

        await store.ApplyAsync(context, feed, fetched, cancellationToken);
        var subscription = new Subscription
        {
            FeedId = feed.Id,
            GuildId = actor.GuildId,
            ChannelId = channelId,
            MentionRoleIds = [.. roleIds.Distinct()],
            LastItemId = await FeedStore.GetNewestItemIdAsync(context, feed.Id, cancellationToken),
            CreatedBy = actor.UserId,
            CreatedAt = time.GetUtcNow(),
        };
        context.Subscriptions.Add(subscription);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await RecordAsync(actor, "rss.feed.added", feed, channelId, subscription.MentionRoleIds);
        return CreateInfo(actor, subscription, feed);
    }

    public Task<Result> RemoveAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "rss.feed.removed", async (context, subscription, _) =>
        {
            context.Subscriptions.Remove(subscription);
            await context.SaveChangesAsync(cancellationToken);
            return Result.Success;
        }, cancellationToken);

    public Task<Result> PauseAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "rss.feed.paused", async (context, subscription, _) =>
        {
            subscription.Paused = true;
            await context.SaveChangesAsync(cancellationToken);
            return Result.Success;
        }, cancellationToken);

    /// <summary>Entries published during the pause are skipped.</summary>
    public Task<Result> ResumeAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "rss.feed.resumed", async (context, subscription, _) =>
        {
            var channel = guilds.CheckPostable(actor, subscription.ChannelId);
            if (!channel.Succeeded)
            {
                return channel.Error;
            }

            Reactivate(subscription);
            await context.SaveChangesAsync(cancellationToken);
            return Result.Success;
        }, cancellationToken);

    /// <summary>Changes the channel and the roles to notify.</summary>
    public Task<Result> EditAsync(
        Actor actor, long id, ulong channelId, IReadOnlyCollection<ulong> roleIds,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "rss.feed.changed", async (context, subscription, _) =>
        {
            var target = CheckTarget(actor, channelId, roleIds);
            if (!target.Succeeded)
            {
                return target;
            }

            var isOtherChannel = subscription.ChannelId != channelId;
            subscription.ChannelId = channelId;
            subscription.MentionRoleIds = [.. roleIds.Distinct()];
            if (isOtherChannel && subscription.LastError is not null)
            {
                // The error belonged to the old channel, also if it has led to a pause.
                if (subscription.Paused)
                {
                    Reactivate(subscription);
                }

                ClearError(subscription);
            }

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return Result.Success;
            }
            catch (DbUpdateException exception) when (
                exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return new Error(RssErrors.AlreadyAdded);
            }
        }, cancellationToken);

    /// <summary>
    /// Posts the newest entry again, without influence on what is posted later. Notifies nobody, because the entry is
    /// not new and the actor may not be allowed to mention the roles.
    /// </summary>
    public Task<Result> SendTestAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "rss.feed.tested", async (context, subscription, feed) =>
        {
            var channel = guilds.CheckPostable(actor, subscription.ChannelId);
            if (!channel.Succeeded)
            {
                return channel.Error;
            }

            var item = await context.FeedItems.AsNoTracking()
                .Where(item => item.FeedId == feed.Id)
                .OrderByDescending(item => item.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (item is null)
            {
                return new Error(RssErrors.NoEntries);
            }

            var roles = guilds.FindRoles(actor.GuildId, subscription.ChannelId, subscription.MentionRoleIds) ?? [];
            var message = FeedMessages.Create(
                feed, item, time.GetUtcNow(), actor.GuildId, [.. roles.Select(role => role.Id)]);
            var sent = await publisher.SendAsync(
                actor.GuildId, subscription.ChannelId, message with { Mentions = null },
                cancellationToken: cancellationToken);
            return sent.Succeeded ? Result.Success : sent.Error;
        }, cancellationToken);

    private async Task<Result> CheckAccessAsync(
        Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds, CancellationToken cancellationToken)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RssModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        return CheckTarget(actor, channelId, roleIds);
    }

    private Result CheckTarget(Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds)
    {
        var channel = guilds.CheckPostable(actor, channelId);
        return channel.Succeeded ? guilds.CheckMentionable(actor, channelId, roleIds) : channel.Error;
    }

    private async Task<Error?> CheckNewAsync(
        RssDbContext context, ulong guildId, ulong channelId, string url, CancellationToken cancellationToken)
    {
        if (await context.Subscriptions.AnyAsync(
                subscription => subscription.ChannelId == channelId
                    && context.Feeds.Any(feed => feed.Id == subscription.FeedId && feed.Url == url),
                cancellationToken))
        {
            return new Error(RssErrors.AlreadyAdded);
        }

        var count = await context.Subscriptions.CountAsync(
            subscription => subscription.GuildId == guildId, cancellationToken);
        return count >= options.Value.MaxFeedsPerGuild
            ? new Error(RssErrors.TooManyFeeds, options.Value.MaxFeedsPerGuild)
            : null;
    }

    private async Task<Result> ChangeAsync(
        Actor actor, long id, string action, Func<RssDbContext, Subscription, Feed, Task<Result>> change,
        CancellationToken cancellationToken)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RssModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var subscription = await context.Subscriptions.SingleOrDefaultAsync(
            found => found.Id == id && found.GuildId == actor.GuildId, cancellationToken);
        if (subscription is null)
        {
            return new Error(RssErrors.FeedNotFound);
        }

        var feed = await context.Feeds.AsNoTracking()
            .SingleAsync(found => found.Id == subscription.FeedId, cancellationToken);
        var result = await change(context, subscription, feed);
        if (result.Succeeded)
        {
            await RecordAsync(
                actor, action, feed, subscription.ChannelId,
                action == "rss.feed.changed" ? subscription.MentionRoleIds : []);
        }

        return result;
    }

    private static void Reactivate(Subscription subscription)
    {
        subscription.Paused = false;
        subscription.LastItemId = null;
        ClearError(subscription);
    }

    private static void ClearError(Subscription subscription)
    {
        subscription.FailureCount = 0;
        subscription.LastError = null;
        subscription.RetryAt = null;
    }

    private SubscriptionInfo CreateInfo(Actor actor, Subscription subscription, Feed feed)
    {
        var channel = guilds.FindVisibleChannel(actor, subscription.ChannelId);
        var error = subscription.LastError is { } channelError ? new Error(channelError)
            : feed.LastError is { } feedError
                ? feed.LastErrorStatus is { } status ? new Error(feedError, status) : new Error(feedError)
            : null;
        return new SubscriptionInfo(
            subscription.Id, FeedMessages.GetName(feed), feed.Url, feed.SiteUrl, channel?.Id, channel?.Name,
            guilds.FindRoles(actor.GuildId, subscription.ChannelId, subscription.MentionRoleIds) ?? [],
            subscription.Paused, error);
    }

    // Not cancelled, because the change has already happened.
    private Task RecordAsync(
        Actor actor, string action, Feed feed, ulong channelId, IReadOnlyCollection<ulong> roleIds) => auditLog.RecordAsync(
        actor, action,
        new
        {
            channel = channelId.ToString(CultureInfo.InvariantCulture),
            title = FeedMessages.GetName(feed),
            notified = roleIds.Select(id => id.ToString(CultureInfo.InvariantCulture)),
        },
        CancellationToken.None);
}
