using System.Collections.Concurrent;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Modules;

/// <summary>Registers the commands of all enabled modules of a guild at Discord.</summary>
public interface ICommandRegistrar
{
    Task SyncAsync(ulong guildId, CancellationToken cancellationToken);
}

public sealed partial class ModuleStateService(
    IDbContextFactory<CoreDbContext> contexts,
    ModuleRegistry registry,
    IGuildDirectory guilds,
    IAuditLog auditLog,
    ICommandRegistrar commands,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<ModuleStateService> logger) : IModuleStateService, IDisposable
{
    private readonly ConcurrentDictionary<ulong, IReadOnlySet<string>> _enabledModules = new();

    // Loading and changing must not overlap, otherwise an outdated state could end up in the cache.
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async ValueTask<bool> IsEnabledAsync(
        ulong guildId, string moduleId, CancellationToken cancellationToken = default)
    {
        if (registry.Find(moduleId) is not { Availability.IsAvailable: true })
        {
            return false;
        }

        if (!_enabledModules.TryGetValue(guildId, out var enabled))
        {
            enabled = await LoadAsync(guildId, cancellationToken);
        }

        return enabled.Contains(moduleId);
    }

    public async Task<IReadOnlyList<ulong>> GetEnabledGuildsAsync(
        string moduleId, CancellationToken cancellationToken = default)
    {
        if (registry.Find(moduleId) is not { Availability.IsAvailable: true })
        {
            return [];
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Guilds
            .Where(guild => guild.LeftAt == null && context.GuildModules.Any(module =>
                module.GuildId == guild.GuildId && module.ModuleId == moduleId && module.Enabled))
            .Select(guild => guild.GuildId)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result> SetEnabledAsync(
        Actor actor, string moduleId, bool enabled, CancellationToken cancellationToken = default)
    {
        var authorization = ModuleAuthorizer.AuthorizeAdmin(actor, guilds);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        if (registry.Find(moduleId) is not { } module)
        {
            return new Error(ErrorCodes.ModuleNotFound);
        }

        if (enabled && !module.Availability.IsAvailable)
        {
            return new Error(ErrorCodes.ModuleUnavailable);
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            if (!await context.Guilds.AnyAsync(
                    guild => guild.GuildId == actor.GuildId && guild.LeftAt == null, cancellationToken))
            {
                return new Error(ErrorCodes.GuildNotFound);
            }

            var state = await context.GuildModules.FindAsync([actor.GuildId, moduleId], cancellationToken);
            if ((state?.Enabled ?? false) == enabled)
            {
                return Result.Success;
            }

            if (enabled)
            {
                // Before the module becomes active, e.g. to skip everything that happened while it was off.
                await RunLifecycleAsync(moduleId, hook => hook.OnEnabledAsync(actor.GuildId, cancellationToken));
            }

            if (state is null)
            {
                state = new GuildModule { GuildId = actor.GuildId, ModuleId = moduleId };
                context.GuildModules.Add(state);
            }

            state.Enabled = enabled;
            state.UpdatedAt = time.GetUtcNow();
            state.UpdatedBy = actor.UserId;
            await context.SaveChangesAsync(cancellationToken);
            _enabledModules.TryRemove(actor.GuildId, out _);
        }
        finally
        {
            _lock.Release();
        }

        if (!enabled)
        {
            await RunLifecycleAsync(moduleId, hook => hook.OnDisabledAsync(actor.GuildId, cancellationToken));
        }

        await auditLog.RecordAsync(
            actor, enabled ? "module.enabled" : "module.disabled", new { module = moduleId }, cancellationToken);

        try
        {
            await commands.SyncAsync(actor.GuildId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The module works already. The registration is repeated at the next connection.
            LogSyncFailed(exception, actor.GuildId);
        }

        return Result.Success;
    }

    /// <summary>Must be called when the bot joins or leaves a guild.</summary>
    public void Invalidate(ulong guildId) => _enabledModules.TryRemove(guildId, out _);

    public void Dispose() => _lock.Dispose();

    private async Task<IReadOnlySet<string>> LoadAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            var enabled = await context.GuildModules
                .Where(module => module.GuildId == guildId && module.Enabled
                    && context.Guilds.Any(guild => guild.GuildId == guildId && guild.LeftAt == null))
                .Select(module => module.ModuleId)
                .ToHashSetAsync(cancellationToken);
            return _enabledModules[guildId] = enabled;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RunLifecycleAsync(string moduleId, Func<IModuleLifecycle, Task> run)
    {
        await using var scope = scopes.CreateAsyncScope();
        foreach (var hook in scope.ServiceProvider.GetServices<IModuleLifecycle>().Where(hook => hook.ModuleId == moduleId))
        {
            await run(hook);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Commands of guild {GuildId} could not be updated")]
    private partial void LogSyncFailed(Exception exception, ulong guildId);
}
