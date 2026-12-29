using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Modules.Announcements.Data;

public sealed class Announcement
{
    public long Id { get; set; }
    public ulong GuildId { get; set; }
    public ulong ChannelId { get; set; }

    /// <summary>Null until Discord has accepted the message.</summary>
    public ulong? MessageId { get; set; }

    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? LinkUrl { get; set; }

    /// <summary>As entered, without the timestamp that is added for Discord.</summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>RGB value.</summary>
    public int? Color { get; set; }

    public ulong AuthorId { get; set; }
    public string AuthorName { get; set; } = "";
    public DateTimeOffset SentAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Announcement>
    {
        public void Configure(EntityTypeBuilder<Announcement> builder)
        {
            builder.ToTable("announcements");
            builder.HasIndex(announcement => new { announcement.GuildId, announcement.SentAt }).IsDescending(false, true);
            builder.HasIndex(announcement => announcement.SentAt);
        }
    }
}
