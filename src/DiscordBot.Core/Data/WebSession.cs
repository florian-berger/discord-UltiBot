using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Core.Data;

/// <summary>A login on the website. The browser only knows the ID.</summary>
public sealed class WebSession
{
    public Guid Id { get; set; }
    public ulong UserId { get; set; }

    /// <summary>Encrypted. Contains the user's name and Discord tokens.</summary>
    public byte[] Ticket { get; set; } = [];

    public DateTimeOffset ExpiresAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<WebSession>
    {
        public void Configure(EntityTypeBuilder<WebSession> builder)
        {
            builder.ToTable("web_sessions");
            builder.Property(session => session.Id).ValueGeneratedNever();
            builder.HasIndex(session => session.ExpiresAt);
        }
    }
}
