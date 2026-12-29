using DiscordBot.Abstractions.Results;

namespace DiscordBot.Core.Guilds;

/// <summary>Changes to the bot itself in one guild, implemented by the gateway. Authorization is up to the caller.</summary>
public interface IGuildActions
{
    /// <param name="nickname">Null restores the bot's normal name.</param>
    Task<Result> SetNicknameAsync(ulong guildId, string? nickname, CancellationToken cancellationToken = default);

    /// <param name="aboutMe">Null restores the general description.</param>
    Task<Result> SetAboutMeAsync(ulong guildId, string? aboutMe, CancellationToken cancellationToken = default);

    /// <summary>Also succeeds if the bot is no longer in the guild.</summary>
    Task<Result> LeaveAsync(ulong guildId, CancellationToken cancellationToken = default);
}

/// <summary>The bot as set up in Discord. Both values are null until the first connection.</summary>
public interface IBotIdentity
{
    string? Name { get; }
    string? AvatarUrl { get; }
}
