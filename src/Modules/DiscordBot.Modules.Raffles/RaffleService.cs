using System.Globalization;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiscordBot.Modules.Raffles;

/// <param name="Url">The message in Discord.</param>
public sealed record RaffleInfo(
    long Id, string Name, ulong ChannelId, string ChannelName, string? Url, RaffleStatus Status, DateTimeOffset EndsAt,
    int WinnerCount, int Entries);

/// <param name="PageCount">At least 1.</param>
public sealed record RaffleList(IReadOnlyList<RaffleInfo> Raffles, int PageCount);

/// <param name="ReplacedAt">Set if someone else was drawn instead.</param>
public sealed record WinnerInfo(ulong UserId, string Name, DateTimeOffset DrawnAt, DateTimeOffset? ReplacedAt);

/// <param name="Name">When entering. Null if it was not saved.</param>
public sealed record ParticipantInfo(ulong UserId, string? Name, DateTimeOffset EnteredAt);

/// <param name="PageCount">At least 1.</param>
public sealed record ParticipantList(IReadOnlyList<ParticipantInfo> Participants, int PageCount);

/// <param name="Error">Why the winners could not be announced in Discord.</param>
public sealed record RaffleDetails(
    RaffleInfo Info, string Description, string? ImageUrl, DateTimeOffset CreatedAt, IReadOnlyList<WinnerInfo> Winners,
    Error? Error);

