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
    ILogger<ServerListService> logger)
{
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromSeconds(60);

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

        // Per session, so that nobody sees the servers of an earlier login after logging out.
        var key = (typeof(ServerListService), session.Value);
        if (!refresh && cache.TryGetValue(key, out UserGuild[]? cached))
        {
            return cached!;
        }

        try
        {
            if (await tokens.GetAccessTokenAsync(session.Value, cancellationToken) is not { } token
                || await discord.GetGuildsAsync(token, cancellationToken) is not { } loaded)
            {
                return new Error(ErrorCodes.SessionEnded);
            }

            return cache.Set<UserGuild[]>(key, [.. loaded], _cacheDuration);
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogUnavailable(exception);
            return new Error(ErrorCodes.DiscordUnavailable);
        }
    }

    private static IReadOnlyList<GuildInfo> Sort(IEnumerable<UserGuild> guilds) =>
        [.. guilds
            .OrderBy(guild => guild.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(guild => new GuildInfo(guild.Id, guild.Name, guild.IconUrl))];

    [LoggerMessage(LogLevel.Warning, "The servers of a user could not be loaded from Discord")]
    private partial void LogUnavailable(Exception exception);
}
