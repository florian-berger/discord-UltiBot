using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Announcements.Data;
using DiscordBot.Modules.Announcements.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Announcements;

public sealed class AnnouncementsStatistics(
    IDbContextFactory<AnnouncementsDbContext> contexts, IStringLocalizer<Texts> texts, TimeProvider time) : IModuleStatistics
{
    private static readonly TimeSpan _recentPeriod = TimeSpan.FromDays(30);

    public string ModuleId => AnnouncementsModule.Id;

    public async Task<IReadOnlyList<ModuleStatistic>> GetStatisticsAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var recently = time.GetUtcNow() - _recentPeriod;
        var sent = context.Announcements.Where(announcement => announcement.MessageId != null);
        return
        [
            new(texts["Statistics.Stored"], await sent.CountAsync(cancellationToken)),
            new(texts["Statistics.Recent", _recentPeriod.Days], await sent.CountAsync(announcement => announcement.SentAt >= recently, cancellationToken)),
        ];
    }
}
