using System.Security.Claims;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Guilds;
using DiscordBot.Host.Authentication;
using DiscordBot.Web.Shared;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Dashboard;

/// <param name="Manage">Servers with the bot that the user may open.</param>
/// <param name="CanAdd">Servers without the bot that the user may add it to. Empty if ALLOW_NEW_GUILDS is false.</param>
public sealed record ServerList(IReadOnlyList<GuildInfo> Manage, IReadOnlyList<GuildInfo> CanAdd);

public sealed partial class ServerListService(
    DiscordTokenService tokens,
    DiscordUserApi discord,
    IGuildDirectory guilds,
    GuildAccessService access,
    IOptions<BotOptions> options,
    IMemoryCache cache,
    TimeProvider time,
    ILogger<ServerListService> logger)
{
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromSeconds(60);

    /// <summary>Protects against repeated clicks on the refresh button.</summary>
    private static readonly TimeSpan _minRefreshInterval = TimeSpan.FromSeconds(5);

    /// <summary>The shortest break after a failure. Discord can ask for a longer one.</summary>
    private static readonly TimeSpan _retryDelay = TimeSpan.FromSeconds(5);

    /// <summary>How long an old list is used while Discord cannot be reached.</summary>
    private static readonly TimeSpan _maxAge = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();

    public async Task<Result<ServerList>> GetAsync(
        ClaimsPrincipal user, bool refresh = false, CancellationToken cancellationToken = default)
    {
        var loaded = await GetUserGuildsAsync(user, refresh, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        var withBot = loaded.Value.Where(guild => guilds.FindGuild(guild.Id) is not null).ToList();
        var withGrants = await access.FindGuildsWithGrantsAsync(
            [.. withBot.Where(guild => !guild.CanManage).Select(guild => guild.Id)], cancellationToken);
        var userId = user.GetUserId()!.Value;
        var manageable = await Task.WhenAll(withBot.Select(async guild =>
            guild.CanManage
            || (withGrants.Contains(guild.Id)
                && await access.FindAsync(guild.Id, userId, cancellationToken) is not null)));

        return new ServerList(
            Sort(withBot.Where((_, index) => manageable[index])),
            options.Value.AllowNewGuilds
                ? Sort(loaded.Value.Where(guild => guild.CanManage && guilds.FindGuild(guild.Id) is null))
                : []);
    }

    /// <summary>All servers of the user as reported by Discord, cached for a short time.</summary>
    public async Task<Result<IReadOnlyList<UserGuild>>> GetUserGuildsAsync(
        ClaimsPrincipal user, bool refresh = false, CancellationToken cancellationToken = default)
    {
        if (user.FindFirst(WebSessionStore.SessionIdClaim) is not { } session)
        {
            return new Error(ErrorCodes.SessionEnded);
        }

        var entry = GetEntry(session.Value);
        // The header and the page load the list at the same time. Only one of them asks Discord.
        await entry.Gate.WaitAsync(cancellationToken);
        try
        {
            var age = time.GetUtcNow() - entry.LoadedAt;
            if (entry.Guilds is { } cached && age < (refresh ? _minRefreshInterval : _cacheDuration))
            {
                return cached;
            }

            if (time.GetUtcNow() >= entry.RetryAt)
            {
                if (await tokens.GetAccessTokenAsync(session.Value, cancellationToken) is not { } token
                    || await discord.GetGuildsAsync(token, cancellationToken) is not { } loaded)
                {
                    return new Error(ErrorCodes.SessionEnded);
                }

                entry.Guilds = [.. loaded];
                entry.LoadedAt = time.GetUtcNow();
                return entry.Guilds;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var delay = (exception as DiscordRateLimitException)?.RetryAfter ?? _retryDelay;
            entry.RetryAt = time.GetUtcNow() + (delay > _retryDelay ? delay : _retryDelay);
            LogUnavailable(exception);
        }
        finally
        {
            entry.Gate.Release();
        }

        // An older list is better than none, except for users who explicitly ask for a new one.
        return !refresh && entry.Guilds is { } old && time.GetUtcNow() - entry.LoadedAt < _maxAge
            ? old
            : new Error(ErrorCodes.DiscordUnavailable);
    }

    /// <summary>Per session, so that nobody sees the servers of an earlier login after logging out.</summary>
    private Entry GetEntry(string sessionId)
    {
        // The cache itself could create two entries for simultaneous requests.
        lock (_lock)
        {
            return cache.GetOrCreate((typeof(ServerListService), sessionId), item =>
            {
                item.SlidingExpiration = _maxAge;
                return new Entry();
            })!;
        }
    }

    private static IReadOnlyList<GuildInfo> Sort(IEnumerable<UserGuild> guilds) =>
        [.. guilds
            .OrderBy(guild => guild.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(guild => new GuildInfo(guild.Id, guild.Name, guild.IconUrl))];

    [LoggerMessage(LogLevel.Warning, "The servers of a user could not be loaded from Discord")]
    private partial void LogUnavailable(Exception exception);

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1);
        public UserGuild[]? Guilds { get; set; }
        public DateTimeOffset LoadedAt { get; set; }

        /// <summary>Discord is not asked again before this time.</summary>
        public DateTimeOffset RetryAt { get; set; }
    }
}
