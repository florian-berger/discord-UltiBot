using DiscordBot.Abstractions.Localization;

namespace DiscordBot.Abstractions.Guilds;

/// <param name="Language">Language of public posts.</param>
public sealed record GuildSettings(SupportedLanguage Language, TimeZoneInfo TimeZone);

public interface IGuildSettings
{
    Task<GuildSettings> GetAsync(ulong guildId, CancellationToken cancellationToken = default);
}
