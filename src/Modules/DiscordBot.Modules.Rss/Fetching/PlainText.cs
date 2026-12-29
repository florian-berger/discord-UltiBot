using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DiscordBot.Abstractions.Messaging;

namespace DiscordBot.Modules.Rss.Fetching;

/// <summary>Turns HTML from feeds into short plain texts.</summary>
public static partial class PlainText
{
    // Entries can contain whole articles. The summary only needs the beginning, and this also limits the effort.
    private const int MaxHtmlLength = 20_000;

    /// <summary>Null if no text remains.</summary>
    public static string? FromHtml(string? html, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var text = Start(html);
        text = InvisibleElement().Replace(text, " ");
        text = LineBreak().Replace(text, "\n");
        text = Tag().Replace(text, "");
        return FromText(WebUtility.HtmlDecode(text), maxLength);
    }

    /// <summary>For texts that contain no HTML.</summary>
    public static string? FromText(string? text, int maxLength)
    {
        var clean = Clean(Start(text ?? ""));
        clean = Spaces().Replace(clean, " ");
        clean = Lines().Replace(clean, "\n\n").Trim();
        return clean.Length == 0 ? null : ForeignText.Truncate(clean, maxLength);
    }

    /// <summary>The address of the first image, not completed yet.</summary>
    public static string? FindImage(string? html)
    {
        if (html is null)
        {
            return null;
        }

        foreach (Match image in ImageTag().Matches(Start(html)))
        {
            // Invisible images only count readers.
            if (!TrackingSize().IsMatch(image.Value) && ImageSource().Match(image.Value) is { Success: true } source)
            {
                return WebUtility.HtmlDecode(source.Groups[1].Value);
            }
        }

        return null;
    }

    /// <summary>Removes characters that the database or Discord would reject.</summary>
    public static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t' || !Rune.IsControl(rune))
            {
                result.Append(rune.ToString());
            }
        }

        return result.ToString();
    }

    private static string Start(string html) => html.Length <= MaxHtmlLength ? html : html[..MaxHtmlLength];

    [GeneratedRegex(@"<script\b.*?</script\s*>|<style\b.*?</style\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex InvisibleElement();

    [GeneratedRegex(@"<br\b[^>]*>|</(p|div|li|tr|h[1-6]|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    // Also a tag that was cut off at the end. "a < b" stays.
    [GeneratedRegex("</?[a-z][^>]*(>|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@" ?\n[ \n]*\n ?")]
    private static partial Regex Lines();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ImageTag();

    [GeneratedRegex("""\ssrc\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex ImageSource();

    [GeneratedRegex("""\s(width|height)\s*=\s*["']?[01](px)?["'\s/>]""", RegexOptions.IgnoreCase)]
    private static partial Regex TrackingSize();
}
