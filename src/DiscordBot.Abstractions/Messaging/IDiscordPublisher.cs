using Discord;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Messaging;

/// <param name="Mentions">Who may be notified. Nobody by default, so content from outside can never ping.</param>
public sealed record OutgoingMessage(
    Embed? Embed = null, string? Text = null, MessageComponent? Components = null, AllowedMentions? Mentions = null);

/// <summary>The only way to post to Discord, so that tests can replace it.</summary>
public interface IDiscordPublisher
{
    /// <returns>The ID of the new message.</returns>
    Task<Result<ulong>> SendAsync(
        ulong guildId, ulong channelId, OutgoingMessage message, ulong? replyToMessageId = null,
        CancellationToken cancellationToken = default);

    Task<Result> EditAsync(
        ulong guildId, ulong channelId, ulong messageId, OutgoingMessage message,
        CancellationToken cancellationToken = default);
}

public static class PublishErrors
{
    /// <summary>True if trying again is pointless until someone changes something in Discord.</summary>
    public static bool IsPermanent(Error error) => error.Code != ErrorCodes.DiscordUnavailable;
}
