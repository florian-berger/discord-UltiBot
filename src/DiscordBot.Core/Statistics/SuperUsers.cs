using System.Globalization;
using DiscordBot.Core.Configuration;
using Microsoft.Extensions.Options;

namespace DiscordBot.Core.Statistics;

/// <summary>
/// The operators of this installation, from SUPER_USER_IDS. They may open the admin dashboard, but get no additional
/// permissions on any server.
/// </summary>
public sealed class SuperUsers(IOptions<BotOptions> options)
{
    private readonly HashSet<ulong> _ids = [.. Parse(options.Value.SuperUserIds) ?? []];

    public bool Contains(ulong? userId) => userId is { } id && _ids.Contains(id);

    /// <summary>Null if one of the entries is not a Discord ID. They are separated by commas or spaces.</summary>
    public static IReadOnlyList<ulong>? Parse(string? text)
    {
        var ids = new List<ulong>();
        foreach (var entry in (text ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!ulong.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
            {
                return null;
            }

            ids.Add(id);
        }

        return ids;
    }
}
