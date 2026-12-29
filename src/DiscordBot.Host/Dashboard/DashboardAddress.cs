using System.Globalization;
using System.Text.RegularExpressions;

namespace DiscordBot.Host.Dashboard;

public static partial class DashboardAddress
{
    /// <summary>The server a dashboard address belongs to, or null, e.g. for the server list.</summary>
    /// <param name="path">Relative to the start of the website, without a leading slash.</param>
    public static ulong? FindGuildId(string path) =>
        ulong.TryParse(
            Pattern().Match(path).Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    [GeneratedRegex("^dashboard/([0-9]+)(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();
}
