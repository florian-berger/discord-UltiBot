using DiscordBot.Abstractions.Guilds;
using Microsoft.AspNetCore.Components.Authorization;

namespace DiscordBot.Web.Shared;

/// <summary>The logged-in user as actor in a guild. Ask again for every action, because roles can change.</summary>
public sealed class CurrentActor(AuthenticationStateProvider authentication, IActorProvider actors)
{
    /// <summary>Null if the user is no longer logged in or not a member of the guild.</summary>
    public async Task<Actor?> GetAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        var state = await authentication.GetAuthenticationStateAsync();
        return state.User.GetUserId() is { } userId
            ? await actors.GetForWebAsync(guildId, userId, cancellationToken)
            : null;
    }
}
