using System.Globalization;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Statistics;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace DiscordBot.Core.Configuration;

/// <summary>
/// Checks the raw configuration before anything is started, so that all problems are reported at once
/// and with the variable names from the .env file. Messages never contain the values of secrets.
/// </summary>
public static class ConfigurationValidator
{
    private const int EncryptionKeyBytes = 32;

    private const int MaxStatusTextLength = 128;

    private const int MaxWebsiteNameLength = 100;

    private static readonly string[] _imageTypes = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg"];

    private static readonly string[] _logLevels =
        ["Verbose", "Debug", "Information", "Warning", "Error", "Fatal"];

    public static IReadOnlyList<string> Validate(IConfiguration configuration)
    {
        var errors = new List<string>();

        Required("DISCORD_TOKEN", "Discord:Token");
        Required("DISCORD_CLIENT_ID", "Discord:ClientId",
            value => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0,
            "must be the numeric application ID from the Discord Developer Portal");
        Required("DISCORD_CLIENT_SECRET", "Discord:ClientSecret");
        Required("ENCRYPTION_KEY", "Bot:EncryptionKey", IsEncryptionKey,
            "must be 32 bytes in Base64; create one with: openssl rand -base64 32");
        Required("POSTGRES_PASSWORD", "ConnectionStrings:Default", IsConnectionString,
            "does not result in a valid database connection string; it must not contain ';' or quotes");

        Optional("PUBLIC_BASE_URL", "Bot:PublicBaseUrl", IsBaseUrl,
            "must be an address without a path, such as https://bot.example.com");
        Optional("ALLOW_NEW_GUILDS", "Bot:AllowNewGuilds", value => bool.TryParse(value, out _),
            "must be true or false");
        Optional("DEFAULT_TIME_ZONE", "Bot:DefaultTimeZone", IsIanaTimeZone,
            "must be an IANA time zone, such as Europe/Berlin");
        Optional("DEFAULT_LANGUAGE", "Bot:DefaultLanguage",
            value => SupportedLanguages.All.Any(language => language.Code == value),
            $"must be one of: {string.Join(", ", SupportedLanguages.All.Select(language => language.Code))}");
        Optional("WEBSITE_NAME", "Bot:WebsiteName", value => value.Length <= MaxWebsiteNameLength,
            $"must not be longer than {MaxWebsiteNameLength} characters");
        Optional("WEBSITE_IMAGE", "Bot:WebsiteImage", value => string.IsNullOrWhiteSpace(value) || IsImage(value),
            "must be an https address or the name of a file in the folder 'branding', without a path; "
            + $"possible types: {string.Join(", ", _imageTypes)}");
        Optional("BOT_STATUS_TEXT", "Bot:StatusText", value => value.Length <= MaxStatusTextLength,
            $"must not be longer than {MaxStatusTextLength} characters");
        Optional("BOT_STATUS_ACTIVITY", "Bot:StatusActivity",
            value => Enum.GetNames<BotStatusActivity>().Contains(value, StringComparer.OrdinalIgnoreCase),
            $"must be one of: {string.Join(", ", Enum.GetNames<BotStatusActivity>())}");
        Optional("SUPER_USER_IDS", "Bot:SuperUserIds", value => SuperUsers.Parse(value) is not null,
            "must be numeric Discord user IDs, separated by commas");
        Optional("AUDIT_LOG_RETENTION_DAYS", "Bot:AuditLogRetentionDays",
            IsRetentionPeriod, "must be a number from 1 to 3650");
        Optional("ANNOUNCEMENTS_RETENTION_DAYS", "Announcements:RetentionDays",
            IsRetentionPeriod, "must be a number from 1 to 3650");
        Optional("RAFFLES_RETENTION_DAYS", "Raffles:RetentionDays",
            IsRetentionPeriod, "must be a number from 1 to 3650");
        Optional("RAFFLES_MAX_ACTIVE_PER_GUILD", "Raffles:MaxActivePerGuild",
            value => IsNumber(value, 1, 1000), "must be a number from 1 to 1000");
        Optional("RSS_POLL_INTERVAL_MINUTES", "Rss:PollIntervalMinutes",
            value => IsNumber(value, 5, 1440), "must be a number from 5 to 1440");
        Optional("RSS_MAX_FEEDS_PER_GUILD", "Rss:MaxFeedsPerGuild",
            value => IsNumber(value, 1, 1000), "must be a number from 1 to 1000");
        Optional("RSS_ALLOW_PRIVATE_NETWORKS", "Rss:AllowPrivateNetworks", value => bool.TryParse(value, out _),
            "must be true or false");
        Optional("TWITCH_MAX_STREAMERS_PER_GUILD", "Twitch:MaxStreamersPerGuild",
            value => IsNumber(value, 1, 1000), "must be a number from 1 to 1000");
        Optional("LOG_LEVEL", "Serilog:MinimumLevel:Default",
            value => _logLevels.Contains(value, StringComparer.OrdinalIgnoreCase),
            $"must be one of: {string.Join(", ", _logLevels)}");

        // Compose passes empty values when they are not configured. Only one of them is a mistake.
        if (string.IsNullOrWhiteSpace(configuration["Twitch:ClientId"])
            != string.IsNullOrWhiteSpace(configuration["Twitch:ClientSecret"]))
        {
            errors.Add("TWITCH_CLIENT_ID and TWITCH_CLIENT_SECRET must either both be set or both be empty");
        }

        // Compose passes an empty value when no address is configured.
        if (!string.IsNullOrWhiteSpace(configuration["Bot:SourceCodeUrl"]))
        {
            Optional("SOURCE_CODE_URL", "Bot:SourceCodeUrl", value => TryGetHttpUrl(value, out _),
                "must be an http or https address");
        }

        return errors;

        void Required(string variable, string key, Func<string, bool>? isValid = null, string? rule = null)
        {
            if (string.IsNullOrWhiteSpace(configuration[key]))
            {
                errors.Add($"{variable} is not set (configuration key {key})");
                return;
            }

            if (isValid is not null)
            {
                Optional(variable, key, isValid, rule!);
            }
        }

        void Optional(string variable, string key, Func<string, bool> isValid, string rule)
        {
            if (configuration[key] is { } value && !isValid(value))
            {
                errors.Add($"{variable} {rule} (configuration key {key})");
            }
        }
    }

