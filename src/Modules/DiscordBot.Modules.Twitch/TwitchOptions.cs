namespace DiscordBot.Modules.Twitch;

public sealed class TwitchOptions
{
    public const string SectionName = "Twitch";

    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public int MaxStreamersPerGuild { get; set; } = 50;
}
