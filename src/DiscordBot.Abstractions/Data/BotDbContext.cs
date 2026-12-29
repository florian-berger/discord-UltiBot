using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Abstractions.Data;

/// <summary>Base for the core and all modules. Every context has its own schema and migration history.</summary>
public abstract class BotDbContext(DbContextOptions options) : DbContext(options)
{
    protected abstract string Schema { get; }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Discord IDs. Without this, PostgreSQL would use numeric(20,0).
        configurationBuilder.Properties<ulong>().HaveConversion<long>();
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }
}
