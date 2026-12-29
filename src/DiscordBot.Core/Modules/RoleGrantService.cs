using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Modules;

/// <summary>Which roles may use which module. Only for guild admins.</summary>
public sealed class RoleGrantService(
    IDbContextFactory<CoreDbContext> contexts,
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    ModuleRegistry registry,
    IAuditLog auditLog,
    TimeProvider time)
{
    /// <summary>Includes roles that have been deleted in Discord, so that they can be shown and removed.</summary>
    public async Task<Result<HashSet<ulong>>> GetAsync(
        Actor actor, string moduleId, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ModuleRoleGrants
            .Where(grant => grant.GuildId == actor.GuildId && grant.ModuleId == moduleId)
            .Select(grant => grant.RoleId)
            .ToHashSetAsync(cancellationToken);
    }

    public async Task<Result> SetAsync(
        Actor actor, string moduleId, IReadOnlySet<ulong> roleIds, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        if (registry.Find(moduleId) is null)
        {
            return new Error(ErrorCodes.ModuleNotFound);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var existing = await context.ModuleRoleGrants
            .Where(grant => grant.GuildId == actor.GuildId && grant.ModuleId == moduleId)
            .ToListAsync(cancellationToken);
        var added = roleIds.Except(existing.Select(grant => grant.RoleId)).ToList();
        var removed = existing.Where(grant => !roleIds.Contains(grant.RoleId)).ToList();

        // The directory does not contain @everyone, so it is rejected here as well.
        var known = guilds.GetRoles(actor.GuildId).Select(role => role.Id).ToHashSet();
        if (added.Any(role => !known.Contains(role)))
        {
            return new Error(ErrorCodes.RoleNotFound);
        }

        if (added.Count == 0 && removed.Count == 0)
        {
            return Result.Success;
        }

        context.ModuleRoleGrants.RemoveRange(removed);
        context.ModuleRoleGrants.AddRange(added.Select(role => new ModuleRoleGrant
        {
            GuildId = actor.GuildId,
            ModuleId = moduleId,
            RoleId = role,
            GrantedBy = actor.UserId,
            GrantedAt = time.GetUtcNow(),
        }));
        await context.SaveChangesAsync(cancellationToken);

        // IDs as text, because JavaScript and JSON tools lose precision with large numbers.
        await auditLog.RecordAsync(actor, "module.roles_changed", new
        {
            module = moduleId,
            added = added.Select(role => role.ToString()),
            removed = removed.Select(grant => grant.RoleId.ToString()),
        }, cancellationToken);
        return Result.Success;
    }
}
