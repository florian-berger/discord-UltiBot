namespace DiscordBot.Abstractions.Guilds;

public interface IActorProvider
{
    /// <summary>
    /// The actor for a website user. Null if they are not a member, the bot is not in the guild or Discord cannot
    /// be reached. Role changes take effect within 60 seconds.
    /// </summary>
    Task<Actor?> GetForWebAsync(ulong guildId, ulong userId, CancellationToken cancellationToken = default);

    /// <summary>The actor for a member contained in an interaction. Null if the bot is not in the guild.</summary>
    Actor? FromInteraction(GuildMember member);
}
