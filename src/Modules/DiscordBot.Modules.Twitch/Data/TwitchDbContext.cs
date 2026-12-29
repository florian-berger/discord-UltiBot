using DiscordBot.Abstractions.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiscordBot.Modules.Twitch.Data;

public sealed class TwitchDbContext(DbContextOptions<TwitchDbContext> options) : BotDbContext(options)
{
    public const string SchemaName = "twitch";

    protected override string Schema => SchemaName;

    public DbSet<Streamer> Streamers => Set<Streamer>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
}

/// <summary>Only used by <c>dotnet ef</c>.</summary>
public sealed class TwitchDbContextDesignTimeFactory : IDesignTimeDbContextFactory<TwitchDbContext>
{
    public TwitchDbContext CreateDbContext(string[] args) =>
        new(DataServiceCollectionExtensions.CreateDesignTimeOptions<TwitchDbContext>(TwitchDbContext.SchemaName));
}
