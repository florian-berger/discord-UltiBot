using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Announcements.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiscordBot.Modules.Announcements;

public sealed class AnnouncementsLifecycle(IDbContextFactory<AnnouncementsDbContext> contexts) : IModuleLifecycle
{
    public string ModuleId => AnnouncementsModule.Id;

    public async Task DeleteGuildDataAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Announcements
            .Where(announcement => announcement.GuildId == guildId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}

public sealed class AnnouncementsCleanup(
    IDbContextFactory<AnnouncementsDbContext> contexts, IOptions<AnnouncementsOptions> options, TimeProvider time)
    : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var limit = time.GetUtcNow() - TimeSpan.FromDays(options.Value.RetentionDays);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Announcements
            .Where(announcement => announcement.SentAt < limit)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
