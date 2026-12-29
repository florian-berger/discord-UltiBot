using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Discord;
using DiscordBot.Core.Configuration;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Authentication;

/// <summary>A server of a website user, no matter whether the bot is there.</summary>
public sealed record UserGuild(ulong Id, string Name, string? IconUrl, bool CanManage);

public sealed record RenewedToken(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

/// <summary>Discord has received too many requests.</summary>
/// <param name="retryAfter">Null if Discord does not say how long to wait.</param>
public sealed class DiscordRateLimitException(TimeSpan? retryAfter)
    : HttpRequestException("Discord has received too many requests", null, HttpStatusCode.TooManyRequests)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>Requests on behalf of website users. All methods throw if Discord cannot be reached.</summary>
public sealed class DiscordUserApi(IHttpClientFactory clients, IOptions<DiscordOptions> options)
{
    public const string HttpClientName = "discord-user-api";
    public const string AuthorizationEndpoint = "https://discord.com/oauth2/authorize";
    public const string BaseUrl = "https://discord.com/api/v10/";
    public const string TokenEndpoint = BaseUrl + "oauth2/token";
    public const string UserEndpoint = BaseUrl + "users/@me";

    /// <summary>Null if Discord no longer accepts the token.</summary>
    public async Task<IReadOnlyList<UserGuild>?> GetGuildsAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UserEndpoint + "/guilds");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new DiscordRateLimitException(response.Headers.RetryAfter?.Delta);
        }

        response.EnsureSuccessStatusCode();
        var guilds = await response.Content.ReadFromJsonAsync<List<GuildResponse>>(cancellationToken) ?? [];
        return [.. guilds.Select(ToGuild)];
    }

    /// <summary>Null if Discord rejects the refresh token, e.g. because the user has revoked the access.</summary>
    public async Task<RenewedToken?> RenewTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = options.Value.ClientId.ToString(CultureInfo.InvariantCulture),
            ["client_secret"] = options.Value.ClientSecret,
        });
        using var response = await clients.CreateClient(HttpClientName)
            .PostAsync(TokenEndpoint, content, cancellationToken);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RenewedToken>(cancellationToken);
    }

    private static UserGuild ToGuild(GuildResponse guild)
    {
        var permissions = (GuildPermission)ulong.Parse(guild.Permissions, CultureInfo.InvariantCulture);
        return new UserGuild(
            ulong.Parse(guild.Id, CultureInfo.InvariantCulture),
            guild.Name,
            guild.Icon is null ? null : $"https://cdn.discordapp.com/icons/{guild.Id}/{guild.Icon}.png?size=128",
            guild.Owner
                || permissions.HasFlag(GuildPermission.Administrator)
                || permissions.HasFlag(GuildPermission.ManageGuild));
    }

    private sealed record GuildResponse(string Id, string Name, string? Icon, bool Owner, string Permissions);
}
