using DiscordBot.Abstractions.Guilds;

namespace DiscordBot.Abstractions.Auditing;

public interface IAuditLog
{
    /// <param name="action">Code such as <c>rss.feed.added</c>, translated when shown.</param>
    /// <param name="details">
    /// Stored as JSON. Refer to a channel by its ID as <c>channel</c>, so that names of hidden channels are not
    /// revealed later. A <c>title</c> is only shown to readers who can see that channel.
    /// </param>
    Task RecordAsync(Actor actor, string action, object? details = null, CancellationToken cancellationToken = default);
}
