using Discord.WebSocket;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Gateway;

public sealed partial class GuildActions(
    DiscordSocketClient client, IGatewayStatus status, ILogger<GuildActions> logger) : IGuildActions
{
    public Task<Result> SetNicknameAsync(
        ulong guildId, string? nickname, CancellationToken cancellationToken = default) =>
        RunAsync(guildId, guild => guild.CurrentUser.ModifyAsync(
            // Discord resets the name when it receives an empty text.
            properties => properties.Nickname = nickname ?? "",
            new Discord.RequestOptions { CancelToken = cancellationToken }));

    public Task<Result> SetAboutMeAsync(
        ulong guildId, string? aboutMe, CancellationToken cancellationToken = default) =>
        RunAsync(guildId, guild => guild.ModifyCurrentUserAsync(
            properties => properties.Bio = aboutMe,
            new Discord.RequestOptions { CancelToken = cancellationToken }));

    public async Task<Result> LeaveAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            guildId, guild => guild.LeaveAsync(new Discord.RequestOptions { CancelToken = cancellationToken }));
        return result.Error?.Code == ErrorCodes.DiscordTargetGone ? Result.Success : result;
    }

    private async Task<Result> RunAsync(ulong guildId, Func<SocketGuild, Task> action)
    {
        if (!status.IsConnected)
        {
            return new Error(ErrorCodes.DiscordUnavailable);
        }

        if (client.GetGuild(guildId) is not { CurrentUser: not null } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        try
        {
            await action(guild);
            return Result.Success;
        }
        catch (Exception exception) when (DiscordPublisher.ToError(exception) is { } error)
        {
            LogFailed(exception, guildId, error.Code);
            return error;
        }
    }

    [LoggerMessage(LogLevel.Warning, "A change to the bot in guild {GuildId} failed: {Code}")]
    private partial void LogFailed(Exception exception, ulong guildId, string code);
}

public sealed class BotIdentity(DiscordSocketClient client) : IBotIdentity
{
    public string? Name => client.CurrentUser is { } user ? user.GlobalName ?? user.Username : null;

    public string? AvatarUrl =>
        client.CurrentUser is { } user ? user.GetAvatarUrl(size: 256) ?? user.GetDefaultAvatarUrl() : null;
}
