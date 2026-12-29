using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Raffles.Data;
using DiscordBot.Modules.Raffles.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace DiscordBot.Modules.Raffles;

public sealed class RafflesLifecycle(
    IDbContextFactory<RafflesDbContext> contexts, IStringLocalizer<Texts> texts) : IModuleLifecycle
{
    public string ModuleId => RafflesModule.Id;

    public async Task<string?> DescribeActivityAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var count = await context.Raffles.CountAsync(
            raffle => raffle.GuildId == guildId
                && (raffle.Status == RaffleStatus.Active || raffle.Status == RaffleStatus.Drawn),
            cancellationToken);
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
        await context.Raffles.Where(raffle => raffle.GuildId == guildId).ExecuteDeleteAsync(cancellationToken);
    }
}

/// <summary>Entries and winners are deleted together with the raffle.</summary>
public sealed class RafflesCleanup(
    IDbContextFactory<RafflesDbContext> contexts, IOptions<RafflesOptions> options, TimeProvider time) : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var limit = time.GetUtcNow() - TimeSpan.FromDays(options.Value.RetentionDays);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        // Also raffles that were never drawn, because the module has been turned off since then. Otherwise, their
        // entries would be stored forever.
        await context.Raffles
            .Where(raffle => (raffle.FinishedAt ?? raffle.EndsAt) < limit)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
