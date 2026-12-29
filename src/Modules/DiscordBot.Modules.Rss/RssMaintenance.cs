using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Rss;

public sealed class RssLifecycle(IDbContextFactory<RssDbContext> contexts, IStringLocalizer<Texts> texts) : IModuleLifecycle
{
    public string ModuleId => RssModule.Id;

    public async Task<string?> DescribeActivityAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var count = await context.Subscriptions.CountAsync(
            subscription => subscription.GuildId == guildId && !subscription.Paused, cancellationToken);
        return count switch
        {
            0 => null,
            1 => texts["Activity.One"].Value,
            _ => texts["Activity.Many", count].Value,
        };
    }

    public async Task DeleteGuildDataAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Subscriptions
            .Where(subscription => subscription.GuildId == guildId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}

public sealed class RssCleanup(IDbContextFactory<RssDbContext> contexts) : ICleanupTask
{
    private static readonly TimeSpan _retention = TimeSpan.FromDays(90);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Feeds
            .Where(feed => !context.Subscriptions.Any(subscription => subscription.FeedId == feed.Id))
            .ExecuteDeleteAsync(cancellationToken);

        // Compared with the last time the feed was read, not with today. Otherwise, the entries of a feed that has not
        // changed or not been fetched for a long time would be deleted and later posted again.
        await context.FeedItems
            .Where(item => context.Feeds.Any(
                feed => feed.Id == item.FeedId && item.LastSeenAt < feed.LastContentAt - _retention))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
