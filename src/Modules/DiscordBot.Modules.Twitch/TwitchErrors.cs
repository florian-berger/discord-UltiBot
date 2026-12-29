namespace DiscordBot.Modules.Twitch;

/// <summary>Codes of this module. Their texts are in Resources/Texts.resx, with the prefix "Error.".</summary>
public static class TwitchErrors
{
    /// <summary>Twitch does not answer or has a problem. Trying again later can help.</summary>
    public const string Unreachable = "twitch.unreachable";

    /// <summary>Only the operator of the bot can solve this.</summary>
    public const string InvalidCredentials = "twitch.invalid_credentials";

    public const string InvalidName = "twitch.invalid_name";
    public const string StreamerNotFound = "twitch.streamer_not_found";
    public const string MessageTooLong = "twitch.message_too_long";
    public const string AlreadyAdded = "twitch.already_added";
    public const string TooManyStreamers = "twitch.too_many_streamers";
    public const string SubscriptionNotFound = "twitch.subscription_not_found";
}
