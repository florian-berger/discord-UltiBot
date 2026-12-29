namespace DiscordBot.Web.Shared;

/// <param name="Inline">As in Discord: shown next to other inline fields instead of on its own line.</param>
public sealed record EmbedField(string Name, string Value, bool Inline = false);
