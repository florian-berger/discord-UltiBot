using DiscordBot.Abstractions.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiscordBot.Modules.Rss.Data;

public sealed class RssDbContext(DbContextOptions<RssDbContext> options) : BotDbContext(options)
{
    public const string SchemaName = "rss";

    protected override string Schema => SchemaName;

    public DbSet<Feed> Feeds => Set<Feed>();
    public DbSet<FeedItem> FeedItems => Set<FeedItem>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
}

/// <summary>Only used by <c>dotnet ef</c>.</summary>
public sealed class RssDbContextDesignTimeFactory : IDesignTimeDbContextFactory<RssDbContext>
{
    public RssDbContext CreateDbContext(string[] args) =>
        new(DataServiceCollectionExtensions.CreateDesignTimeOptions<RssDbContext>(RssDbContext.SchemaName));
}