    private static bool IsRetentionPeriod(string value) => IsNumber(value, 1, 3650);

    private static bool IsNumber(string value, int min, int max) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number >= min && number <= max;

    private static bool IsEncryptionKey(string value)
    {
        var buffer = new byte[value.Length];
        return Convert.TryFromBase64String(value, buffer, out var length) && length == EncryptionKeyBytes;
    }

    private static bool IsConnectionString(string value)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(value);
            return !string.IsNullOrEmpty(builder.Host) && !string.IsNullOrEmpty(builder.Password);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or KeyNotFoundException)
        {
            return false;
        }
    }

    private static bool IsBaseUrl(string value) =>
        TryGetHttpUrl(value, out var url) && url.PathAndQuery == "/" && url.Fragment.Length == 0
        && url.UserInfo.Length == 0;

    // The website does not load images without encryption.
    private static bool IsImage(string value) =>
        TryGetHttpUrl(value, out var url)
            ? url.Scheme == Uri.UriSchemeHttps
            : value.IndexOfAny(['/', '\\', ':']) < 0
                && _imageTypes.Contains(Path.GetExtension(value), StringComparer.OrdinalIgnoreCase);

    private static bool IsIanaTimeZone(string value) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(value, out var timeZone) && timeZone.HasIanaId;

    private static bool TryGetHttpUrl(string value, out Uri url) =>
        Uri.TryCreate(value, UriKind.Absolute, out url!)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
}
