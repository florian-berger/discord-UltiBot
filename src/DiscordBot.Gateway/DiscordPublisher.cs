using System.Net;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Gateway;

public sealed partial class DiscordPublisher(
    DiscordSocketClient client, IGatewayStatus status, ILogger<DiscordPublisher> logger) : IDiscordPublisher
{
    public async Task<Result<ulong>> SendAsync(
        ulong guildId, ulong channelId, OutgoingMessage message, ulong? replyToMessageId = null,
        CancellationToken cancellationToken = default)
    {
        ulong messageId = 0;
        var result = await RunAsync(guildId, channelId, async channel =>
        {
            var sent = await channel.SendMessageAsync(
                message.Text,
                embed: message.Embed,
                options: new RequestOptions { CancelToken = cancellationToken },
                allowedMentions: message.Mentions ?? AllowedMentions.None,
                messageReference: replyToMessageId is { } reply
                    ? new MessageReference(reply, failIfNotExists: false)
                    : null,
                components: message.Components);
            messageId = sent.Id;
        });
        return result.Succeeded ? messageId : result.Error;
    }

    public Task<Result> EditAsync(
        ulong guildId, ulong channelId, ulong messageId, OutgoingMessage message,
        CancellationToken cancellationToken = default) =>
        RunAsync(guildId, channelId, channel => channel.ModifyMessageAsync(
            messageId,
            properties =>
            {
                properties.Content = message.Text ?? "";
                properties.Embed = message.Embed;
                properties.Components = message.Components ?? new ComponentBuilder().Build();
                properties.AllowedMentions = message.Mentions ?? AllowedMentions.None;
            },
            new RequestOptions { CancelToken = cancellationToken }));

    /// <summary>Translates exceptions of Discord.Net into errors that callers can handle.</summary>
    public static Error? ToError(Exception exception) => exception switch
    {
        HttpException
        {
            DiscordCode: DiscordErrorCode.UnknownChannel or DiscordErrorCode.UnknownMessage
            or DiscordErrorCode.UnknownGuild
        } => new Error(ErrorCodes.DiscordTargetGone),
        HttpException { HttpCode: HttpStatusCode.Forbidden } => new Error(ErrorCodes.DiscordMissingAccess),
        HttpException { HttpCode: HttpStatusCode.NotFound } => new Error(ErrorCodes.DiscordTargetGone),
        HttpException { HttpCode: HttpStatusCode.BadRequest } => new Error(ErrorCodes.DiscordRejected),
        HttpException or HttpRequestException or TimeoutException or RateLimitedException =>
            new Error(ErrorCodes.DiscordUnavailable),
        _ => null,
    };

    private async Task<Result> RunAsync(ulong guildId, ulong channelId, Func<ITextChannel, Task> action)
    {
        if (!status.IsConnected || client.GetGuild(guildId) is not { CurrentUser: not null } guild)
        {
            return new Error(ErrorCodes.DiscordUnavailable);
        }

        // Through the guild, so that a channel of another guild is never found.
        if (guild.GetTextChannel(channelId) is not { } channel)
        {
            return new Error(ErrorCodes.DiscordTargetGone);
        }

        try
        {
            await action(channel);
            return Result.Success;
        }
        catch (Exception exception) when (ToError(exception) is { } error)
        {
            LogFailed(exception, channelId, guildId, error.Code);
            return error;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Posting to channel {ChannelId} of guild {GuildId} failed: {Code}")]
    private partial void LogFailed(Exception exception, ulong channelId, ulong guildId, string code);
}
