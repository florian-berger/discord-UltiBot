using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Guilds;

public interface IGuildMembers
{
    /// <summary>
    /// The first of these users who are still members of the guild, in the given order. Asks Discord for each user, so
    /// <paramref name="count"/> should be small.
    /// </summary>
    /// <returns>An error if Discord cannot be reached.</returns>
    Task<Result<IReadOnlyList<GuildMember>>> TakeMembersAsync(
        ulong guildId, IEnumerable<ulong> userIds, int count, CancellationToken cancellationToken = default);
}
