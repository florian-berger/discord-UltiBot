using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Modules;

/// <summary>
/// Every service that is reachable by users has to call this itself. Checks in pages or commands are not
/// sufficient, because a page can stay open for hours.
/// </summary>
public interface IModuleAuthorizer
{
    /// <summary>May the actor use the module: is it enabled, and are they an admin or do they have a granted role?</summary>
    Task<Result> AuthorizeModuleAsync(Actor actor, string moduleId, CancellationToken cancellationToken = default);

    /// <summary>May the actor administrate the guild?</summary>
    Result AuthorizeAdmin(Actor actor);
}
