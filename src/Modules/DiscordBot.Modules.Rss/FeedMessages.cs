using Discord;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Fetching;

namespace DiscordBot.Modules.Rss;

public static class FeedMessages
{
    private const int MaxTitleLength = 256;
    private const int MaxDescriptionLength = 1000;

    /// <param name="roleIds">Roles to mention above the entry and to notify.</param>
    /// <param name="simple">Without addresses, in case Discord does not accept one of them.</param>
    public static OutgoingMessage Create(
        Feed feed, FeedItem item, DateTimeOffset now, ulong guildId = 0, IReadOnlyCollection<ulong>? roleIds = null,
        bool simple = false)
    {
        var source = GetName(feed);
        var embed = new EmbedBuilder()
            .WithTitle(ForeignText.Escape(item.Title ?? source, MaxTitleLength))
            .WithFooter(source);
        if (item.Summary is not null)
        {
            embed.WithDescription(ForeignText.Escape(item.Summary, MaxDescriptionLength));
        }

        if (item.PublishedAt is { } published)
        {
            embed.WithTimestamp(published);
        }

        if (!simple && item.Link is not null)
        {
            embed.WithUrl(item.Link);
        }

        if (!simple && item.ImageUrl is not null)
        {
            embed.WithImageUrl(ImageUrls.WithTimestamp(item.ImageUrl, now));
        }

        return new OutgoingMessage(embed.Build()).WithRoleMentions(guildId, roleIds ?? []);
    }

    /// <summary>The title of the feed, or its address if it has none.</summary>
    public static string GetName(Feed feed) => feed.Title ?? ForeignText.Truncate(feed.Url, FeedParser.MaxTitleLength);
}
