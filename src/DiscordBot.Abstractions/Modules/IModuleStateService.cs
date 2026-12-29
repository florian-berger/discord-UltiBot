using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Modules;

public interface IModuleStateService
{
    /// <summary>False for unknown and unavailable modules and for guilds the bot has left.</summary>
    ValueTask<bool> IsEnabledAsync(ulong guildId, string moduleId, CancellationToken cancellationToken = default);

    /// <summary>The guilds a background job of this module has to handle.</summary>
    Task<IReadOnlyList<ulong>> GetEnabledGuildsAsync(string moduleId, CancellationToken cancellationToken = default);

    Task<Result> SetEnabledAsync(
        Actor actor, string moduleId, bool enabled, CancellationToken cancellationToken = default);
}
