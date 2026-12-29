using DiscordBot.Abstractions.Results;

namespace DiscordBot.Modules.Twitch.Api;

public sealed record TwitchUser(string Id, string Login, string Name, string? ImageUrl);

/// <param name="Category">Empty if the streamer has not chosen one.</param>
public sealed record LiveStream(
    string Id, string UserId, string Login, string Name, string Title, string Category, string? PreviewUrl,
    DateTimeOffset StartedAt);

/// <summary>What the module needs from Twitch. Could be replaced by another source such as EventSub.</summary>
public interface ITwitchApi
{
    /// <summary>The most IDs that can be passed at once.</summary>
    const int MaxIds = 100;

    Task<Result<TwitchUser>> FindUserAsync(string login, CancellationToken cancellationToken = default);

    /// <summary>Users that no longer exist are missing in the result.</summary>
    Task<Result<IReadOnlyList<TwitchUser>>> GetUsersAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);

    /// <summary>Whoever is missing in the result is offline. An error says nothing about that.</summary>
    Task<Result<IReadOnlyList<LiveStream>>> GetLiveStreamsAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);
}
