using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Modules.Raffles;

/// <param name="IsNew">False if the user had already entered.</param>
public sealed record EntryInfo(bool IsNew, DateTimeOffset EndsAt);

/// <summary>
/// Entering and leaving. The only service without a check of the module's permission, because every member may take
/// part. The button is only visible to members who can see the channel, and it is blocked while the module is off.
/// </summary>
public sealed class RaffleEntryService(IDbContextFactory<RafflesDbContext> contexts, TimeProvider time)
{
    public Task<Result<EntryInfo>> EnterAsync(
        ulong guildId, ulong userId, string displayName, long raffleId,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            guildId, raffleId,
            context => context.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO raffles.entries (raffle_id, user_id, display_name, entered_at)
                VALUES ({raffleId}, {(long)userId}, {displayName}, {time.GetUtcNow()}) ON CONFLICT DO NOTHING
                """,
                cancellationToken),
            cancellationToken);

    /// <summary>Also succeeds if the user has not entered.</summary>
    public Task<Result<EntryInfo>> LeaveAsync(
        ulong guildId, ulong userId, long raffleId, CancellationToken cancellationToken = default) =>
        ChangeAsync(
            guildId, raffleId,
            context => context.Entries
                .Where(entry => entry.RaffleId == raffleId && entry.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken),
            cancellationToken);

    private async Task<Result<EntryInfo>> ChangeAsync(
        ulong guildId, long raffleId, Func<RafflesDbContext, Task<int>> change, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var raffle = await context.LockForEntryAsync(raffleId, cancellationToken);
        if (raffle is null || raffle.GuildId != guildId)
        {
            return new Error(RaffleErrors.Gone);
        }

        // Someone can click before the raffle is marked as active, because its message is already visible. The time is
        // checked here, because the draw may happen up to two minutes after the end.
        if (raffle.Status is not (RaffleStatus.Pending or RaffleStatus.Active) || raffle.EndsAt <= time.GetUtcNow())
        {
            return new Error(RaffleErrors.Closed);
        }

        var changed = await change(context);
        await transaction.CommitAsync(cancellationToken);
        return new EntryInfo(changed > 0, raffle.EndsAt);
    }
}
