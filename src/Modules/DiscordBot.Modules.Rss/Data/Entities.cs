using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Modules.Rss.Data;

/// <summary>Stored and fetched once, even if many guilds subscribe to it.</summary>
public sealed class Feed
{
    public long Id { get; set; }

    /// <summary>Normalized, see <see cref="FeedUrl"/>.</summary>
    public string Url { get; set; } = "";

    public string? Title { get; set; }
    public string? SiteUrl { get; set; }

    /// <summary>Headers of the last answer, sent back to receive only changes.</summary>
    public string? ETag { get; set; }
    public string? LastModified { get; set; }

    public DateTimeOffset NextPollAt { get; set; }

    /// <summary>When the feed was last read completely. Entries seen at this time are still in the feed.</summary>
    public DateTimeOffset? LastContentAt { get; set; }

    public int FailureCount { get; set; }

    /// <summary>Error code, see <see cref="RssErrors"/>.</summary>
    public string? LastError { get; set; }

    /// <summary>HTTP status that belongs to the error.</summary>
    public int? LastErrorStatus { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Feed>
    {
        public void Configure(EntityTypeBuilder<Feed> builder)
        {
            builder.ToTable("feeds");
            builder.Property(feed => feed.ETag).HasColumnName("etag");
            builder.HasIndex(feed => feed.Url).IsUnique();
            builder.HasIndex(feed => feed.NextPollAt);
        }
    }
}

public sealed class FeedItem
{
    /// <summary>Increases with every new entry of a feed, so it also serves as the delivery position.</summary>
    public long Id { get; set; }

    public long FeedId { get; set; }

    /// <summary>Recognizes the entry when the feed is read again.</summary>
    public string ItemKey { get; set; } = "";

    public string? Title { get; set; }
    public string? Link { get; set; }

    /// <summary>Plain text.</summary>
    public string? Summary { get; set; }

    public string? ImageUrl { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<FeedItem>
    {
        public void Configure(EntityTypeBuilder<FeedItem> builder)
        {
            builder.ToTable("feed_items");
            builder.HasIndex(item => new { item.FeedId, item.ItemKey }).IsUnique();
            builder.HasIndex(item => new { item.FeedId, item.Id });
            builder.HasOne<Feed>().WithMany().HasForeignKey(item => item.FeedId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}

public sealed class Subscription
{
    public long Id { get; set; }
    public long FeedId { get; set; }
    public ulong GuildId { get; set; }
    public ulong ChannelId { get; set; }

    /// <summary>Roles to notify about every new entry.</summary>
    public List<ulong> MentionRoleIds { get; set; } = [];

    /// <summary>
    /// Entries above this ID still have to be posted. Null: skip everything up to and including the next successful
    /// check of the feed, because the subscription was not active in the meantime.
    /// </summary>
    public long? LastItemId { get; set; }

    public bool Paused { get; set; }

    /// <summary>Consecutive failures to post in the channel.</summary>
    public int FailureCount { get; set; }

    /// <summary>Error code of the last attempt to post.</summary>
    public string? LastError { get; set; }

    /// <summary>No attempt to post before this time.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    public ulong CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Subscription>
    {
        public void Configure(EntityTypeBuilder<Subscription> builder)
        {
            builder.ToTable("subscriptions");
            builder.PrimitiveCollection(subscription => subscription.MentionRoleIds)
                .ElementType(id => id.HasConversion<long>());
            builder.HasIndex(subscription => new { subscription.FeedId, subscription.ChannelId }).IsUnique();
            builder.HasIndex(subscription => subscription.GuildId);
            // Not cascading, so that the cleanup of unused feeds can never delete a subscription.
            builder.HasOne<Feed>().WithMany().HasForeignKey(subscription => subscription.FeedId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