/// <summary>
/// Everything module users can do with raffles, for the website and the commands. Raffles in channels that are hidden
/// from the actor do not exist for them, because their content would be revealed.
/// </summary>
public sealed class RaffleService(
    IDbContextFactory<RafflesDbContext> contexts,
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IGuildSettings settings,
    IDiscordPublisher publisher,
    IAuditLog auditLog,
    RaffleMessages messages,
    RaffleDrawer drawer,
    RafflePoster poster,
    IOptions<RafflesOptions> options,
    TimeProvider time)
{
    public const int PageSize = 10;
    public const int ParticipantPageSize = 25;

    // Some are left out afterwards, because they have no winners to replace.
    private const int SuggestionCount = 50;

    /// <summary>May the actor create a raffle in this channel? Asked before a form is opened, and again when creating.</summary>
    public async Task<Result> CheckAccessAsync(
        Actor actor, ulong channelId, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RafflesModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        var channel = guilds.CheckPostable(actor, channelId);
        return channel.Succeeded ? Result.Success : channel.Error;
    }

    public async Task<Result<RaffleInfo>> CreateAsync(
        Actor actor, ulong channelId, RaffleInput input, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(actor, channelId, cancellationToken);
        if (!access.Succeeded)
        {
            return access.Error;
        }

        var now = time.GetUtcNow();
        var validation = input.Validate(now, (await settings.GetAsync(actor.GuildId, cancellationToken)).TimeZone);
        if (!validation.Succeeded)
        {
            return validation.Error;
        }

        var content = validation.Value;
        var raffle = new Raffle
        {
            GuildId = actor.GuildId,
            ChannelId = channelId,
            Name = content.Name,
            Description = content.Description,
            ImageUrl = content.ImageUrl,
            WinnerCount = content.WinnerCount,
            EndsAt = content.EndsAt,
            Status = RaffleStatus.Pending,
            DisplayedEntries = 0,
            CreatedBy = actor.UserId,
            CreatedAt = now,
        };

        // Saved first, because the button in the message contains the ID.
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            // One after the other within a guild, so that the limit is reliable.
            await context.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock({(long)actor.GuildId})", cancellationToken);
            var active = await context.Raffles.CountAsync(
                found => found.GuildId == actor.GuildId
                    && (found.Status == RaffleStatus.Pending || found.Status == RaffleStatus.Active),
                cancellationToken);
            if (active >= options.Value.MaxActivePerGuild)
            {
                return new Error(RaffleErrors.TooManyRaffles, options.Value.MaxActivePerGuild);
            }

            context.Raffles.Add(raffle);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var message = await publisher.SendAsync(
            actor.GuildId, channelId, await messages.CreateRaffleAsync(raffle, 0, [], cancellationToken),
            cancellationToken: cancellationToken);

        // From here on, nothing is cancelled, because the message may already be visible.
        if (!message.Succeeded)
        {
            context.Raffles.Remove(raffle);
            await context.SaveChangesAsync(CancellationToken.None);
            return message.Error;
        }

        raffle.MessageId = message.Value;
        raffle.Status = RaffleStatus.Active;
        await context.SaveChangesAsync(CancellationToken.None);
        await RecordAsync(actor, "raffles.created", raffle);
        return CreateInfo(raffle, guilds.FindVisibleChannel(actor, channelId)?.Name ?? "", 0);
    }

    /// <summary>Running raffles by their end, finished ones with the newest first.</summary>
    /// <param name="search">Part of the name. Also returns more results at once, for the suggestions in Discord.</param>
    /// <param name="page">Starts at 1. Running raffles are always on a single page.</param>
    public async Task<Result<RaffleList>> GetListAsync(
        Actor actor, bool finished, int page = 1, string? search = null,
        CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RafflesModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var raffles = context.Raffles.AsNoTracking().Where(raffle => raffle.GuildId == actor.GuildId);
        raffles = finished
            ? raffles.Where(raffle => raffle.Status == RaffleStatus.Completed || raffle.Status == RaffleStatus.Cancelled)
            : raffles.Where(raffle => raffle.Status == RaffleStatus.Active || raffle.Status == RaffleStatus.Drawn);

        var usedChannels = await raffles.Select(raffle => raffle.ChannelId).Distinct().ToListAsync(cancellationToken);
        var visible = usedChannels
            .Select(id => guilds.FindVisibleChannel(actor, id))
            .OfType<ChannelInfo>()
            .ToDictionary(channel => channel.Id, channel => channel.Name);
        var visibleIds = visible.Keys.ToList();
        raffles = raffles.Where(raffle => visibleIds.Contains(raffle.ChannelId));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var name = search.Trim().ToLowerInvariant();
            raffles = raffles.Where(raffle => raffle.Name.ToLower().Contains(name));
        }

        var pageCount = 1;
        if (finished)
        {
            var pageSize = search is null ? PageSize : SuggestionCount;
            pageCount = Math.Max(1, (await raffles.CountAsync(cancellationToken) + pageSize - 1) / pageSize);
            raffles = raffles
                .OrderByDescending(raffle => raffle.FinishedAt).ThenByDescending(raffle => raffle.Id)
                .Skip((Math.Clamp(page, 1, pageCount) - 1) * pageSize)
                .Take(pageSize);
        }
        else
        {
            raffles = raffles.OrderBy(raffle => raffle.EndsAt).ThenBy(raffle => raffle.Id);
        }

        var found = await raffles
            .Select(raffle => new { Raffle = raffle, Entries = context.Entries.Count(entry => entry.RaffleId == raffle.Id) })
            .ToListAsync(cancellationToken);
        return new RaffleList(
            [.. found.Select(item => CreateInfo(item.Raffle, visible[item.Raffle.ChannelId], item.Entries))], pageCount);
    }

    public async Task<Result<RaffleDetails>> GetDetailsAsync(
        Actor actor, long id, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (raffle, channel) = found.Value;
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var entries = await context.Entries.CountAsync(entry => entry.RaffleId == id, cancellationToken);
        var winners = await context.Winners
            .Where(winner => winner.RaffleId == id)
            .OrderBy(winner => winner.DrawnAt).ThenBy(winner => winner.UserId)
            .Select(winner => new WinnerInfo(winner.UserId, winner.DisplayName, winner.DrawnAt, winner.ReplacedAt))
            .ToListAsync(cancellationToken);
        return new RaffleDetails(
            CreateInfo(raffle, channel.Name, entries), raffle.Description, raffle.ImageUrl, raffle.CreatedAt, winners,
            raffle.LastError is { } code ? new Error(code) : null);
    }

    /// <summary>Everyone who has entered, in the order of entering.</summary>
    /// <param name="page">Starts at 1.</param>
    public async Task<Result<ParticipantList>> GetParticipantsAsync(
        Actor actor, long id, int page = 1, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var entries = context.Entries.Where(entry => entry.RaffleId == id);
        var count = await entries.CountAsync(cancellationToken);
        var pageCount = Math.Max(1, (count + ParticipantPageSize - 1) / ParticipantPageSize);
        var participants = await entries
            .OrderBy(entry => entry.EnteredAt).ThenBy(entry => entry.UserId)
            .Skip((Math.Clamp(page, 1, pageCount) - 1) * ParticipantPageSize)
            .Take(ParticipantPageSize)
            .Select(entry => new ParticipantInfo(entry.UserId, entry.DisplayName, entry.EnteredAt))
            .ToListAsync(cancellationToken);
        return new ParticipantList(participants, pageCount);
    }

    /// <summary>
    /// Ends the raffle and draws immediately. For a raffle whose winners could not be announced, tries that again.
    /// </summary>
    public async Task<Result> EndAsync(Actor actor, long id, CancellationToken cancellationToken = default)
    {
        var found = await FindPostableAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var raffle = found.Value;
        if (raffle.Status == RaffleStatus.Active)
        {
            var drawn = await drawer.DrawAsync(id, endNow: true, cancellationToken);
            if (drawn.Succeeded || drawn.Error.Code == RaffleErrors.DrawPostponed)
            {
                await RecordAsync(actor, "raffles.ended", raffle);
            }

            if (!drawn.Succeeded)
            {
                return drawn;
            }
        }
        else if (raffle.Status != RaffleStatus.Drawn)
        {
            return new Error(RaffleErrors.AlreadyFinished);
        }

        return await AnnounceAsync(id);
    }

    public async Task<Result> CancelAsync(Actor actor, long id, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            // Waits for a draw that is being saved right now.
            var cancelled = await context.Raffles
                .Where(raffle => raffle.Id == id && raffle.Status == RaffleStatus.Active)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(raffle => raffle.Status, RaffleStatus.Cancelled)
                        .SetProperty(raffle => raffle.FinishedAt, time.GetUtcNow())
                        .SetProperty(raffle => raffle.DisplayedEntries, (int?)null),
                    cancellationToken);
            if (cancelled == 0)
            {
                return new Error(RaffleErrors.AlreadyFinished);
            }
        }

        await RecordAsync(actor, "raffles.cancelled", found.Value.Raffle);
        // If this fails, the counter job tries again.
        await poster.RefreshAsync(id, CancellationToken.None);
        return Result.Success;
    }

    /// <param name="winnerId">Who to replace. Can be left out if there is only one winner.</param>
    /// <returns>The name of the new winner.</returns>
    public async Task<Result<string>> RerollAsync(
        Actor actor, long id, ulong? winnerId, CancellationToken cancellationToken = default)
    {
        var found = await FindPostableAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var winner = await drawer.RerollAsync(id, winnerId, cancellationToken);
        if (!winner.Succeeded)
        {
            return winner.Error;
        }

        await RecordAsync(actor, "raffles.rerolled", found.Value);
        var announced = await AnnounceAsync(id);
        return announced.Succeeded ? winner.Value.DisplayName : announced.Error;
    }

    /// <summary>Not cancelled, because the winners are already drawn.</summary>
    private async Task<Result> AnnounceAsync(long id)
    {
        var published = await poster.PublishResultAsync(id, CancellationToken.None);
        if (!published.Succeeded)
        {
            return new Error(RaffleErrors.ResultPostponed);
        }

        await poster.RefreshAsync(id, CancellationToken.None);
        return Result.Success;
    }

    private async Task<Result<(Raffle Raffle, ChannelInfo Channel)>> FindAsync(
        Actor actor, long id, CancellationToken cancellationToken)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, RafflesModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var raffle = await context.Raffles.AsNoTracking().SingleOrDefaultAsync(
            found => found.Id == id && found.GuildId == actor.GuildId && found.Status != RaffleStatus.Pending,
            cancellationToken);
        return raffle is not null && guilds.FindVisibleChannel(actor, raffle.ChannelId) is { } channel
            ? (raffle, channel)
            : new Error(RaffleErrors.NotFound);
    }

    /// <summary>For actions that post a message in the channel.</summary>
    private async Task<Result<Raffle>> FindPostableAsync(Actor actor, long id, CancellationToken cancellationToken)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var channel = guilds.CheckPostable(actor, found.Value.Raffle.ChannelId);
        return channel.Succeeded ? found.Value.Raffle : channel.Error;
    }

    private static RaffleInfo CreateInfo(Raffle raffle, string channelName, int entries) => new(
        raffle.Id, raffle.Name, raffle.ChannelId, channelName,
        raffle.MessageId is { } messageId
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"https://discord.com/channels/{raffle.GuildId}/{raffle.ChannelId}/{messageId}")
            : null,
        raffle.Status, raffle.EndsAt, raffle.WinnerCount, entries);

    // Not cancelled, because the change has already happened.
    private Task RecordAsync(Actor actor, string action, Raffle raffle) => auditLog.RecordAsync(
        actor, action,
        new { channel = raffle.ChannelId.ToString(CultureInfo.InvariantCulture), title = raffle.Name },
        CancellationToken.None);
}
