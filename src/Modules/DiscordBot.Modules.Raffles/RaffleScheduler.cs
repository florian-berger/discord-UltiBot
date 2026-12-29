using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Modules.Raffles;

public sealed class RaffleSchedulerJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger<RaffleSchedulerJob> logger)
    : PeriodicJob(scopes, gateway, time, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(2);

    protected override Task RunAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<RaffleScheduler>().DrawDueAsync(cancellationToken);
}

/// <summary>Edits the messages rarely, because Discord limits edits and most raffles get many entries at first.</summary>
public sealed class RaffleCounterJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger<RaffleCounterJob> logger)
    : PeriodicJob(scopes, gateway, time, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(60);

    protected override Task RunAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<RaffleScheduler>().RefreshOutdatedAsync(cancellationToken);
}

/// <summary>All progress is in the database, so a restart loses nothing.</summary>
public sealed partial class RaffleScheduler(
    IDbContextFactory<RafflesDbContext> contexts,
    IModuleStateService modules,
    IGatewayStatus gateway,
    RaffleDrawer drawer,
    RafflePoster poster,
    TimeProvider time,
    ILogger<RaffleScheduler> logger)
{
    private static readonly TimeSpan _pendingTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Draws ended raffles and announces winners that could not be announced before.</summary>
    public async Task DrawDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        List<long> due;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            // Left behind if the bot has crashed while posting.
            await context.Raffles
                .Where(raffle => raffle.Status == RaffleStatus.Pending && raffle.CreatedAt < now - _pendingTimeout)
                .ExecuteDeleteAsync(cancellationToken);
            if (!gateway.IsConnected)
            {
                return;
            }

            var guildIds = await modules.GetEnabledGuildsAsync(RafflesModule.Id, cancellationToken);
            due = await context.Raffles
                .Where(raffle => guildIds.Contains(raffle.GuildId)
                    && ((raffle.Status == RaffleStatus.Active && raffle.EndsAt <= now)
                        || (raffle.Status == RaffleStatus.Drawn && (raffle.RetryAt == null || raffle.RetryAt <= now))))
                .OrderBy(raffle => raffle.EndsAt)
                .Select(raffle => raffle.Id)
                .ToListAsync(cancellationToken);
        }

        await ForEachAsync(due, async id =>
        {
            var drawn = await drawer.DrawAsync(id, endNow: false, cancellationToken);
            // Already finished: the winners are saved and only have to be announced.
            if ((drawn.Succeeded || drawn.Error.Code == RaffleErrors.AlreadyFinished)
                && (await poster.PublishResultAsync(id, cancellationToken)).Succeeded)
            {
                await poster.RefreshAsync(id, cancellationToken);
            }
        });
    }

    public async Task RefreshOutdatedAsync(CancellationToken cancellationToken)
    {
        if (!gateway.IsConnected)
        {
            return;
        }

        var guildIds = await modules.GetEnabledGuildsAsync(RafflesModule.Id, cancellationToken);
        List<long> outdated;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            outdated = await context.Raffles
                .Where(raffle => guildIds.Contains(raffle.GuildId) && raffle.MessageId != null
                    && (raffle.DisplayedEntries == null
                        || (raffle.Status == RaffleStatus.Active && raffle.DisplayedEntries
                            != context.Entries.Count(entry => entry.RaffleId == raffle.Id))))
                .Select(raffle => raffle.Id)
                .ToListAsync(cancellationToken);
        }

        await ForEachAsync(outdated, id => poster.RefreshAsync(id, cancellationToken));
    }

    /// <summary>One raffle must not stop the others.</summary>
    private async Task ForEachAsync(List<long> ids, Func<long, Task> action)
    {
        foreach (var id in ids)
        {
            try
            {
                await action(id);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception, id);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Raffle {RaffleId} could not be processed")]
    private partial void LogFailed(Exception exception, long raffleId);
}
