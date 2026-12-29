using System.Net;
using System.Net.Http.Headers;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Modules.Rss.Fetching;

/// <param name="Feed">Null if there was an error or nothing has changed.</param>
/// <param name="RetryAfter">How long the server wants to be left alone.</param>
public sealed record FetchResult(
    ParsedFeed? Feed = null, string? ETag = null, string? LastModified = null, Error? Error = null,
    TimeSpan? RetryAfter = null);

public sealed class FeedFetcher(IHttpClientFactory clients, TimeProvider time)
{
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>For the whole request, including redirects and the content.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private const int MaxValidatorLength = 500;

    /// <param name="etag">From the last answer. The server then only sends the feed if it has changed.</param>
    public async Task<FetchResult> FetchAsync(
        string url, string? etag, string? lastModified, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var client = clients.CreateClient(FeedHttp.ClientName);
            using var request = CreateRequest(url, etag, lastModified);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new FetchResult();
            }

            if (!response.IsSuccessStatusCode)
            {
                return new FetchResult(
                    Error: new Error(RssErrors.HttpStatus, (int)response.StatusCode),
                    RetryAfter: GetRetryAfter(response.Headers.RetryAfter));
            }

            if (await ReadAsync(response.Content, timeout.Token) is not { } content)
            {
                return new FetchResult(Error: new Error(RssErrors.TooLarge));
            }

            var address = response.RequestMessage?.RequestUri ?? new Uri(url);
            return FeedParser.Parse(content, response.Content.Headers.ContentType?.CharSet, address) is { } feed
                ? new FetchResult(feed, GetHeader(response.Headers, "ETag"), GetHeader(response.Content.Headers, "Last-Modified"))
                : new FetchResult(Error: new Error(RssErrors.NotAFeed));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new FetchResult(Error: new Error(RssErrors.TimedOut));
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException)
        {
            var blocked = exception is AddressNotAllowedException || exception.InnerException is AddressNotAllowedException;
            return new FetchResult(Error: new Error(blocked ? RssErrors.AddressNotAllowed : RssErrors.Unreachable));
        }
    }

    private static HttpRequestMessage CreateRequest(string url, string? etag, string? lastModified)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "discord-bot-feed-reader/1.0");
        request.Headers.TryAddWithoutValidation(
            "Accept", "application/rss+xml, application/atom+xml, application/xml;q=0.9, text/xml;q=0.9, */*;q=0.5");
        // Sent back unchanged, because some servers use values that do not follow the standard.
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }

        if (lastModified is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);
        }

        return request;
    }

    /// <summary>Null if the content is too large. Counts the bytes after decompression.</summary>
    private static async Task<byte[]?> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var result = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (result.Length + count > MaxBytes)
            {
                return null;
            }

            result.Write(buffer, 0, count);
        }

        return result.ToArray();
    }

    private TimeSpan? GetRetryAfter(RetryConditionHeaderValue? header) =>
        header?.Delta ?? (header?.Date is { } date ? date - time.GetUtcNow() : null);

    private static string? GetHeader(HttpHeaders headers, string name) =>
        headers.NonValidated.TryGetValues(name, out var values) && values.ToString() is { Length: > 0 and <= MaxValidatorLength } value
            ? value
            : null;
}
