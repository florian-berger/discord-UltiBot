using System.Net;
using System.Net.Http.Headers;
using TwitchLib.Api.Core.Enums;
using TwitchLib.Api.Core.Interfaces;

namespace DiscordBot.Modules.Twitch.Api;

/// <summary>An answer from Twitch with an error status.</summary>
public sealed class TwitchHttpException(HttpStatusCode status) : Exception($"Twitch answered with {(int)status}")
{
    public HttpStatusCode Status => status;
}

/// <summary>Sends the requests of TwitchLib with the HTTP client of the app, so that time limits apply.</summary>
public sealed class TwitchHttp(IHttpClientFactory clients) : IHttpCallHandler
{
    public const string ClientName = "Twitch";

    public async Task<KeyValuePair<int, string>> GeneralRequestAsync(
        string url, string method, string? payload = null, ApiVersion api = ApiVersion.Helix, string? clientId = null,
        string? accessToken = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        request.Headers.Add("Client-Id", clientId);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var client = clients.CreateClient(ClientName);
        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new TwitchHttpException(response.StatusCode);
        }

        return new((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    // Only needed for uploads and old endpoints, which this module does not use.
    public Task PutBytesAsync(string url, byte[] payload) => throw new NotSupportedException();

    public Task<int> RequestReturnResponseCodeAsync(
        string url, string method, List<KeyValuePair<string, string>>? getParams = null) =>
        throw new NotSupportedException();
}
