namespace DiscordBot.Core.Configuration;

public enum BotStatusActivity
{
    /// <summary>Only the text, without a prefix.</summary>
    Custom,
    Playing,
    Watching,
    Listening,
    Competing,
}

public sealed class BotOptions
{
    public const string SectionName = "Bot";

    /// <summary>32 bytes in Base64. Protects sessions and Discord tokens in the database.</summary>
    public string EncryptionKey { get; set; } = "";

    public string PublicBaseUrl { get; set; } = "http://localhost:8080";
    public bool AllowNewGuilds { get; set; } = true;
    public string DefaultTimeZone { get; set; } = "UTC";
    public string DefaultLanguage { get; set; } = "en";
    public string? SourceCodeUrl { get; set; }

    /// <summary>Name of the public website. Default: the name of the bot.</summary>
    public string? WebsiteName { get; set; }

    /// <summary>An https address, or a file in the folder "branding". Default: the picture of the bot.</summary>
    public string? WebsiteImage { get; set; }

    /// <summary>The same on all servers, because Discord has one status per connection.</summary>
    public string? StatusText { get; set; }

    public BotStatusActivity StatusActivity { get; set; } = BotStatusActivity.Custom;

    /// <summary>Discord IDs of the operators, separated by commas. They may open the admin dashboard.</summary>
    public string? SuperUserIds { get; set; }

    public int AuditLogRetentionDays { get; set; } = 180;
}
