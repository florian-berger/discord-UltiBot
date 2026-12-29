using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Modules.Raffles.Data;

public enum RaffleStatus
{
    /// <summary>Saved, but not posted yet.</summary>
    Pending,
    Active,

    /// <summary>The winners are saved, but not announced yet.</summary>
    Drawn,
    Completed,
    Cancelled,
}

public sealed class Raffle
{
    public long Id { get; set; }
    public ulong GuildId { get; set; }
    public ulong ChannelId { get; set; }
    public ulong? MessageId { get; set; }

    /// <summary>The message that announced the first winners.</summary>
    public ulong? ResultMessageId { get; set; }

    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>As entered, without the timestamp that is added for Discord.</summary>
    public string? ImageUrl { get; set; }

    public int WinnerCount { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public RaffleStatus Status { get; set; }

    /// <summary>The number of entries shown in Discord. Null: the message is outdated for another reason.</summary>
    public int? DisplayedEntries { get; set; }

    /// <summary>Time of the last draw, including rerolls.</summary>
    public DateTimeOffset? DrawnAt { get; set; }

    /// <summary>When it was completed or cancelled. Start of the retention period.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>No attempt to announce the winners before this time.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    /// <summary>Error code of the last attempt to announce the winners.</summary>
    public string? LastError { get; set; }

    public ulong CreatedBy { get; set; }

    /// <summary>Also the timestamp in the image address, so that edits do not load the image again.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Raffle>
    {
        public void Configure(EntityTypeBuilder<Raffle> builder)
        {
            builder.ToTable("raffles", table => table.HasCheckConstraint(
                "ck_raffles_winner_count", $"winner_count BETWEEN 1 AND {RaffleInput.MaxWinners}"));
            builder.HasIndex(raffle => new { raffle.Status, raffle.EndsAt });
            builder.HasIndex(raffle => raffle.GuildId);
        }
    }
}

/// <summary>The primary key prevents double entries.</summary>
public sealed class RaffleEntry
{
    public long RaffleId { get; set; }
    public ulong UserId { get; set; }

    /// <summary>
    /// At the time of entering, so that the website does not have to ask Discord. Null for entries from before names
    /// were saved.
    /// </summary>
    public string? DisplayName { get; set; }

    public DateTimeOffset EnteredAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<RaffleEntry>
    {
        public void Configure(EntityTypeBuilder<RaffleEntry> builder)
        {
            builder.ToTable("entries");
            builder.HasKey(entry => new { entry.RaffleId, entry.UserId });
            builder.HasOne<Raffle>().WithMany().HasForeignKey(entry => entry.RaffleId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}

public sealed class RaffleWinner
{
    public long RaffleId { get; set; }
    public ulong UserId { get; set; }

    /// <summary>At the time of the draw, so that the website does not have to ask Discord.</summary>
    public string DisplayName { get; set; } = "";

    public DateTimeOffset DrawnAt { get; set; }

    /// <summary>Null until the winner has been mentioned in Discord.</summary>
    public DateTimeOffset? AnnouncedAt { get; set; }

    /// <summary>Set when someone else was drawn instead. The row stays, so that nobody can win twice.</summary>
    public DateTimeOffset? ReplacedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<RaffleWinner>
    {
        public void Configure(EntityTypeBuilder<RaffleWinner> builder)
        {
            builder.ToTable("winners");
            builder.HasKey(winner => new { winner.RaffleId, winner.UserId });
            builder.HasOne<Raffle>().WithMany().HasForeignKey(winner => winner.RaffleId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
