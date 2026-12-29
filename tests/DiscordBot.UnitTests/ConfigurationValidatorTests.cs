using DiscordBot.Core.Configuration;
using Microsoft.Extensions.Configuration;

namespace DiscordBot.UnitTests;

public sealed class ConfigurationValidatorTests
{
    private static Dictionary<string, string?> ValidSettings() => new()
    {
        ["Discord:Token"] = "token",
        ["Discord:ClientId"] = "123456789012345678",
        ["Discord:ClientSecret"] = "secret",
        ["Bot:EncryptionKey"] = Convert.ToBase64String(new byte[32]),
        ["ConnectionStrings:Default"] = "Host=db;Database=bot;Username=bot;Password=pw",
    };

    private static IReadOnlyList<string> Validate(Dictionary<string, string?> settings) =>
        ConfigurationValidator.Validate(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    [Fact]
    public void Accepts_required_settings_only() => Assert.Empty(Validate(ValidSettings()));

    [Theory]
    [InlineData("Discord:Token", "DISCORD_TOKEN")]
    [InlineData("Discord:ClientId", "DISCORD_CLIENT_ID")]
    [InlineData("Discord:ClientSecret", "DISCORD_CLIENT_SECRET")]
    [InlineData("Bot:EncryptionKey", "ENCRYPTION_KEY")]
    [InlineData("ConnectionStrings:Default", "POSTGRES_PASSWORD")]
    public void Names_the_variable_when_a_required_setting_is_missing(string key, string variable)
    {
        foreach (var missing in new[] { null, "", " " })
        {
            var settings = ValidSettings();
            settings[key] = missing;

            Assert.StartsWith($"{variable} is not set", Assert.Single(Validate(settings)));
        }
    }

    [Fact]
    public void Reports_all_problems_at_once() => Assert.Equal(5, Validate([]).Count);

    [Theory]
    [InlineData("Discord:ClientId", "abc", "DISCORD_CLIENT_ID")]
    [InlineData("Discord:ClientId", "0", "DISCORD_CLIENT_ID")]
    [InlineData("Bot:EncryptionKey", "not base64!", "ENCRYPTION_KEY")]
    [InlineData("Bot:EncryptionKey", "c2hvcnQ=", "ENCRYPTION_KEY")]
    [InlineData("ConnectionStrings:Default", "Host=db;Password=a;b", "POSTGRES_PASSWORD")]
    [InlineData("ConnectionStrings:Default", "Host=db;Password=", "POSTGRES_PASSWORD")]
    [InlineData("Bot:PublicBaseUrl", "bot.example.com", "PUBLIC_BASE_URL")]
    [InlineData("Bot:PublicBaseUrl", "ftp://bot.example.com", "PUBLIC_BASE_URL")]
    [InlineData("Bot:PublicBaseUrl", "https://bot.example.com/path", "PUBLIC_BASE_URL")]
    [InlineData("Bot:AllowNewGuilds", "yes", "ALLOW_NEW_GUILDS")]
    [InlineData("Bot:DefaultTimeZone", "Europe/Nowhere", "DEFAULT_TIME_ZONE")]
    [InlineData("Bot:DefaultTimeZone", "W. Europe Standard Time", "DEFAULT_TIME_ZONE")]
    [InlineData("Bot:DefaultLanguage", "xx", "DEFAULT_LANGUAGE")]
    [InlineData("Bot:SourceCodeUrl", "github", "SOURCE_CODE_URL")]
    [InlineData("Bot:AuditLogRetentionDays", "0", "AUDIT_LOG_RETENTION_DAYS")]
    [InlineData("Bot:AuditLogRetentionDays", "3651", "AUDIT_LOG_RETENTION_DAYS")]
    [InlineData("Announcements:RetentionDays", "0", "ANNOUNCEMENTS_RETENTION_DAYS")]
    [InlineData("Raffles:RetentionDays", "0", "RAFFLES_RETENTION_DAYS")]
    [InlineData("Raffles:MaxActivePerGuild", "0", "RAFFLES_MAX_ACTIVE_PER_GUILD")]
    [InlineData("Twitch:MaxStreamersPerGuild", "0", "TWITCH_MAX_STREAMERS_PER_GUILD")]
    [InlineData("Twitch:ClientId", "id", "TWITCH_CLIENT_ID and TWITCH_CLIENT_SECRET")]
    [InlineData("Twitch:ClientSecret", "secret", "TWITCH_CLIENT_ID and TWITCH_CLIENT_SECRET")]
    [InlineData("Rss:PollIntervalMinutes", "4", "RSS_POLL_INTERVAL_MINUTES")]
    [InlineData("Rss:MaxFeedsPerGuild", "0", "RSS_MAX_FEEDS_PER_GUILD")]
    [InlineData("Rss:AllowPrivateNetworks", "yes", "RSS_ALLOW_PRIVATE_NETWORKS")]
    [InlineData("Serilog:MinimumLevel:Default", "Loud", "LOG_LEVEL")]
    [InlineData("Bot:StatusActivity", "Streaming", "BOT_STATUS_ACTIVITY")]
    [InlineData("Bot:SuperUserIds", "123,name", "SUPER_USER_IDS")]
    [InlineData("Bot:SuperUserIds", "0", "SUPER_USER_IDS")]
    [InlineData("Bot:StatusActivity", "1", "BOT_STATUS_ACTIVITY")]
    [InlineData("Bot:WebsiteImage", "http://example.com/logo.png", "WEBSITE_IMAGE")]
    [InlineData("Bot:WebsiteImage", "../.env", "WEBSITE_IMAGE")]
    [InlineData("Bot:WebsiteImage", "../logo.png", "WEBSITE_IMAGE")]
    [InlineData("Bot:WebsiteImage", "/app/logo.png", "WEBSITE_IMAGE")]
    [InlineData("Bot:WebsiteImage", "C:\\logo.png", "WEBSITE_IMAGE")]
    [InlineData("Bot:WebsiteImage", "notes.txt", "WEBSITE_IMAGE")]
    public void Rejects_invalid_values(string key, string value, string variable)
    {
        var settings = ValidSettings();
        settings[key] = value;

        Assert.StartsWith(variable, Assert.Single(Validate(settings)));
    }

    [Theory]
    [InlineData("Bot:PublicBaseUrl", "https://bot.example.com")]
    [InlineData("Bot:PublicBaseUrl", "http://localhost:9000/")]
    [InlineData("Bot:AllowNewGuilds", "false")]
    [InlineData("Bot:DefaultTimeZone", "Europe/Berlin")]
    [InlineData("Bot:DefaultTimeZone", "UTC")]
    [InlineData("Bot:DefaultLanguage", "de")]
    [InlineData("Bot:SourceCodeUrl", "")]
    [InlineData("Bot:StatusText", "")]
    [InlineData("Bot:WebsiteName", "")]
    [InlineData("Bot:WebsiteImage", "")]
    [InlineData("Bot:WebsiteImage", "My logo.PNG")]
    [InlineData("Bot:WebsiteImage", "https://example.com/logo?size=128")]
    [InlineData("Bot:StatusActivity", "watching")]
    [InlineData("Serilog:MinimumLevel:Default", "Debug")]
    public void Accepts_valid_values(string key, string value)
    {
        var settings = ValidSettings();
        settings[key] = value;

        Assert.Empty(Validate(settings));
    }

    [Fact]
    public void Never_reveals_secret_values()
    {
        var settings = ValidSettings();
        settings["Bot:EncryptionKey"] = "my-secret-key";
        settings["ConnectionStrings:Default"] = "Host=db;Password=my-secret;password";

        Assert.DoesNotContain("my-secret", string.Join('\n', Validate(settings)));
    }
}
