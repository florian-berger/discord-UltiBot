using Discord;

namespace DiscordBot.Abstractions.Guilds;

/// <summary>A member as reported by Discord.</summary>
public sealed record GuildMember(
    ulong UserId,
    ulong GuildId,
    string DisplayName,
    string AvatarUrl,
    IReadOnlySet<ulong> RoleIds,
    DateTimeOffset? TimedOutUntil)
{
    public static GuildMember From(IGuildUser user) => new(
        user.Id,
        user.GuildId,
        user.DisplayName,
        user.GetDisplayAvatarUrl() ?? user.GetDefaultAvatarUrl(),
        // The ID of the @everyone role equals the guild ID.
        user.RoleIds.Where(role => role != user.GuildId).ToHashSet(),
        user.TimedOutUntil);
}
