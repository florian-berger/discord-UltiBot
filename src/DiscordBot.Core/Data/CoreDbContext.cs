using DiscordBot.Abstractions.Data;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiscordBot.Core.Data;

public sealed class CoreDbContext(DbContextOptions<CoreDbContext> options) : BotDbContext(options), IDataProtectionKeyContext
{
    public const string SchemaName = "core";

    protected override string Schema => SchemaName;

    public DbSet<Guild> Guilds => Set<Guild>();
    public DbSet<BotState> BotStates => Set<BotState>();
    public DbSet<GuildModule> GuildModules => Set<GuildModule>();
    public DbSet<ModuleRoleGrant> ModuleRoleGrants => Set<ModuleRoleGrant>();
    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();
    public DbSet<WebSession> WebSessions => Set<WebSession>();

    /// <summary>Encrypted with ENCRYPTION_KEY.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
}

/// <summary>Only used by <c>dotnet ef</c>.</summary>
public sealed class CoreDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CoreDbContext>
{
    public CoreDbContext CreateDbContext(string[] args) =>
        new(DataServiceCollectionExtensions.CreateDesignTimeOptions<CoreDbContext>(CoreDbContext.SchemaName));
}
