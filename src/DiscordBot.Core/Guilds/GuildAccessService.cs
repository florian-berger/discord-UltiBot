using DiscordBot.Abstractions.Guilds;
using DiscordBot.Core.Data;
using DiscordBot.Core.Modules;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Guilds;

/// <param name="Modules">All modules for admins, otherwise those granted to a role of the user.</param>
/// <param name="EnabledModuleIds">Which of these modules are turned on.</param>
public sealed record GuildAccess(
    Actor Actor, GuildInfo Guild, IReadOnlyList<RegisteredModule> Modules, IReadOnlySet<string> EnabledModuleIds)
{
    public bool IsAdmin => Actor.IsGuildAdmin;
}

/// <summary>Decides who may open the dashboard of a guild.</summary>
public sealed class GuildAccessService(
    IActorProvider actors,
    IGuildDirectory guilds,
    ModuleRegistry registry,
    ModuleStateService states,
    IDbContextFactory<CoreDbContext> contexts)
{
    /// <summary>Null if the user may not see anything. Callers must treat this like a guild that does not exist.</summary>
    public async Task<GuildAccess?> FindAsync(
        ulong guildId, ulong userId, CancellationToken cancellationToken = default)
    {
        if (guilds.FindGuild(guildId) is not { } guild
            || await actors.GetForWebAsync(guildId, userId, cancellationToken) is not { } actor)
        {
            return null;
        }

        var modules = registry.All;
        if (!actor.IsGuildAdmin)
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            var grants = await context.ModuleRoleGrants
                .Where(grant => grant.GuildId == guildId)
                .Select(grant => new { grant.ModuleId, grant.RoleId })
                .ToListAsync(cancellationToken);
            var granted = grants
                .Where(grant => actor.RoleIds.Contains(grant.RoleId))
                .Select(grant => grant.ModuleId)
                .ToHashSet();
            modules = [.. registry.All.Where(module => granted.Contains(module.Id))];
            if (modules.Count == 0)
            {
                return null;
            }
        }

        var enabled = new HashSet<string>();
        foreach (var module in modules)
        {
            if (await states.IsEnabledAsync(guildId, module.Id, cancellationToken))
            {
                enabled.Add(module.Id);
            }
        }

        return new GuildAccess(actor, guild, modules, enabled);
    }

    /// <summary>Which of the guilds have any granted roles, so that members only need to be looked up there.</summary>
    public async Task<IReadOnlySet<ulong>> FindGuildsWithGrantsAsync(
        IReadOnlyCollection<ulong> guildIds, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ModuleRoleGrants
            .Where(grant => guildIds.Contains(grant.GuildId))
            .Select(grant => grant.GuildId)
            .ToHashSetAsync(cancellationToken);
    }
}
