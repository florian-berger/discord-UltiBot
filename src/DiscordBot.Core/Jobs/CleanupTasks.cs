using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DiscordBot.Core.Jobs;

public sealed class AuditLogCleanup(
    IDbContextFactory<CoreDbContext> contexts, IOptions<BotOptions> options, TimeProvider time) : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var limit = time.GetUtcNow() - TimeSpan.FromDays(options.Value.AuditLogRetentionDays);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.AuditLog.Where(entry => entry.CreatedAt < limit).ExecuteDeleteAsync(cancellationToken);
    }
}

public sealed class WebSessionCleanup(IDbContextFactory<CoreDbContext> contexts, TimeProvider time) : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.WebSessions.Where(session => session.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
    }
}

/// <summary>Deletes all data of guilds whose retention period is over.</summary>
public sealed class DepartedGuildCleanup(
    IDbContextFactory<CoreDbContext> contexts, GuildDataEraser eraser, TimeProvider time) : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        var guildIds = await context.Guilds
            .Where(guild => guild.LeftAt != null && guild.PurgeAt <= now)
            .Select(guild => guild.GuildId)
            .ToListAsync(cancellationToken);

        foreach (var guildId in guildIds)
        {
            await eraser.DeleteAsync(guildId, cancellationToken);
        }
    }
}

public sealed partial class GuildDataEraser(
    IDbContextFactory<CoreDbContext> contexts,
    IEnumerable<IModuleLifecycle> modules,
    ILogger<GuildDataEraser> logger)
{
    /// <summary>Deletes everything stored about a guild the bot has left. Can be repeated after an interruption.</summary>
    public async Task DeleteAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.Guilds.AnyAsync(guild => guild.GuildId == guildId && guild.LeftAt == null, cancellationToken))
        {
            // The bot has been added again in the meantime.
            return;
        }

        foreach (var module in modules)
        {
            await module.DeleteGuildDataAsync(guildId, cancellationToken);
        }

        await context.AuditLog.Where(entry => entry.GuildId == guildId).ExecuteDeleteAsync(cancellationToken);
        // Last, so that an interrupted deletion is repeated. The database also deletes modules and grants.
        await context.Guilds
            .Where(guild => guild.GuildId == guildId && guild.LeftAt != null)
            .ExecuteDeleteAsync(cancellationToken);
        LogDeleted(guildId);
    }

    [LoggerMessage(LogLevel.Information, "All data of guild {GuildId} has been deleted")]
    private partial void LogDeleted(ulong guildId);
}
