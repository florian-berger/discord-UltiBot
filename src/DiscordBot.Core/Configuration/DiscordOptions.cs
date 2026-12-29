namespace DiscordBot.Core.Configuration;

public sealed class DiscordOptions
{
    public const string SectionName = "Discord";

    public string Token { get; set; } = "";
    public ulong ClientId { get; set; }
    public string ClientSecret { get; set; } = "";
}
