using System.Data.Common;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace DiscordBot.Host.Authentication;

/// <summary>Open dashboard pages regularly check whether their session still exists, e.g. after logging out elsewhere.</summary>
public sealed class SessionAuthenticationStateProvider(ILoggerFactory loggers, WebSessionStore sessions)
    : RevalidatingServerAuthenticationStateProvider(loggers)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        try
        {
            return authenticationState.User.FindFirst(WebSessionStore.SessionIdClaim) is { } session
                && await sessions.IsActiveAsync(session.Value, cancellationToken);
        }
        catch (DbException)
        {
            // An unreachable database is not a logout. Nothing can be changed without it anyway.
            return true;
        }
    }
}
