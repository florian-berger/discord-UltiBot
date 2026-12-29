using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Modules;

public sealed class ModuleAuthorizer(
    IGuildDirectory guilds,
    ModuleRegistry registry,
    IModuleStateService states,
    IDbContextFactory<CoreDbContext> contexts) : IModuleAuthorizer
{
    public Result AuthorizeAdmin(Actor actor) => AuthorizeAdmin(actor, guilds);

    internal static Result AuthorizeAdmin(Actor actor, IGuildDirectory guilds) =>
        guilds.FindGuild(actor.GuildId) is null ? new Error(ErrorCodes.GuildNotFound)
        : actor.IsGuildAdmin ? Result.Success
        : new Error(ErrorCodes.AccessDenied);

    public async Task<Result> AuthorizeModuleAsync(
        Actor actor, string moduleId, CancellationToken cancellationToken = default)
    {
        if (guilds.FindGuild(actor.GuildId) is null)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        if (registry.Find(moduleId) is not { } module)
        {
            return new Error(ErrorCodes.ModuleNotFound);
        }

        // Before the state, so that other members do not learn which modules are enabled.
        if (!actor.IsGuildAdmin && !await HasGrantedRoleAsync(actor, moduleId, cancellationToken))
        {
            return new Error(ErrorCodes.AccessDenied);
        }

        if (!module.Availability.IsAvailable)
        {
            return new Error(ErrorCodes.ModuleUnavailable);
        }

        return await states.IsEnabledAsync(actor.GuildId, moduleId, cancellationToken)
            ? Result.Success
            : new Error(ErrorCodes.ModuleDisabled);
    }

    private async Task<bool> HasGrantedRoleAsync(Actor actor, string moduleId, CancellationToken cancellationToken)
    {
        if (actor.RoleIds.Count == 0)
        {
            return false;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var granted = await context.ModuleRoleGrants
            .Where(grant => grant.GuildId == actor.GuildId && grant.ModuleId == moduleId)
            .Select(grant => grant.RoleId)
            .ToListAsync(cancellationToken);
        return granted.Any(actor.RoleIds.Contains);
    }
}
