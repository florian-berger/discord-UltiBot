using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TwitchLib.Api;
using TwitchLib.Api.Core;
using TwitchLib.Api.Helix.Models.Users.GetUsers;
using Stream = TwitchLib.Api.Helix.Models.Streams.GetStreams.Stream;

namespace DiscordBot.Modules.Twitch.Api;

/// <summary>Uses TwitchLib with a token of the app itself, so no Twitch user has to log in.</summary>
public sealed partial class TwitchApi(
    IOptions<TwitchOptions> options, IHttpClientFactory clients, TimeProvider time, ILogger<TwitchApi> logger)
    : ITwitchApi, IDisposable
{
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";

    // Sharp in the full width of a message, but still small.
    private const string PreviewWidth = "1280";
    private const string PreviewHeight = "720";

    private static readonly TimeSpan _renewBeforeExpiry = TimeSpan.FromMinutes(10);

    private readonly TwitchAPI _api = new(
        settings: new ApiSettings
        {
            ClientId = options.Value.ClientId,
            // The token is passed with every call.
            SkipAutoServerTokenGeneration = true,
            SkipDynamicScopeValidation = true,
        },
        http: new TwitchHttp(clients));

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private Token? _token;

    public async Task<Result<TwitchUser>> FindUserAsync(string login, CancellationToken cancellationToken)
    {
        var found = await CallAsync(
            async token => (await _api.Helix.Users.GetUsersAsync(logins: [login], accessToken: token)).Users.Select(Convert).ToList(),
            cancellationToken);
        return !found.Succeeded ? found.Error
            : found.Value.Count == 0 ? new Error(TwitchErrors.StreamerNotFound)
            : found.Value[0];
    }

    public async Task<Result<IReadOnlyList<TwitchUser>>> GetUsersAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
    {
        // Without IDs, Twitch would look for the user who has logged in.
        if (userIds.Count == 0)
        {
            return Array.Empty<TwitchUser>();
        }

        var found = await CallAsync(
            async token => (await _api.Helix.Users.GetUsersAsync(ids: [.. userIds], accessToken: token)).Users.Select(Convert).ToList(),
            cancellationToken);
        return found.Succeeded ? found.Value : found.Error;
    }

    public async Task<Result<IReadOnlyList<LiveStream>>> GetLiveStreamsAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
    {
        // Without IDs, Twitch would return the most popular streams.
        if (userIds.Count == 0)
        {
            return Array.Empty<LiveStream>();
        }

        var found = await CallAsync(
            async token => (await _api.Helix.Streams.GetStreamsAsync(
                    first: ITwitchApi.MaxIds, userIds: [.. userIds], accessToken: token))
                .Streams.Where(stream => stream.Type == "live").Select(Convert).ToList(),
            cancellationToken);
        return found.Succeeded ? found.Value : found.Error;
    }

    public void Dispose() => _tokenLock.Dispose();

    /// <summary>Everything unexpected becomes an error, also an answer that cannot be read.</summary>
    private async Task<Result<List<T>>> CallAsync<T>(Func<string, Task<List<T>>> call, CancellationToken cancellationToken)
    {
        try
        {
            var token = await GetTokenAsync(null, cancellationToken);
            try
            {
                return await call(token).WaitAsync(cancellationToken);
            }
            catch (TwitchHttpException exception) when (exception.Status == HttpStatusCode.Unauthorized)
            {
                // Tokens can become invalid early, for example after a new client secret was created.
                token = await GetTokenAsync(rejected: token, cancellationToken);
                return await call(token).WaitAsync(cancellationToken);
            }
        }
        catch (InvalidCredentialsException)
        {
            LogInvalidCredentials();
            return new Error(TwitchErrors.InvalidCredentials);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(exception.GetType().Name, exception.Message);
            return new Error(TwitchErrors.Unreachable);
        }
    }

    /// <param name="rejected">A token that Twitch no longer accepts.</param>
    private async Task<string> GetTokenAsync(string? rejected, CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (_token is { } current && current.Value != rejected && time.GetUtcNow() < current.RenewAt)
            {
                return current.Value;
            }

            using var client = clients.CreateClient(TwitchHttp.ClientName);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = options.Value.ClientId,
                ["client_secret"] = options.Value.ClientSecret,
                ["grant_type"] = "client_credentials",
            });
            using var response = await client.PostAsync(TokenUrl, content, cancellationToken);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new InvalidCredentialsException();
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new TwitchHttpException(response.StatusCode);
            }

            var answer = await response.Content.ReadFromJsonAsync<TokenAnswer>(cancellationToken);
            if (string.IsNullOrEmpty(answer?.AccessToken))
            {
                throw new InvalidDataException("Twitch did not return a token");
            }

            _token = new Token(
                answer.AccessToken, time.GetUtcNow() + TimeSpan.FromSeconds(answer.ExpiresIn) - _renewBeforeExpiry);
            return _token.Value;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static TwitchUser Convert(User user) => new(
        user.Id, user.Login, GetName(user.DisplayName, user.Login), GetImage(user.ProfileImageUrl));

    private static LiveStream Convert(Stream stream) => new(
        stream.Id, stream.UserId, stream.UserLogin, GetName(stream.UserName, stream.UserLogin), stream.Title?.Trim() ?? "",
        stream.GameName?.Trim() ?? "",
        GetImage(stream.ThumbnailUrl
            ?.Replace("{width}", PreviewWidth, StringComparison.Ordinal)
            .Replace("{height}", PreviewHeight, StringComparison.Ordinal)),
        new DateTimeOffset(DateTime.SpecifyKind(stream.StartedAt, DateTimeKind.Utc)));

    private static string GetName(string? name, string login) => string.IsNullOrWhiteSpace(name) ? login : name;

    private static string? GetImage(string? url) => url is not null && ImageUrls.IsValid(url) ? url : null;

    private sealed record Token(string Value, DateTimeOffset RenewAt);

    private sealed record TokenAnswer(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] long ExpiresIn);

    private sealed class InvalidCredentialsException : Exception;

    [LoggerMessage(LogLevel.Error, "Twitch rejects the credentials. Check TWITCH_CLIENT_ID and TWITCH_CLIENT_SECRET")]
    private partial void LogInvalidCredentials();

    [LoggerMessage(LogLevel.Warning, "A request to Twitch failed: {Type}: {Reason}")]
    private partial void LogFailed(string type, string reason);
}
