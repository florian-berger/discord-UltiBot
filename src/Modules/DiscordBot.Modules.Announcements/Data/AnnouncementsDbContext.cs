using DiscordBot.Abstractions.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiscordBot.Modules.Announcements.Data;

public sealed class AnnouncementsDbContext(DbContextOptions<AnnouncementsDbContext> options) : BotDbContext(options)
{
    public const string SchemaName = "announcements";

    protected override string Schema => SchemaName;

    public DbSet<Announcement> Announcements => Set<Announcement>();
}

/// <summary>Only used by <c>dotnet ef</c>.</summary>
public sealed class AnnouncementsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AnnouncementsDbContext>
{
    public AnnouncementsDbContext CreateDbContext(string[] args) =>
        new(DataServiceCollectionExtensions.CreateDesignTimeOptions<AnnouncementsDbContext>(
            AnnouncementsDbContext.SchemaName));
}
