using DiscordBot.Core.Configuration;
using DiscordBot.Core.Data;
using DiscordBot.Core.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DiscordBot.Core.Guilds;

/// <param name="Name">Null while the guild is unavailable because of a Discord outage.</param>
public sealed record CurrentGuild(ulong Id, string? Name, string? IconHash);

/// <param name="Leave">The guilds the bot has to leave, because new guilds are not allowed.</param>
/// <param name="Joined">Guilds the bot was not in before.</param>
public sealed record Reconciliation(IReadOnlyList<ulong> Leave, IReadOnlyList<ulong> Joined);

/// <summary>
/// Keeps track of the guilds the bot is in and enforces ALLOW_NEW_GUILDS. The gateway calls it one event at a time.
/// </summary>
public sealed partial class GuildMembershipService(
    IDbContextFactory<CoreDbContext> contexts,
    ModuleStateService moduleStates,
    IOptions<BotOptions> options,
    TimeProvider time,
    ILogger<GuildMembershipService> logger)
{
    /// <summary>How long data is kept after the bot has left, in case it is added again.</summary>
    public static readonly TimeSpan RetentionAfterLeaving = TimeSpan.FromDays(30);

    /// <summary>Compares all guilds of the bot with the database after connecting.</summary>
    /// <param name="current">All guilds, including those that are unavailable because of an outage.</param>
    public async Task<Reconciliation> ReconcileAsync(
        IReadOnlyList<CurrentGuild> current, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var known = await context.Guilds.ToDictionaryAsync(guild => guild.GuildId, cancellationToken);
        var state = await context.BotStates.SingleOrDefaultAsync(cancellationToken);
        if (state is null)
        {
            state = new BotState();
            context.BotStates.Add(state);
        }

        // With a new or lost database, all guilds are unknown. The bot must not leave them all.
        var isFirstStart = state.GuildsInitializedAt is null;
        var leave = new List<ulong>();
        var joined = new List<ulong>();

        foreach (var guild in current)
        {
            var wasActive = known.GetValueOrDefault(guild.Id) is { LeftAt: null };
            if (TryAccept(context, known.GetValueOrDefault(guild.Id), guild, isFirstStart))
            {
                if (!wasActive)
                {
                    joined.Add(guild.Id);
                }
            }
            else
            {
                LogRejected(guild.Id);
                leave.Add(guild.Id);
            }
        }

        var currentIds = current.Select(guild => guild.Id).ToHashSet();
        foreach (var guild in known.Values.Where(guild => guild.LeftAt is null && !currentIds.Contains(guild.GuildId)))
        {
            MarkAsLeft(guild);
        }

        state.GuildsInitializedAt ??= time.GetUtcNow();
        await context.SaveChangesAsync(cancellationToken);

        foreach (var id in currentIds.Union(known.Keys))
        {
            moduleStates.Invalidate(id);
        }

        return new Reconciliation(leave, joined);
    }

    /// <returns>False if the bot has to leave the guild again.</returns>
    public async Task<bool> HandleJoinedAsync(CurrentGuild guild, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var known = await context.Guilds.FindAsync([guild.Id], cancellationToken);
        if (!TryAccept(context, known, guild, isFirstStart: false))
        {
            LogRejected(guild.Id);
            return false;
        }

        await context.SaveChangesAsync(cancellationToken);
        moduleStates.Invalidate(guild.Id);
        return true;
    }

    public async Task HandleLeftAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.Guilds.FindAsync([guildId], cancellationToken) is { LeftAt: null } guild)
        {
            MarkAsLeft(guild);
            await context.SaveChangesAsync(cancellationToken);
            moduleStates.Invalidate(guildId);
        }
    }

    /// <summary>Called after the bot has left on request. Discord's leave event may arrive before or after this.</summary>
    public async Task MarkAsRemovedAsync(
        ulong guildId, bool purgeImmediately, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var purgeAt = purgeImmediately ? now : now + RetentionAfterLeaving;
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Guilds.Where(guild => guild.GuildId == guildId).ExecuteUpdateAsync(
            guild => guild
                .SetProperty(known => known.LeftAt, known => known.LeftAt ?? now)
                .SetProperty(known => known.PurgeAt, purgeAt),
            cancellationToken);
        moduleStates.Invalidate(guildId);
        LogLeft(guildId, purgeAt);
    }

    public async Task HandleUpdatedAsync(CurrentGuild guild, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.Guilds.FindAsync([guild.Id], cancellationToken) is { LeftAt: null } known)
        {
            UpdateDetails(known, guild);
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private bool TryAccept(CoreDbContext context, Guild? known, CurrentGuild guild, bool isFirstStart)
    {
        if (known is { LeftAt: null })
        {
            UpdateDetails(known, guild);
            return true;
        }

        if (!options.Value.AllowNewGuilds && !isFirstStart)
        {
            return false;
        }

        if (known is null)
        {
            known = new Guild
            {
                GuildId = guild.Id,
                TimeZone = options.Value.DefaultTimeZone,
                Language = options.Value.DefaultLanguage,
            };
            context.Guilds.Add(known);
        }

        known.JoinedAt = time.GetUtcNow();
        known.LeftAt = null;
        known.PurgeAt = null;
        // Discord deletes the commands of a guild when the bot is removed.
        known.CommandsHash = null;
        UpdateDetails(known, guild);
        LogAccepted(guild.Id);
        return true;
    }

    private static void UpdateDetails(Guild known, CurrentGuild guild)
    {
        if (guild.Name is not null)
        {
            known.Name = guild.Name;
            known.IconHash = guild.IconHash;
        }
    }

    private void MarkAsLeft(Guild guild)
    {
        guild.LeftAt = time.GetUtcNow();
        // Keep an earlier date, which is set if immediate deletion was chosen on the website.
        guild.PurgeAt ??= guild.LeftAt + RetentionAfterLeaving;
        LogLeft(guild.GuildId, guild.PurgeAt.Value);
    }

    [LoggerMessage(LogLevel.Information, "The bot is now in guild {GuildId}")]
    private partial void LogAccepted(ulong guildId);

    [LoggerMessage(LogLevel.Warning, "Leaving guild {GuildId}, because ALLOW_NEW_GUILDS is false")]
    private partial void LogRejected(ulong guildId);

    [LoggerMessage(LogLevel.Information, "The bot has left guild {GuildId}, its data will be deleted at {PurgeAt}")]
    private partial void LogLeft(ulong guildId, DateTimeOffset purgeAt);
}
