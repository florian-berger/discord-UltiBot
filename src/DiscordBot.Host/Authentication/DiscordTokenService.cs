using System.Globalization;
using Microsoft.AspNetCore.Authentication;

namespace DiscordBot.Host.Authentication;

/// <summary>Provides the Discord token of a session and renews it in time.</summary>
public sealed partial class DiscordTokenService(
    WebSessionStore sessions, DiscordUserApi discord, TimeProvider time, ILogger<DiscordTokenService> logger)
{
    private const string AccessToken = "access_token";
    private const string RefreshToken = "refresh_token";
    private const string ExpiresAt = "expires_at";

    /// <summary>Tokens are valid for about 7 days and are renewed when less than this is left.</summary>
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(1);

    // Two tabs must not renew the same token at once, because each refresh token only works once. Different sessions
    // rarely share a lock, and a fixed number of locks never has to be cleaned up.
    private readonly SemaphoreSlim[] _locks = [.. Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>Null if the session has ended. Throws if Discord is needed but cannot be reached.</summary>
    public async Task<string?> GetAccessTokenAsync(string sessionId, CancellationToken cancellationToken)
    {
        var sessionLock = _locks[(uint)sessionId.GetHashCode(StringComparison.Ordinal) % _locks.Length];
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            if (await sessions.RetrieveAsync(sessionId) is not { } ticket)
            {
                return null;
            }

            var accessToken = ticket.Properties.GetTokenValue(AccessToken);
            var expiresAt = DateTimeOffset.Parse(
                ticket.Properties.GetTokenValue(ExpiresAt) ?? "0001-01-01T00:00:00Z", CultureInfo.InvariantCulture);
            if (accessToken is not null && expiresAt - time.GetUtcNow() > RenewBefore)
            {
                return accessToken;
            }

            RenewedToken? renewed;
            try
            {
                // Not cancelled by the page, because Discord may already have replaced the old token.
                renewed = await discord.RenewTokenAsync(
                    ticket.Properties.GetTokenValue(RefreshToken) ?? "", CancellationToken.None);
            }
            catch (Exception exception) when (
                exception is HttpRequestException or TaskCanceledException && expiresAt > time.GetUtcNow())
            {
                LogRenewalFailed(exception);
                return accessToken;
            }

            if (renewed is null)
            {
                await sessions.RemoveAsync(sessionId);
                return null;
            }

            ticket.Properties.StoreTokens(
            [
                new AuthenticationToken { Name = AccessToken, Value = renewed.AccessToken },
                new AuthenticationToken { Name = RefreshToken, Value = renewed.RefreshToken },
                new AuthenticationToken
                {
                    Name = ExpiresAt,
                    Value = (time.GetUtcNow() + TimeSpan.FromSeconds(renewed.ExpiresIn))
                        .ToString("o", CultureInfo.InvariantCulture),
                },
            ]);
            await sessions.UpdateTicketAsync(sessionId, ticket);
            return renewed.AccessToken;
        }
        finally
        {
            sessionLock.Release();
        }
    }

    [LoggerMessage(LogLevel.Warning, "A Discord token could not be renewed yet and is still used")]
    private partial void LogRenewalFailed(Exception exception);
}
