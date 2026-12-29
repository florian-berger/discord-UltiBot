namespace DiscordBot.Modules.Rss;

/// <summary>Codes of this module. Their texts are in Resources/Texts.resx, with the prefix "Error.".</summary>
public static class RssErrors
{
    public const string InvalidUrl = "rss.invalid_url";

    /// <summary>The address belongs to the local network. Also says nothing about whether it exists.</summary>
    public const string AddressNotAllowed = "rss.address_not_allowed";
    public const string Unreachable = "rss.unreachable";
    public const string TimedOut = "rss.timed_out";
    public const string TooLarge = "rss.too_large";

    /// <summary>Has the HTTP status as argument.</summary>
    public const string HttpStatus = "rss.http_status";
    public const string NotAFeed = "rss.not_a_feed";

    public const string FeedNotFound = "rss.feed_not_found";
    public const string AlreadyAdded = "rss.already_added";
    public const string TooManyFeeds = "rss.too_many_feeds";
    public const string NoEntries = "rss.no_entries";
}
