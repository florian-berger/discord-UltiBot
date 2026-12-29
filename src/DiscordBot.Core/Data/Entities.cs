using DiscordBot.Abstractions.Guilds;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordBot.Core.Data;

public sealed class Guild
{
    public ulong GuildId { get; set; }
    public string Name { get; set; } = "";
    public string? IconHash { get; set; }
    public string TimeZone { get; set; } = "";
    public string Language { get; set; } = "";
    public string? BotAboutMe { get; set; }

    /// <summary>The command set that was last registered at Discord.</summary>
    public string? CommandsHash { get; set; }

    public DateTimeOffset JoinedAt { get; set; }
    public DateTimeOffset? LeftAt { get; set; }

    /// <summary>When all data of this guild is deleted.</summary>
    public DateTimeOffset? PurgeAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Guild>
    {
        public void Configure(EntityTypeBuilder<Guild> builder)
        {
            builder.ToTable("guilds");
            builder.HasKey(guild => guild.GuildId);
            builder.Property(guild => guild.GuildId).ValueGeneratedNever();
        }
    }
}

/// <summary>A single row with facts about this installation.</summary>
public sealed class BotState
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    /// <summary>Set after the first start, when all guilds the bot was in have been adopted.</summary>
    public DateTimeOffset? GuildsInitializedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<BotState>
    {
        public void Configure(EntityTypeBuilder<BotState> builder)
        {
            builder.ToTable("bot_state");
            builder.Property(state => state.Id).ValueGeneratedNever();
        }
    }
}

/// <summary>No row means disabled.</summary>
public sealed class GuildModule
{
    public ulong GuildId { get; set; }
    public string ModuleId { get; set; } = "";
    public bool Enabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public ulong UpdatedBy { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<GuildModule>
    {
        public void Configure(EntityTypeBuilder<GuildModule> builder)
        {
            builder.ToTable("guild_modules");
            builder.HasKey(module => new { module.GuildId, module.ModuleId });
            builder.HasOne<Guild>().WithMany().HasForeignKey(module => module.GuildId);
        }
    }
}

public sealed class ModuleRoleGrant
{
    public ulong GuildId { get; set; }
    public string ModuleId { get; set; } = "";
    public ulong RoleId { get; set; }
    public ulong GrantedBy { get; set; }
    public DateTimeOffset GrantedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<ModuleRoleGrant>
    {
        public void Configure(EntityTypeBuilder<ModuleRoleGrant> builder)
        {
            builder.ToTable("module_role_grants");
            builder.HasKey(grant => new { grant.GuildId, grant.ModuleId, grant.RoleId });
            builder.HasOne<Guild>().WithMany().HasForeignKey(grant => grant.GuildId);
        }
    }
}

public sealed class AuditLogEntry
{
    public long Id { get; set; }
    public ulong GuildId { get; set; }
    public ulong UserId { get; set; }
    public string UserName { get; set; } = "";
    public ActorSource Source { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<AuditLogEntry>
    {
        public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
        {
            builder.ToTable("audit_log");
            builder.Property(entry => entry.Source).HasConversion(
                source => source == ActorSource.Web ? "web" : "slash_command",
                text => text == "web" ? ActorSource.Web : ActorSource.SlashCommand);
            builder.Property(entry => entry.Details).HasColumnType("jsonb");
            builder.HasIndex(entry => new { entry.GuildId, entry.CreatedAt }).IsDescending(false, true);
        }
    }
}
