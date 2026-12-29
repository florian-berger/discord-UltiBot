namespace DiscordBot.Modules.Rss.Fetching;

public static class FeedUrl
{
    public const int MaxLength = 2000;

    /// <summary>
    /// The form in which addresses are stored and compared. A missing "https://" is added. Null if the text is not a
    /// usable address.
    /// </summary>
    public static string? Normalize(string? text)
    {
        var address = text?.Trim() ?? "";
        if (address.StartsWith("feed://", StringComparison.OrdinalIgnoreCase))
        {
            address = $"https://{address["feed://".Length..]}";
        }
        else if (!address.Contains("://", StringComparison.Ordinal))
        {
            address = $"https://{address}";
        }

        // User names and passwords would be visible for everyone who sees the feed.
        if (address.Length > MaxLength || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || !IsWeb(uri)
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
        {
            return null;
        }

        var normalized = uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
        return normalized.Length <= MaxLength ? normalized : null;
    }

    /// <summary>Completes a link found in a feed. Null if it is not a web address.</summary>
    public static string? Resolve(string? link, Uri baseUrl) =>
        !string.IsNullOrWhiteSpace(link) && Uri.TryCreate(baseUrl, link.Trim(), out var uri) && IsWeb(uri)
        && uri.AbsoluteUri.Length <= MaxLength
            ? uri.AbsoluteUri
            : null;

    private static bool IsWeb(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;
}
