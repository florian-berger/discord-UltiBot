using Discord;
using DiscordBot.Abstractions.Guilds;

namespace DiscordBot.Core.Guilds;

/// <summary>What Discord currently reports about a guild. Independent of Discord.Net's cache, so rules can be tested.</summary>
public sealed record GuildSnapshot(
    ulong Id,
    string Name,
    string? IconUrl,
    ulong OwnerId,
    ulong BotUserId,
    IReadOnlySet<ulong> BotRoleIds,
    IReadOnlyList<RoleSnapshot> Roles,
    IReadOnlyList<ChannelSnapshot> Channels,
    string? BotNickname = null);

/// <param name="Id">For @everyone, this equals the guild ID.</param>
/// <param name="IsMentionable">Whether everyone may notify this role.</param>
public sealed record RoleSnapshot(
    ulong Id, string Name, uint Color, int Position, GuildPermission Permissions, bool IsMentionable = false);

/// <summary>A text or announcement channel. Other channel types are left out.</summary>
public sealed record ChannelSnapshot(
    ulong Id,
    string Name,
    int Position,
    string? CategoryName,
    int CategoryPosition,
    IReadOnlyList<OverwriteSnapshot> Overwrites);

public sealed record OverwriteSnapshot(
    ulong TargetId, PermissionTarget TargetType, ChannelPermission Allow, ChannelPermission Deny);

/// <summary>Access to Discord data, implemented by the gateway.</summary>
public interface IGuildSource
{
    /// <summary>Null if the bot is not in the guild or it is currently unavailable.</summary>
    GuildSnapshot? Find(ulong guildId);

    /// <summary>Null if the user is not a member. Throws if Discord cannot be reached.</summary>
    Task<GuildMember?> FetchMemberAsync(ulong guildId, ulong userId, CancellationToken cancellationToken);
}
