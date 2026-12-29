using System.Net;
using System.Threading.Channels;
using Discord;
using Discord.Interactions;
using Discord.Net;
using Discord.WebSocket;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Gateway.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DiscordBot.Gateway;

/// <summary>
/// Connects to Discord and passes events on. Guild events are handled one after another in their original order;
/// Discord.Net itself would block the connection meanwhile.
/// </summary>
public sealed partial class DiscordConnectionService(
    DiscordSocketClient client,
    InteractionService interactions,
    CommandCatalog catalog,
    InteractionHandler interactionHandler,
    GuildMembershipService membership,
    BotProfileService profiles,
    ICommandRegistrar commands,
    GatewayStatus status,
    IOptions<DiscordOptions> discordOptions,
    IOptions<BotOptions> botOptions,
    IHostApplicationLifetime lifetime,
    DiscordLog discordLog,
    ILogger<DiscordConnectionService> logger) : BackgroundService
{
    private static readonly TimeSpan _retryDelay = TimeSpan.FromSeconds(10);

    private readonly Channel<Func<CancellationToken, Task>> _events =
        Channel.CreateUnbounded<Func<CancellationToken, Task>>(new UnboundedChannelOptions { SingleReader = true });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await catalog.LoadAsync();

        client.Log += discordLog.WriteAsync;
        interactions.Log += discordLog.WriteAsync;
        client.InteractionCreated += interactionHandler.HandleAsync;
        client.Ready += () => Enqueue(token => RetryAsync(HandleReadyAsync, token));
        client.JoinedGuild += guild => Enqueue(token => HandleJoinedAsync(guild, token));
        client.LeftGuild += guild => Enqueue(token => membership.HandleLeftAsync(guild.Id, token));
        client.GuildUpdated += (_, guild) => Enqueue(token => membership.HandleUpdatedAsync(ToCurrent(guild), token));

        if (!await ConnectAsync(stoppingToken))
        {
            Environment.ExitCode = 1;
            lifetime.StopApplication();
            return;
        }

        try
        {
            await foreach (var handle in _events.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await handle(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogEventFailed(exception);
                }
            }
        }
        finally
        {
            await client.StopAsync();
            await client.LogoutAsync();
        }
    }

    /// <returns>False if the token is invalid, so that trying again is pointless.</returns>
    private async Task<bool> ConnectAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await client.LoginAsync(TokenType.Bot, discordOptions.Value.Token);
                // Logging in does not check the token, and the connection would be retried forever.
                await client.GetApplicationInfoAsync();
                await client.StartAsync();
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException
                or HttpException { HttpCode: HttpStatusCode.Unauthorized })
            {
                LogInvalidToken();
                return false;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogConnectionFailed(exception, _retryDelay);
                await Task.Delay(_retryDelay, cancellationToken);
            }
        }
    }

    /// <summary>Runs after every new connection, so everything here has to be repeatable.</summary>
    private async Task HandleReadyAsync(CancellationToken cancellationToken)
    {
        await SetStatusAsync();

        var guilds = client.Guilds.ToDictionary(guild => guild.Id);
        var (leave, joined) = await membership.ReconcileAsync([.. guilds.Values.Select(ToCurrent)], cancellationToken);
        foreach (var guildId in leave)
        {
            await guilds[guildId].LeaveAsync();
        }

        foreach (var guildId in guilds.Keys.Except(leave))
        {
            await SyncCommandsAsync(guildId, cancellationToken);
        }

        status.SetReady();
        foreach (var guildId in joined)
        {
            await profiles.RestoreAsync(guildId, cancellationToken);
        }

        LogReady(guilds.Count - leave.Count);
    }

    private async Task HandleJoinedAsync(SocketGuild guild, CancellationToken cancellationToken)
    {
        if (await membership.HandleJoinedAsync(ToCurrent(guild), cancellationToken))
        {
            await SyncCommandsAsync(guild.Id, cancellationToken);
            await profiles.RestoreAsync(guild.Id, cancellationToken);
        }
        else
        {
            await guild.LeaveAsync();
        }
    }

    private async Task SyncCommandsAsync(ulong guildId, CancellationToken cancellationToken)
    {
        try
        {
            await commands.SyncAsync(guildId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // E.g. if the bot was added without the "applications.commands" scope. Other guilds are not affected.
            LogSyncFailed(exception, guildId);
        }
    }

    private Task SetStatusAsync()
    {
        var text = botOptions.Value.StatusText;
        return string.IsNullOrWhiteSpace(text) ? Task.CompletedTask
            : botOptions.Value.StatusActivity switch
            {
                BotStatusActivity.Playing => client.SetGameAsync(text, type: ActivityType.Playing),
                BotStatusActivity.Watching => client.SetGameAsync(text, type: ActivityType.Watching),
                BotStatusActivity.Listening => client.SetGameAsync(text, type: ActivityType.Listening),
                BotStatusActivity.Competing => client.SetGameAsync(text, type: ActivityType.Competing),
                _ => client.SetCustomStatusAsync(text),
            };
    }

    private async Task RetryAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await action(cancellationToken);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogEventFailed(exception);
                await Task.Delay(_retryDelay, cancellationToken);
            }
        }
    }

    private Task Enqueue(Func<CancellationToken, Task> handle)
    {
        _events.Writer.TryWrite(handle);
        return Task.CompletedTask;
    }

    private static CurrentGuild ToCurrent(SocketGuild guild) => new(guild.Id, guild.Name, guild.IconId);

    [LoggerMessage(LogLevel.Critical, "Discord rejected the bot token. Please check DISCORD_TOKEN")]
    private partial void LogInvalidToken();

    [LoggerMessage(LogLevel.Error, "The connection to Discord failed, next attempt in {Delay}")]
    private partial void LogConnectionFailed(Exception exception, TimeSpan delay);

    [LoggerMessage(LogLevel.Error, "A Discord event could not be handled")]
    private partial void LogEventFailed(Exception exception);

    [LoggerMessage(LogLevel.Warning, "Commands of guild {GuildId} could not be registered")]
    private partial void LogSyncFailed(Exception exception, ulong guildId);

    [LoggerMessage(LogLevel.Information, "The bot is ready and in {Count} guilds")]
    private partial void LogReady(int count);
}
