using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Modules.Raffles;

/// <summary>
/// Brings the messages in Discord to the state of the database. Singleton: for each raffle, only one call at a time
/// talks to Discord, so nothing is announced twice and an old state never overwrites a newer one.
/// </summary>
public sealed partial class RafflePoster(
    IDbContextFactory<RafflesDbContext> contexts,
    IDiscordPublisher publisher,
    RaffleMessages messages,
    TimeProvider time,
    ILogger<RafflePoster> logger) : IDisposable
{
    private static readonly TimeSpan _retryDelay = TimeSpan.FromHours(1);

    /// <summary>After this time, the winners are only visible on the website.</summary>
    private static readonly TimeSpan _giveUpAfter = TimeSpan.FromDays(1);

    // Raffles share the locks by their ID, so their number stays constant.
    private readonly SemaphoreSlim[] _locks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>Announces the winners who have not been announced yet and completes the raffle.</summary>
    public async Task<Result> PublishResultAsync(long raffleId, CancellationToken cancellationToken = default)
    {
        var gate = _locks[raffleId % _locks.Length];
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            // Nothing else changes a raffle with this status, so it stays valid without a lock in the database.
            if (await context.Raffles.FindAsync([raffleId], cancellationToken) is not { Status: RaffleStatus.Drawn } raffle)
            {
                return Result.Success;
            }

            var winners = await context.Winners
                .Where(winner => winner.RaffleId == raffleId && winner.ReplacedAt == null)
                .OrderBy(winner => winner.DrawnAt).ThenBy(winner => winner.UserId)
                .ToListAsync(cancellationToken);
            var isFirst = raffle.ResultMessageId is null;
            var announced = isFirst ? winners : winners.FindAll(winner => winner.AnnouncedAt is null);
            var now = time.GetUtcNow();
            if (isFirst || announced.Count > 0)
            {
                var message = await messages.CreateResultAsync(
                    raffle, [.. announced.Select(winner => winner.UserId)], !isFirst, cancellationToken);
                var sent = await publisher.SendAsync(
                    raffle.GuildId, raffle.ChannelId, message, raffle.MessageId, cancellationToken);
                if (!sent.Succeeded)
                {
                    await SaveFailureAsync(context, raffle, sent.Error, now);
                    return sent.Error;
                }

                raffle.ResultMessageId ??= sent.Value;
                announced.ForEach(winner => winner.AnnouncedAt = now);
            }

            raffle.LastError = null;
            Complete(raffle, now);
            // Not cancelled, because the message is already visible.
            await context.SaveChangesAsync(CancellationToken.None);
            return Result.Success;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Updates the raffle's own message, e.g. the number of entries.</summary>
    /// <returns>An error if it is worth trying again.</returns>
    public async Task<Result> RefreshAsync(long raffleId, CancellationToken cancellationToken = default)
    {
        var gate = _locks[raffleId % _locks.Length];
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            if (await context.Raffles.AsNoTracking().SingleOrDefaultAsync(
                    found => found.Id == raffleId, cancellationToken) is not { MessageId: { } messageId } raffle)
            {
                return Result.Success;
            }

            var entries = await context.Entries.CountAsync(entry => entry.RaffleId == raffleId, cancellationToken);
            var winners = await context.Winners
                .Where(winner => winner.RaffleId == raffleId && winner.ReplacedAt == null)
                .OrderBy(winner => winner.DrawnAt).ThenBy(winner => winner.UserId)
                .Select(winner => winner.UserId)
                .ToListAsync(cancellationToken);
            var edited = await publisher.EditAsync(
                raffle.GuildId, raffle.ChannelId, messageId,
                await messages.CreateRaffleAsync(raffle, entries, winners, cancellationToken), cancellationToken);
            if (!edited.Succeeded && !PublishErrors.IsPermanent(edited.Error))
            {
                return edited;
            }

            // Also after a permanent error, for example if someone has deleted the message. If the raffle was changed
            // in the meantime, the message is still outdated.
            await context.Raffles
                .Where(found => found.Id == raffleId && found.Status == raffle.Status)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(found => found.DisplayedEntries, entries), CancellationToken.None);
            return Result.Success;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => Array.ForEach(_locks, gate => gate.Dispose());

    private async Task SaveFailureAsync(RafflesDbContext context, Raffle raffle, Error error, DateTimeOffset now)
    {
        // Without a connection, the next run tries again.
        if (!PublishErrors.IsPermanent(error))
        {
            return;
        }

        raffle.LastError = error.Code;
        raffle.RetryAt = now + _retryDelay;
        if (error.Code == ErrorCodes.DiscordTargetGone || now >= raffle.DrawnAt + _giveUpAfter)
        {
            Complete(raffle, now);
            LogGivenUp(raffle.Id, error.Code);
        }

        await context.SaveChangesAsync(CancellationToken.None);
    }

    private static void Complete(Raffle raffle, DateTimeOffset now)
    {
        raffle.Status = RaffleStatus.Completed;
        raffle.FinishedAt = now;
        raffle.RetryAt = null;
        raffle.DisplayedEntries = null;
    }

    [LoggerMessage(LogLevel.Warning, "The winners of raffle {RaffleId} cannot be announced: {Code}")]
    private partial void LogGivenUp(long raffleId, string code);
}
