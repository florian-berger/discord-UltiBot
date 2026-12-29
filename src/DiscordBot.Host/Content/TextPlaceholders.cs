using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Guilds;
using DiscordBot.Host.Authentication;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Content;

/// <summary>
/// Inserts current settings into legal texts and documentation, e.g. <c>{{session_days}}</c>. Only the values listed
/// here can be inserted, so a text can never reveal a secret.
/// </summary>
public sealed partial class TextPlaceholders(
    IConfiguration configuration, IOptions<BotOptions> options, ILogger<TextPlaceholders> logger)
{
    private readonly Dictionary<string, string> _values = new()
    {
        // The modules own these settings. The defaults apply when the app is started without Compose.
        ["raffles_retention_days"] = configuration["Raffles:RetentionDays"] ?? "90",
        ["raffles_max_active_per_guild"] = configuration["Raffles:MaxActivePerGuild"] ?? "25",
        ["announcements_retention_days"] = configuration["Announcements:RetentionDays"] ?? "365",
        ["rss_poll_interval_minutes"] = configuration["Rss:PollIntervalMinutes"] ?? "10",
        ["rss_max_feeds_per_guild"] = configuration["Rss:MaxFeedsPerGuild"] ?? "50",
        ["twitch_max_streamers_per_guild"] = configuration["Twitch:MaxStreamersPerGuild"] ?? "50",
        ["audit_log_retention_days"] = options.Value.AuditLogRetentionDays.ToString(CultureInfo.InvariantCulture),
        ["session_days"] = WebSessionStore.Lifetime.Days.ToString(CultureInfo.InvariantCulture),
        ["left_guild_retention_days"] =
            GuildMembershipService.RetentionAfterLeaving.Days.ToString(CultureInfo.InvariantCulture),
        ["public_base_url"] = options.Value.PublicBaseUrl.TrimEnd('/'),
    };

    private readonly ConcurrentDictionary<string, bool> _reported = new();

    /// <summary>Unknown placeholders stay visible, so that the mistake is noticed.</summary>
    public string Replace(string text) => Pattern().Replace(text, match =>
    {
        var name = match.Groups[1].Value;
        if (_values.TryGetValue(name, out var value))
        {
            return value;
        }

        if (_reported.TryAdd(name, true))
        {
            LogUnknown(name);
        }

        return match.Value;
    });

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Pattern();

    [LoggerMessage(LogLevel.Warning, "A text contains the unknown placeholder {Name}")]
    private partial void LogUnknown(string name);
}
