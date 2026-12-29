using DiscordBot.Abstractions.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Data;

public sealed partial class DatabaseMigrator(
    IEnumerable<MigrationTarget> targets, IServiceProvider services, ILogger<DatabaseMigrator> logger)
{
    /// <summary>Applies all migrations: core first, then the modules in the order of their registration.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        foreach (var target in targets)
        {
            await using var context = target.CreateContext(services);
            var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);
            foreach (var migration in pending)
            {
                LogMigration(context.GetType().Name, migration);
            }

            await context.Database.MigrateAsync(cancellationToken);
        }
    }

    [LoggerMessage(LogLevel.Information, "Applying migration {Migration} of {Context}")]
    private partial void LogMigration(string context, string migration);
}
