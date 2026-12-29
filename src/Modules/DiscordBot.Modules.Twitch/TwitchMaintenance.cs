using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Twitch.Data;
using DiscordBot.Modules.Twitch.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Twitch;

public sealed class TwitchLifecycle(
    IDbContextFactory<TwitchDbContext> contexts, IStringLocalizer<Texts> texts, TimeProvider time) : IModuleLifecycle
{
    public string ModuleId => TwitchModule.Id;

    /// <summary>Streams that started while the module was off are not posted.</summary>
    public async Task OnEnabledAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Subscriptions
            .Where(subscription => subscription.GuildId == guildId)
            .ExecuteUpdateAsync(
                update => update.SetProperty(subscription => subscription.ActiveSince, time.GetUtcNow()),
                cancellationToken);
    }

    public async Task<string?> DescribeActivityAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var count = await context.Subscriptions.CountAsync(
            subscription => subscription.GuildId == guildId && !subscription.Paused, cancellationToken);
        return count switch
        {
            0 => null,
            1 => texts["Activity.One"].Value,
            _ => texts["Activity.Many", count].Value,
        };
    }

    public async Task DeleteGuildDataAsync(ulong guildId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Subscriptions
            .Where(subscription => subscription.GuildId == guildId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}

/// <summary>Deletes streamers that no server observes any more.</summary>
public sealed class TwitchCleanup(IDbContextFactory<TwitchDbContext> contexts) : ICleanupTask
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Streamers
            .Where(streamer => !context.Subscriptions.Any(subscription => subscription.StreamerId == streamer.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
