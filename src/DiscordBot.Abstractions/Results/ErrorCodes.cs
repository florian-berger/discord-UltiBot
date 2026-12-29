namespace DiscordBot.Abstractions.Results;

/// <summary>Codes shared by all modules. Each one needs a text in Resources/ErrorTexts.resx.</summary>
public static class ErrorCodes
{
    public const string Unexpected = "unexpected";
    public const string GuildNotFound = "guild.not_found";
    public const string AccessDenied = "access.denied";
    public const string ModuleNotFound = "module.not_found";
    public const string ModuleUnavailable = "module.unavailable";
    public const string ModuleDisabled = "module.disabled";
    public const string RoleNotFound = "role.not_found";
    public const string CannotMentionRole = "role.cannot_mention";
    public const string BotCannotMentionRole = "role.bot_cannot_mention";
    public const string InvalidRoleMentions = "role.invalid_mentions";
    public const string TooManyRoles = "role.too_many";

    /// <summary>Also used for hidden channels, so that their existence is not revealed.</summary>
    public const string ChannelNotFound = "channel.not_found";
    public const string BotCannotPost = "channel.bot_cannot_post";

    public const string DiscordUnavailable = "discord.unavailable";
    public const string DiscordMissingAccess = "discord.missing_access";
    public const string DiscordTargetGone = "discord.target_gone";
    public const string DiscordRejected = "discord.rejected";
    public const string SessionEnded = "session.ended";
    public const string GuildNameMismatch = "guild.name_mismatch";
    /// <summary>The input of a Discord form is no longer in memory.</summary>
    public const string FormExpired = "form.expired";
    public const string TextTooLong = "text.too_long";
    public const string InvalidLanguage = "settings.invalid_language";
    public const string InvalidTimeZone = "settings.invalid_time_zone";
    public const string BotCannotChangeNickname = "bot.cannot_change_nickname";
    public const string ProfileRejected = "bot.profile_rejected";
}
