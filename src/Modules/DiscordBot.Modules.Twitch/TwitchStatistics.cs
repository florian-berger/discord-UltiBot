using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Twitch.Data;
using DiscordBot.Modules.Twitch.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Twitch;

public sealed class TwitchStatistics(
    IDbContextFactory<TwitchDbContext> contexts, IStringLocalizer<Texts> texts, TimeProvider time) : IModuleStatistics
{
    public string ModuleId => TwitchModule.Id;

    public async Task<IReadOnlyList<ModuleStatistic>> GetStatisticsAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var liveSince = time.GetUtcNow() - TwitchService.MaxLiveAge;
        return
        [
            new(texts["Statistics.Subscriptions"], await context.Subscriptions.CountAsync(cancellationToken)),
            new(texts["Statistics.Paused"], await context.Subscriptions.CountAsync(subscription => subscription.Paused, cancellationToken)),
            new(texts["Statistics.Streamers"], await context.Streamers.CountAsync(cancellationToken)),
            new(texts["Statistics.Live"], await context.Streamers.CountAsync(
                streamer => streamer.IsLive && streamer.LastLiveAt > liveSince, cancellationToken)),
        ];
    }
}
