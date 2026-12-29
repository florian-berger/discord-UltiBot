using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Raffles.Data;
using DiscordBot.Modules.Raffles.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Raffles;

public sealed class RafflesStatistics(
    IDbContextFactory<RafflesDbContext> contexts, IStringLocalizer<Texts> texts) : IModuleStatistics
{
    public string ModuleId => RafflesModule.Id;

    public async Task<IReadOnlyList<ModuleStatistic>> GetStatisticsAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return
        [
            new(texts["Statistics.Running"], await context.Raffles.CountAsync(
                raffle => raffle.Status == RaffleStatus.Active || raffle.Status == RaffleStatus.Drawn, cancellationToken)),
            new(texts["Statistics.Finished"], await context.Raffles.CountAsync(
                raffle => raffle.Status == RaffleStatus.Completed || raffle.Status == RaffleStatus.Cancelled,
                cancellationToken)),
            new(texts["Statistics.Entries"], await context.Entries.LongCountAsync(cancellationToken)),
        ];
    }
}
