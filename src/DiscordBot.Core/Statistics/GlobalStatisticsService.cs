using System.Data.Common;
using System.Diagnostics;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using DiscordBot.Core.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DiscordBot.Core.Statistics;

/// <param name="Memory">In bytes.</param>
public sealed record AppStatistics(DateTimeOffset StartedAt, long Memory);

/// <param name="Left">Servers the bot has left, whose data is not deleted yet.</param>
public sealed record ServerStatistics(int Current, int JoinedRecently, int Left);

/// <param name="Users">Different users. One user can be logged in on several devices.</param>
public sealed record LoginStatistics(int Users, int Sessions);

/// <param name="Values">Null if the module could not provide them.</param>
public sealed record ModuleUsage(RegisteredModule Module, int Servers, IReadOnlyList<ModuleStatistic>? Values);

/// <param name="Rows">An estimate by PostgreSQL, because counting would be slow for large tables.</param>
/// <param name="Size">In bytes, including indexes.</param>
public sealed record TableStatistics(string Schema, string Name, long Rows, long Size);

/// <param name="Size">In bytes.</param>
public sealed record DatabaseStatistics(
    string Version, DateTimeOffset StartedAt, long Size, long Connections, int MaxConnections,
    IReadOnlyList<TableStatistics> Tables);

public sealed record GlobalStatistics(
    AppStatistics App, ServerStatistics Servers, LoginStatistics Logins, IReadOnlyList<ModuleUsage> Modules,
    DatabaseStatistics Database);

/// <summary>
/// Numbers about the whole installation for its operators. They must never contain names or other content of servers.
/// </summary>
public sealed partial class GlobalStatisticsService(
    SuperUsers superUsers,
    ModuleRegistry registry,
    IDbContextFactory<CoreDbContext> contexts,
    NpgsqlDataSource dataSource,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<GlobalStatisticsService> logger)
{
    /// <summary>What counts as recently joined.</summary>
    public static readonly TimeSpan RecentPeriod = TimeSpan.FromDays(30);

    public async Task<Result<GlobalStatistics>> GetAsync(ulong? userId, CancellationToken cancellationToken = default)
    {
        if (!superUsers.Contains(userId))
        {
            return new Error(ErrorCodes.AccessDenied);
        }

        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            return new GlobalStatistics(
                GetApp(),
                await GetServersAsync(context, cancellationToken),
                await GetLoginsAsync(context, cancellationToken),
                await GetModulesAsync(context, cancellationToken),
                await GetDatabaseAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is DbException or TimeoutException or InvalidOperationException)
        {
            LogFailed(exception);
            return new Error(ErrorCodes.Unexpected);
        }
    }

    private static AppStatistics GetApp()
    {
        using var process = Process.GetCurrentProcess();
        return new AppStatistics(process.StartTime, process.WorkingSet64);
    }

    private async Task<ServerStatistics> GetServersAsync(CoreDbContext context, CancellationToken cancellationToken)
    {
        var recently = time.GetUtcNow() - RecentPeriod;
        return new ServerStatistics(
            await context.Guilds.CountAsync(guild => guild.LeftAt == null, cancellationToken),
            await context.Guilds.CountAsync(
                guild => guild.LeftAt == null && guild.JoinedAt >= recently, cancellationToken),
            await context.Guilds.CountAsync(guild => guild.LeftAt != null, cancellationToken));
    }

    private async Task<LoginStatistics> GetLoginsAsync(CoreDbContext context, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var active = context.WebSessions.Where(session => session.ExpiresAt > now);
        return new LoginStatistics(
            await active.Select(session => session.UserId).Distinct().CountAsync(cancellationToken),
            await active.CountAsync(cancellationToken));
    }

    private async Task<IReadOnlyList<ModuleUsage>> GetModulesAsync(
        CoreDbContext context, CancellationToken cancellationToken)
    {
        var servers = await context.GuildModules
            .Where(module => module.Enabled
                && context.Guilds.Any(guild => guild.GuildId == module.GuildId && guild.LeftAt == null))
            .GroupBy(module => module.ModuleId)
            .Select(group => new { ModuleId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(module => module.ModuleId, module => module.Count, cancellationToken);

        await using var scope = scopes.CreateAsyncScope();
        var sources = scope.ServiceProvider.GetServices<IModuleStatistics>().ToList();
        var modules = new List<ModuleUsage>();
        foreach (var module in registry.All)
        {
            IReadOnlyList<ModuleStatistic>? values = [];
            try
            {
                if (sources.Find(source => source.ModuleId == module.Id) is { } source)
                {
                    values = await source.GetStatisticsAsync(cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The other numbers are still useful.
                LogModuleFailed(exception, module.Id);
                values = null;
            }

            modules.Add(new ModuleUsage(module, servers.GetValueOrDefault(module.Id), values));
        }

        return modules;
    }

    private async Task<DatabaseStatistics> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var tables = new List<TableStatistics>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT schemaname::text, relname::text, n_live_tup, pg_total_relation_size(relid)
            FROM pg_stat_user_tables
            ORDER BY 4 DESC, 1, 2
            """,
            connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(new TableStatistics(
                    reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        await using var facts = new NpgsqlCommand(
            """
            SELECT current_setting('server_version'), pg_postmaster_start_time(), pg_database_size(current_database()),
                (SELECT count(*) FROM pg_stat_activity WHERE datname = current_database()),
                current_setting('max_connections')::int
            """,
            connection);
        await using var row = await facts.ExecuteReaderAsync(cancellationToken);
        await row.ReadAsync(cancellationToken);
        return new DatabaseStatistics(
            row.GetString(0), row.GetFieldValue<DateTimeOffset>(1), row.GetInt64(2), row.GetInt64(3), row.GetInt32(4),
            tables);
    }

    [LoggerMessage(LogLevel.Error, "The numbers for the admin dashboard could not be loaded")]
    private partial void LogFailed(Exception exception);

    [LoggerMessage(LogLevel.Error, "Module {ModuleId} could not provide its numbers")]
    private partial void LogModuleFailed(Exception exception, string moduleId);
}
