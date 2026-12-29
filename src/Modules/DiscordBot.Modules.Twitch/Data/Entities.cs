using DiscordBot.Modules.Twitch.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Modules.Twitch.Data;

/// <summary>Stored and checked once, even if many guilds observe the same streamer.</summary>
public sealed class Streamer
{
    /// <summary>A stream that starts again within this time continues the last one, e.g. after a crash.</summary>
    public static readonly TimeSpan MaxInterruption = TimeSpan.FromMinutes(10);

    public long Id { get; set; }

    /// <summary>Unlike the login, it never changes.</summary>
    public string TwitchUserId { get; set; } = "";

    /// <summary>The name in the address of the channel.</summary>
    public string Login { get; set; } = "";

    public string DisplayName { get; set; } = "";
    public string? ProfileImageUrl { get; set; }

    public bool IsLive { get; set; }

    /// <summary>When the streamer was last seen live.</summary>
    public DateTimeOffset? LastLiveAt { get; set; }

    public string? LastStreamId { get; set; }
    public DateTimeOffset? LastStreamStartedAt { get; set; }

    /// <summary>
    /// The first of several streams with only short interruptions. Subscribers are notified once for each session.
    /// </summary>
    public string? SessionId { get; set; }
    public DateTimeOffset? SessionStartedAt { get; set; }

    /// <returns>True if a new session has begun.</returns>
    public bool SetLive(LiveStream stream, DateTimeOffset now)
    {
        var isOther = stream.Id != LastStreamId;
        if (isOther && stream.StartedAt < LastStreamStartedAt)
        {
            // An outdated answer. Twitch does not update all of its servers at the same time.
            return false;
        }

        // Without an earlier stream, the comparison is false.
        var isNewSession = isOther && !(stream.StartedAt - LastLiveAt <= MaxInterruption);
        if (isNewSession)
        {
            SessionId = stream.Id;
            SessionStartedAt = stream.StartedAt;
        }

        LastStreamId = stream.Id;
        LastStreamStartedAt = stream.StartedAt;
        IsLive = true;
        LastLiveAt = now;
        Login = stream.Login;
        DisplayName = stream.Name;
        return isNewSession;
    }

    internal sealed class Configuration : IEntityTypeConfiguration<Streamer>
    {
        public void Configure(EntityTypeBuilder<Streamer> builder)
        {
            builder.ToTable("streamers");
            builder.HasIndex(streamer => streamer.TwitchUserId).IsUnique();
        }
    }
}

public sealed class Subscription
{
    public long Id { get; set; }
    public long StreamerId { get; set; }
    public ulong GuildId { get; set; }

    /// <summary>The channel in Discord.</summary>
    public ulong ChannelId { get; set; }

    /// <summary>Roles to notify.</summary>
    public List<ulong> MentionRoleIds { get; set; } = [];

    /// <summary>Replaces the standard text above the stream.</summary>
    public string? Message { get; set; }

    /// <summary>Only sessions that started later are posted, so nothing from before adding, resuming or enabling.</summary>
    public DateTimeOffset ActiveSince { get; set; }

    /// <summary>The last session that was posted.</summary>
    public string? LastSessionId { get; set; }

    public bool Paused { get; set; }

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
            builder.HasIndex(subscription => new { subscription.StreamerId, subscription.ChannelId }).IsUnique();
            builder.HasIndex(subscription => subscription.GuildId);
            // Not cascading, so that the cleanup of unused streamers can never delete a subscription.
            builder.HasOne<Streamer>().WithMany().HasForeignKey(subscription => subscription.StreamerId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
