using System.Text.RegularExpressions;

namespace DiscordBot.Modules.Twitch;

/// <summary>The name of a streamer, as entered by a user.</summary>
public static partial class StreamerName
{
    /// <summary>Enough for addresses with parameters.</summary>
    public const int MaxLength = 200;

    // Pages of Twitch itself.
    private static readonly HashSet<string> _reserved =
        ["directory", "downloads", "jobs", "moderator", "p", "popout", "search", "settings", "subscriptions", "team", "turbo", "videos"];

    public static string GetUrl(string login) => $"https://www.twitch.tv/{login}";

    /// <summary>Accepts "name", "@name" and addresses such as "https://www.twitch.tv/name/videos".</summary>
    /// <returns>Null if it cannot be the name of a streamer.</returns>
    public static string? Parse(string? text)
    {
        var match = Pattern().Match(text?.Trim() ?? "");
        var login = match.Groups["name"].Value.ToLowerInvariant();
        return match.Success && !(match.Groups["site"].Success && _reserved.Contains(login)) ? login : null;
    }

    [GeneratedRegex(
        @"^(@|(?<site>(https?://)?((www|m)\.)?twitch\.tv/))?(?<name>[a-z0-9_]{1,25})(?(site)([/?#].*)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
