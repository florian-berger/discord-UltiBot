using System.Security.Cryptography;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DiscordBot.Modules.Raffles;

/// <summary>
/// Chooses winners and saves them. Asking Discord who is still a member can take a while, so this happens without a
/// lock: before, the entries are closed; afterwards, the result only counts if nobody else was faster.
/// </summary>
public sealed class RaffleDrawer(IDbContextFactory<RafflesDbContext> contexts, IGuildMembers members, TimeProvider time)
{
    /// <param name="endNow">Closes a raffle that is still running. Otherwise, it must have ended.</param>
    public async Task<Result> DrawAsync(long raffleId, bool endNow, CancellationToken cancellationToken = default)
    {
        ulong guildId;
        int winnerCount;
        ulong[] candidates;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            // Waits for everyone who is entering right now.
            if (await context.LockAsync(raffleId, cancellationToken) is not { Status: RaffleStatus.Active } raffle)
            {
                return new Error(RaffleErrors.AlreadyFinished);
            }

            var now = time.GetUtcNow();
            if (raffle.EndsAt > now)
            {
                if (!endNow)
                {
                    return new Error(RaffleErrors.NotCompleted);
                }

                // From here on nobody can enter. If anything fails below, the scheduler takes over.
                raffle.EndsAt = now;
                await context.SaveChangesAsync(cancellationToken);
            }

            guildId = raffle.GuildId;
            winnerCount = raffle.WinnerCount;
            candidates = await context.Entries
                .Where(entry => entry.RaffleId == raffleId)
                .Select(entry => entry.UserId)
                .ToArrayAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var winners = await ChooseAsync(guildId, candidates, winnerCount, cancellationToken);
        if (!winners.Succeeded)
        {
            return new Error(RaffleErrors.DrawPostponed);
        }

        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            if (await context.LockAsync(raffleId, cancellationToken) is not { Status: RaffleStatus.Active } raffle)
            {
                return new Error(RaffleErrors.AlreadyFinished);
            }

            SaveWinners(context, raffle, winners.Value);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return Result.Success;
    }

    /// <summary>Replaces a winner by someone who has not won this raffle yet.</summary>
    /// <param name="userId">Who to replace. Can be left out if there is only one winner.</param>
    public async Task<Result<GuildMember>> RerollAsync(
        long raffleId, ulong? userId, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var raffle = await context.Raffles.AsNoTracking()
            .SingleOrDefaultAsync(found => found.Id == raffleId, cancellationToken);
        if (raffle is not { Status: RaffleStatus.Completed })
        {
            return new Error(RaffleErrors.NotCompleted);
        }

        var winners = await context.Winners.AsNoTracking()
            .Where(winner => winner.RaffleId == raffleId)
            .ToListAsync(cancellationToken);
        var current = winners.FindAll(winner => winner.ReplacedAt is null);
        if (current.Count == 0)
        {
            return new Error(RaffleErrors.NoWinners);
        }

        if (userId is null && current.Count > 1)
        {
            return new Error(RaffleErrors.ChooseWinner);
        }

        var replacedId = userId ?? current[0].UserId;
        if (!current.Exists(winner => winner.UserId == replacedId))
        {
            return new Error(RaffleErrors.NotAWinner);
        }

        var candidates = await context.Entries
            .Where(entry => entry.RaffleId == raffleId
                && !context.Winners.Any(winner => winner.RaffleId == raffleId && winner.UserId == entry.UserId))
            .Select(entry => entry.UserId)
            .ToArrayAsync(cancellationToken);
        var chosen = await ChooseAsync(raffle.GuildId, candidates, 1, cancellationToken);
        if (!chosen.Succeeded)
        {
            return chosen.Error;
        }

        if (chosen.Value.Count == 0)
        {
            return new Error(RaffleErrors.NoCandidates);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await context.LockAsync(raffleId, cancellationToken) is not { Status: RaffleStatus.Completed } locked)
        {
            return new Error(RaffleErrors.NotCompleted);
        }

        // Someone else may have replaced the same winner in the meantime.
        var replaced = await context.Winners
            .Where(winner => winner.RaffleId == raffleId && winner.UserId == replacedId && winner.ReplacedAt == null)
            .ExecuteUpdateAsync(
                update => update.SetProperty(winner => winner.ReplacedAt, time.GetUtcNow()), cancellationToken);
        if (replaced == 0)
        {
            return new Error(RaffleErrors.NotAWinner);
        }

        SaveWinners(context, locked, chosen.Value);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Drawn at the same time in place of another winner.
            return new Error(RaffleErrors.NotCompleted);
        }

        await transaction.CommitAsync(cancellationToken);
        return chosen.Value[0];
    }

    private Task<Result<IReadOnlyList<GuildMember>>> ChooseAsync(
        ulong guildId, ulong[] candidates, int count, CancellationToken cancellationToken)
    {
        // Every order is equally likely, and nobody can predict it.
        RandomNumberGenerator.Shuffle(candidates.AsSpan());
        return members.TakeMembersAsync(guildId, candidates, count, cancellationToken);
    }

    private void SaveWinners(RafflesDbContext context, Raffle raffle, IReadOnlyList<GuildMember> winners)
    {
        var now = time.GetUtcNow();
        raffle.Status = RaffleStatus.Drawn;
        raffle.DrawnAt = now;
        raffle.RetryAt = null;
        context.Winners.AddRange(winners.Select(winner => new RaffleWinner
        {
            RaffleId = raffle.Id,
            UserId = winner.UserId,
            DisplayName = winner.DisplayName,
            DrawnAt = now,
        }));
    }
}
