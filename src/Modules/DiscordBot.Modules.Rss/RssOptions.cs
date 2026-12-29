namespace DiscordBot.Modules.Rss;

public sealed class RssOptions
{
    public const string SectionName = "Rss";

    /// <summary>Minutes between two checks of the same feed.</summary>
    public int PollIntervalMinutes { get; set; } = 10;

    public int MaxFeedsPerGuild { get; set; } = 50;

    /// <summary>Allows feeds from the local network, which are blocked otherwise.</summary>
    public bool AllowPrivateNetworks { get; set; }
}
