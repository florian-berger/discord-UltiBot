using DiscordBot.Abstractions.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DiscordBot.Modules.Raffles.Data;

public sealed class RafflesDbContext(DbContextOptions<RafflesDbContext> options) : BotDbContext(options)
{
    public const string SchemaName = "raffles";

    protected override string Schema => SchemaName;

    public DbSet<Raffle> Raffles => Set<Raffle>();
    public DbSet<RaffleEntry> Entries => Set<RaffleEntry>();
    public DbSet<RaffleWinner> Winners => Set<RaffleWinner>();

    /// <summary>
    /// Until the end of the transaction, nobody can enter, leave or change the raffle. Must be the first query for
    /// this raffle in the context, otherwise the values from before the lock would be returned.
    /// </summary>
    public async Task<Raffle?> LockAsync(long id, CancellationToken cancellationToken) =>
        (await Raffles.FromSql($"SELECT * FROM raffles.raffles WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>
    /// Until the end of the transaction, the raffle cannot be changed or drawn. Others can enter at the same time.
    /// </summary>
    public async Task<Raffle?> LockForEntryAsync(long id, CancellationToken cancellationToken) =>
        (await Raffles.FromSql($"SELECT * FROM raffles.raffles WHERE id = {id} FOR SHARE")
            .AsNoTracking().ToListAsync(cancellationToken)).SingleOrDefault();
}

/// <summary>Only used by <c>dotnet ef</c>.</summary>
public sealed class RafflesDbContextDesignTimeFactory : IDesignTimeDbContextFactory<RafflesDbContext>
{
    public RafflesDbContext CreateDbContext(string[] args) =>
        new(DataServiceCollectionExtensions.CreateDesignTimeOptions<RafflesDbContext>(RafflesDbContext.SchemaName));
}
