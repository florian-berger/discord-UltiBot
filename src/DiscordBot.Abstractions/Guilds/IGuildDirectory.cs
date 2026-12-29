using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Guilds;

public sealed record GuildInfo(ulong Id, string Name, string? IconUrl);

/// <param name="BotCanPost">False if the bot lacks permissions in this channel.</param>
public sealed record ChannelInfo(ulong Id, string Name, string? CategoryName, bool BotCanPost);

/// <param name="Color">RGB value, 0 for no color.</param>
public sealed record RoleInfo(ulong Id, string Name, uint Color);

/// <param name="Id">For @everyone, this equals the guild ID.</param>
/// <param name="Color">RGB value, 0 for no color.</param>
/// <param name="BotCanMention">
/// False if a mention by the bot would not notify anyone, because the role is not mentionable for everyone and the bot
/// lacks the permission to mention all roles.
/// </param>
public sealed record MentionableRole(ulong Id, string Name, uint Color, bool BotCanMention)
{
    public string DisplayName => Name.StartsWith('@') ? Name : $"@{Name}";
}

/// <summary>Guilds, channels and roles. Never returns names of channels that are hidden from the actor.</summary>
public interface IGuildDirectory
{
    /// <summary>Null if the bot is not in the guild.</summary>
    GuildInfo? FindGuild(ulong guildId);

    /// <summary>All roles except @everyone, highest first.</summary>
    IReadOnlyList<RoleInfo> GetRoles(ulong guildId);

    /// <summary>The channels the actor can see and write in, in the order shown by Discord.</summary>
    IReadOnlyList<ChannelInfo> GetPostableChannels(Actor actor);

    /// <summary>Null if the channel is hidden from the actor or does not exist. Callers cannot tell the difference.</summary>
    ChannelInfo? FindVisibleChannel(Actor actor, ulong channelId);

    /// <summary>Checks that both the actor and the bot can post in the channel.</summary>
    Result<ChannelInfo> CheckPostable(Actor actor, ulong channelId);

    /// <summary>
    /// The roles the actor could notify in this channel themselves, @everyone first if allowed, then the highest.
    /// Empty if the channel is hidden from them.
    /// </summary>
    IReadOnlyList<MentionableRole> GetMentionableRoles(Actor actor, ulong channelId);

    /// <summary>Checks that both the actor and the bot can notify all of these roles in the channel.</summary>
    Result CheckMentionable(Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds);

    /// <summary>
    /// For roles that were chosen earlier: whether the bot can still notify them in the channel. Deleted roles are
    /// left out. Null if the guild is currently unknown.
    /// </summary>
    IReadOnlyList<MentionableRole>? FindRoles(ulong guildId, ulong channelId, IReadOnlyCollection<ulong> roleIds);
}
