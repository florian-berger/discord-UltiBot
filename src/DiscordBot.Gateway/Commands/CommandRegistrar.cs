using Discord.Interactions;
using DiscordBot.Core.Data;
using DiscordBot.Core.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Gateway.Commands;

/// <summary>Sends commands to Discord, replaceable in tests.</summary>
public interface ICommandSender
{
    /// <summary>Replaces all commands of the guild.</summary>
    Task ReplaceAsync(ulong guildId, ModuleInfo[] modules);
}

public sealed class CommandSender(InteractionService interactions) : ICommandSender
{
    public Task ReplaceAsync(ulong guildId, ModuleInfo[] modules) =>
        interactions.AddModulesToGuildAsync(guildId, deleteMissing: true, modules);
}

public sealed partial class CommandRegistrar(
    IDbContextFactory<CoreDbContext> contexts,
    ModuleRegistry registry,
    CommandCatalog catalog,
    ICommandSender sender,
    ILogger<CommandRegistrar> logger) : ICommandRegistrar, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task SyncAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken);
            if (await context.Guilds.FindAsync([guildId], cancellationToken) is not { LeftAt: null } guild)
            {
                return;
            }

            var enabled = await context.GuildModules
                .Where(module => module.GuildId == guildId && module.Enabled)
                .Select(module => module.ModuleId)
                .ToHashSetAsync(cancellationToken);
            enabled.RemoveWhere(id => registry.Find(id) is not { Availability.IsAvailable: true });

            var hash = catalog.ComputeHash(enabled);
            if (guild.CommandsHash == hash)
            {
                return;
            }

            await sender.ReplaceAsync(guildId, catalog.GetCommandModules(enabled));
            guild.CommandsHash = hash;
            await context.SaveChangesAsync(cancellationToken);
            LogRegistered(guildId, enabled.Count);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();

    [LoggerMessage(LogLevel.Information, "Registered the commands of {Count} modules in guild {GuildId}")]
    private partial void LogRegistered(ulong guildId, int count);
}
