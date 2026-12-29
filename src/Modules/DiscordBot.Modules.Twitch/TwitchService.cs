using System.Globalization;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Twitch.Api;
using DiscordBot.Modules.Twitch.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DiscordBot.Modules.Twitch;

/// <param name="IsLive">False if unknown.</param>
/// <param name="ChannelId">Null if the channel is hidden from the reader or no longer exists.</param>
/// <param name="Roles">Roles to notify, without deleted ones.</param>
/// <param name="Message">Null for the standard text.</param>
/// <param name="Error">Why the last notification could not be posted.</param>
public sealed record SubscriptionInfo(
    long Id, string Name, string Login, bool IsLive, ulong? ChannelId, string? ChannelName,
    IReadOnlyList<MentionableRole> Roles, string? Message, bool Paused, Error? Error);

/// <summary>Everything users can do with streamers, for the website and the commands.</summary>
public sealed class TwitchService(
    IDbContextFactory<TwitchDbContext> contexts,
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IDiscordPublisher publisher,
    IAuditLog auditLog,
    ITwitchApi twitch,
    TwitchMessages messages,
    IOptions<TwitchOptions> options,
    TimeProvider time)
{
    // Twitch lists new streams with a delay. A streamer who seems to be offline may just have started.
    private static readonly TimeSpan _twitchDelay = TimeSpan.FromMinutes(5);

    // Longer ago, the streamer is no longer checked and may be offline.
    public static readonly TimeSpan MaxLiveAge = TimeSpan.FromMinutes(5);

    /// <summary>Sorted by name. Also contains entries for hidden channels, but without naming the channel.</summary>
    public async Task<Result<IReadOnlyList<SubscriptionInfo>>> GetAllAsync(
        Actor actor, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, TwitchModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var found = await (
            from subscription in context.Subscriptions.AsNoTracking()
            join streamer in context.Streamers.AsNoTracking() on subscription.StreamerId equals streamer.Id
            where subscription.GuildId == actor.GuildId
            select new { Subscription = subscription, Streamer = streamer }).ToListAsync(cancellationToken);
        return found
            .Select(entry => CreateInfo(actor, entry.Subscription, entry.Streamer))
            .OrderBy(info => info.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(info => info.Id)
            .ToList();
    }

    /// <summary>A stream that is already running is not posted.</summary>
    public async Task<Result<SubscriptionInfo>> AddAsync(
        Actor actor, ulong channelId, string? name, IReadOnlyCollection<ulong> roleIds, string? message,
        CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, TwitchModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        var target = CheckTarget(actor, channelId, roleIds, message);
        if (!target.Succeeded)
        {
            return target.Error;
        }

        if (StreamerName.Parse(name) is not { } login)
        {
            return new Error(TwitchErrors.InvalidName);
        }

        // Before the transaction, so that a slow answer does not block anything.
        var user = await twitch.FindUserAsync(login, cancellationToken);
        if (!user.Succeeded)
        {
            return user.Error;
        }

        var live = await twitch.GetLiveStreamsAsync([user.Value.Id], cancellationToken);
        if (!live.Succeeded)
        {
            return live.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        // One after the other within a guild, so that the limit is reliable.
        await context.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({(long)actor.GuildId})", cancellationToken);
        if (await context.Subscriptions.AnyAsync(
                subscription => subscription.ChannelId == channelId && context.Streamers.Any(streamer =>
                    streamer.Id == subscription.StreamerId && streamer.TwitchUserId == user.Value.Id),
                cancellationToken))
        {
            return new Error(TwitchErrors.AlreadyAdded);
        }

        if (await context.Subscriptions.CountAsync(
                subscription => subscription.GuildId == actor.GuildId, cancellationToken)
            >= options.Value.MaxStreamersPerGuild)
        {
            return new Error(TwitchErrors.TooManyStreamers, options.Value.MaxStreamersPerGuild);
        }

        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO twitch.streamers (twitch_user_id, login, display_name, profile_image_url, is_live)
            VALUES ({user.Value.Id}, {user.Value.Login}, {user.Value.Name}, {user.Value.ImageUrl}, FALSE)
            ON CONFLICT (twitch_user_id) DO UPDATE SET
                login = excluded.login, display_name = excluded.display_name,
                profile_image_url = excluded.profile_image_url
            """,
            cancellationToken);
        var saved = await context.Streamers.SingleAsync(
            streamer => streamer.TwitchUserId == user.Value.Id, cancellationToken);
        var now = time.GetUtcNow();
        var activeSince = now - _twitchDelay;
        if (live.Value is [var stream, ..])
        {
            saved.SetLive(stream, now);
            // The clocks may differ slightly.
            activeSince = stream.StartedAt > now ? stream.StartedAt : now;
        }

        var added = new Subscription
        {
            StreamerId = saved.Id,
            GuildId = actor.GuildId,
            ChannelId = channelId,
            MentionRoleIds = [.. roleIds.Distinct()],
            Message = Clean(message),
            ActiveSince = activeSince,
            CreatedBy = actor.UserId,
            CreatedAt = now,
        };
        context.Subscriptions.Add(added);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await RecordAsync(actor, "twitch.streamer.added", saved, channelId, added.MentionRoleIds);
        return CreateInfo(actor, added, saved);
    }

    public Task<Result> RemoveAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "twitch.streamer.removed", async (context, subscription, _) =>
        {
            context.Subscriptions.Remove(subscription);
            await context.SaveChangesAsync(cancellationToken);
            return Result.Success;
        }, cancellationToken);

    public Task<Result> PauseAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "twitch.streamer.paused", async (context, subscription, _) =>
        {
            subscription.Paused = true;
            await context.SaveChangesAsync(cancellationToken);
            return Result.Success;
        }, cancellationToken);

    /// <summary>A stream that started during the pause is skipped.</summary>
    public Task<Result> ResumeAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "twitch.streamer.resumed", async (context, subscription, _) =>
        {
            var channel = guilds.CheckPostable(actor, subscription.ChannelId);
            if (!channel.Succeeded)
            {
                return channel.Error;
            }

            if (subscription.Paused)
            {
                subscription.Paused = false;
                subscription.ActiveSince = time.GetUtcNow();
                ClearError(subscription);
                await context.SaveChangesAsync(cancellationToken);
            }

            return Result.Success;
        }, cancellationToken);

    /// <summary>Changes the channel, the roles to notify and the text.</summary>
    public Task<Result> EditAsync(
        Actor actor, long id, ulong channelId, IReadOnlyCollection<ulong> roleIds, string? message,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "twitch.streamer.changed", async (context, subscription, _) =>
        {
            var target = CheckTarget(actor, channelId, roleIds, message);
            if (!target.Succeeded)
            {
                return target;
            }

            if (subscription.ChannelId != channelId)
            {
                // The error belonged to the old channel.
                ClearError(subscription);
            }

            subscription.ChannelId = channelId;
            subscription.MentionRoleIds = [.. roleIds.Distinct()];
            subscription.Message = Clean(message);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return Result.Success;
            }
            catch (DbUpdateException exception) when (
                exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return new Error(TwitchErrors.AlreadyAdded);
            }
        }, cancellationToken);

    /// <summary>
    /// Posts what a notification looks like, with the current stream if there is one. Notifies nobody, because the
    /// actor may not be allowed to mention the roles.
    /// </summary>
    public Task<Result> SendTestAsync(Actor actor, long id, CancellationToken cancellationToken = default) =>
        ChangeAsync(actor, id, "twitch.streamer.tested", async (_, subscription, streamer) =>
        {
            var channel = guilds.CheckPostable(actor, subscription.ChannelId);
            if (!channel.Succeeded)
            {
                return channel.Error;
            }

            var live = await twitch.GetLiveStreamsAsync([streamer.TwitchUserId], cancellationToken);
            if (!live.Succeeded)
            {
                return live.Error;
            }

            var roles = guilds.FindRoles(actor.GuildId, subscription.ChannelId, subscription.MentionRoleIds) ?? [];
            var message = await messages.CreateAsync(
                streamer, live.Value.Count > 0 ? live.Value[0] : null, subscription, [.. roles.Select(role => role.Id)],
                cancellationToken: cancellationToken);
            var sent = await publisher.SendAsync(
                actor.GuildId, subscription.ChannelId, message with { Mentions = null },
                cancellationToken: cancellationToken);
            return sent.Succeeded ? Result.Success : sent.Error;
        }, cancellationToken);

    private Result CheckTarget(Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds, string? message)
    {
        var channel = guilds.CheckPostable(actor, channelId);
        if (!channel.Succeeded)
        {
            return channel.Error;
        }

        return Clean(message)?.Length > TwitchMessages.MaxTextLength
            ? new Error(TwitchErrors.MessageTooLong, TwitchMessages.MaxTextLength)
            : guilds.CheckMentionable(actor, channelId, roleIds);
    }

    private async Task<Result> ChangeAsync(
        Actor actor, long id, string action, Func<TwitchDbContext, Subscription, Streamer, Task<Result>> change,
        CancellationToken cancellationToken)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, TwitchModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var subscription = await context.Subscriptions.SingleOrDefaultAsync(
            found => found.Id == id && found.GuildId == actor.GuildId, cancellationToken);
        if (subscription is null)
        {
            return new Error(TwitchErrors.SubscriptionNotFound);
        }

        var streamer = await context.Streamers.AsNoTracking()
            .SingleAsync(found => found.Id == subscription.StreamerId, cancellationToken);
        var result = await change(context, subscription, streamer);
        if (result.Succeeded)
        {
            await RecordAsync(
                actor, action, streamer, subscription.ChannelId,
                action == "twitch.streamer.changed" ? subscription.MentionRoleIds : []);
        }

        return result;
    }

    private static void ClearError(Subscription subscription)
    {
        subscription.LastError = null;
        subscription.RetryAt = null;
    }

    private static string? Clean(string? message) =>
        string.IsNullOrWhiteSpace(message) ? null : message.ReplaceLineEndings("\n").Trim();

    private SubscriptionInfo CreateInfo(Actor actor, Subscription subscription, Streamer streamer)
    {
        var channel = guilds.FindVisibleChannel(actor, subscription.ChannelId);
        return new SubscriptionInfo(
            subscription.Id, streamer.DisplayName, streamer.Login,
            streamer.IsLive && streamer.LastLiveAt > time.GetUtcNow() - MaxLiveAge, channel?.Id, channel?.Name,
            guilds.FindRoles(actor.GuildId, subscription.ChannelId, subscription.MentionRoleIds) ?? [],
            subscription.Message, subscription.Paused, subscription.LastError is { } code ? new Error(code) : null);
    }

    // Not cancelled, because the change has already happened.
    private Task RecordAsync(
        Actor actor, string action, Streamer streamer, ulong channelId, IReadOnlyCollection<ulong> roleIds) =>
        auditLog.RecordAsync(
            actor, action,
            new
            {
                channel = channelId.ToString(CultureInfo.InvariantCulture),
                title = streamer.DisplayName,
                notified = roleIds.Select(id => id.ToString(CultureInfo.InvariantCulture)),
            },
            CancellationToken.None);
}
