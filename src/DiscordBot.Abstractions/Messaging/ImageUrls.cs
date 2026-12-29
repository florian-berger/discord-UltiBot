using System.Globalization;

namespace DiscordBot.Abstractions.Messaging;

public static class ImageUrls
{
    /// <summary>Leaves room for the timestamp within Discord's limit of 2048 characters.</summary>
    public const int MaxLength = 2000;

    public static bool IsValid(string url) =>
        url.Length <= MaxLength && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>
    /// Adds a timestamp, so that Discord does not show an outdated image from its cache. Use this for every image
    /// sent to Discord. When editing a message, pass the time of its first post again.
    /// </summary>
    public static string WithTimestamp(string url, DateTimeOffset time)
    {
        var fragmentStart = url.IndexOf('#', StringComparison.Ordinal);
        var address = fragmentStart < 0 ? url : url[..fragmentStart];
        var fragment = fragmentStart < 0 ? "" : url[fragmentStart..];

        var separator = !address.Contains('?', StringComparison.Ordinal) ? "?"
            : address[^1] is '?' or '&' ? ""
            : "&";

        return string.Create(
            CultureInfo.InvariantCulture, $"{address}{separator}_ts={time.ToUnixTimeSeconds()}{fragment}");
    }
}
