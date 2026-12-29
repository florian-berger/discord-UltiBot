using System.Security.Claims;
using System.Security.Cryptography;
using DiscordBot.Core.Data;
using DiscordBot.Web.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Host.Authentication;

/// <summary>
/// Keeps logins in the database, so that the browser only holds a session ID and logging out takes effect everywhere.
/// </summary>
public sealed partial class WebSessionStore(
    IDbContextFactory<CoreDbContext> contexts,
    IDataProtectionProvider dataProtection,
    TimeProvider time,
    ILogger<WebSessionStore> logger) : ITicketStore
{
    /// <summary>A session ends after this time without use.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public const string SessionIdClaim = "session_id";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("DiscordBot.WebSession");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var id = Guid.NewGuid();
        ((ClaimsIdentity)ticket.Principal.Identity!).AddClaim(new Claim(SessionIdClaim, id.ToString()));
        await using var context = await contexts.CreateDbContextAsync();
        context.WebSessions.Add(new WebSession
        {
            Id = id,
            UserId = ticket.Principal.GetUserId()
                ?? throw new InvalidOperationException("The login contains no Discord user ID."),
            Ticket = Protect(ticket),
            ExpiresAt = ticket.Properties.ExpiresUtc ?? time.GetUtcNow() + Lifetime,
        });
        await context.SaveChangesAsync();
        return id.ToString();
    }

    /// <summary>
    /// Only extends the session. The ticket was read at the start of the request, so saving it could overwrite Discord
    /// tokens that have been renewed since.
    /// </summary>
    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (Guid.TryParse(key, out var id) && ticket.Properties.ExpiresUtc is { } expiresAt)
        {
            await using var context = await contexts.CreateDbContextAsync();
            await context.WebSessions.Where(session => session.Id == id)
                .ExecuteUpdateAsync(session => session.SetProperty(row => row.ExpiresAt, expiresAt));
        }
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (!Guid.TryParse(key, out var id))
        {
            return null;
        }

        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync();
        var session = await context.WebSessions.AsNoTracking()
            .SingleOrDefaultAsync(session => session.Id == id && session.ExpiresAt > now);
        if (session is null)
        {
            return null;
        }

        AuthenticationTicket ticket;
        try
        {
            ticket = TicketSerializer.Default.Deserialize(_protector.Unprotect(session.Ticket))
                ?? throw new CryptographicException("The session has an unknown format.");
        }
        catch (CryptographicException)
        {
            // Expected after ENCRYPTION_KEY was changed. The user simply logs in again.
            LogUnreadable();
            await RemoveAsync(key);
            return null;
        }

        ticket.Properties.ExpiresUtc = session.ExpiresAt;
        ticket.Properties.IssuedUtc = session.ExpiresAt - Lifetime;
        return ticket;
    }

    public async Task RemoveAsync(string key)
    {
        if (Guid.TryParse(key, out var id))
        {
            await using var context = await contexts.CreateDbContextAsync();
            await context.WebSessions.Where(session => session.Id == id).ExecuteDeleteAsync();
        }
    }

    public async Task<bool> IsActiveAsync(string key, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return Guid.TryParse(key, out var id)
            && await context.WebSessions.AnyAsync(
                session => session.Id == id && session.ExpiresAt > now, cancellationToken);
    }

    /// <summary>Saves renewed Discord tokens without changing how long the session lasts.</summary>
    public async Task UpdateTicketAsync(string key, AuthenticationTicket ticket)
    {
        if (Guid.TryParse(key, out var id))
        {
            var data = Protect(ticket);
            await using var context = await contexts.CreateDbContextAsync();
            await context.WebSessions.Where(session => session.Id == id)
                .ExecuteUpdateAsync(session => session.SetProperty(row => row.Ticket, data));
        }
    }

    private byte[] Protect(AuthenticationTicket ticket) =>
        _protector.Protect(TicketSerializer.Default.Serialize(ticket));

    [LoggerMessage(LogLevel.Information, "A session could not be decrypted and was removed")]
    private partial void LogUnreadable();
}
