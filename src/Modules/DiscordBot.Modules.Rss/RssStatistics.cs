using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Rss;

public sealed class RssStatistics(
    IDbContextFactory<RssDbContext> contexts, IStringLocalizer<Texts> texts) : IModuleStatistics
{
    public string ModuleId => RssModule.Id;

    public async Task<IReadOnlyList<ModuleStatistic>> GetStatisticsAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return
        [
            new(texts["Statistics.Subscriptions"], await context.Subscriptions.CountAsync(cancellationToken)),
            new(texts["Statistics.Paused"], await context.Subscriptions.CountAsync(subscription => subscription.Paused, cancellationToken)),
            new(texts["Statistics.Feeds"], await context.Feeds.CountAsync(cancellationToken)),
            new(texts["Statistics.Failing"], await context.Feeds.CountAsync(feed => feed.LastError != null, cancellationToken)),
            new(texts["Statistics.Items"], await context.FeedItems.LongCountAsync(cancellationToken)),
        ];
    }
}
