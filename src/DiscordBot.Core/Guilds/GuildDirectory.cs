using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Core.Guilds;

public sealed class GuildDirectory(IGuildSource source) : IGuildDirectory
{
    private const ChannelPermission BotNeeds =
        ChannelPermission.ViewChannel | ChannelPermission.SendMessages | ChannelPermission.EmbedLinks;

    private const ChannelPermission ActorNeeds = ChannelPermission.ViewChannel | ChannelPermission.SendMessages;

    public GuildInfo? FindGuild(ulong guildId) =>
        source.Find(guildId) is { } guild ? new GuildInfo(guild.Id, guild.Name, guild.IconUrl) : null;

    public IReadOnlyList<RoleInfo> GetRoles(ulong guildId) =>
        source.Find(guildId) is { } guild
            ? [.. guild.Roles
                .Where(role => role.Id != guild.Id)
                .OrderByDescending(role => role.Position)
                .Select(role => new RoleInfo(role.Id, role.Name, role.Color))]
            : [];

    public IReadOnlyList<ChannelInfo> GetPostableChannels(Actor actor) =>
        source.Find(actor.GuildId) is { } guild
            ? [.. guild.Channels
                .Where(channel => CanPost(guild, channel, actor))
                .OrderBy(channel => channel.CategoryName is not null)
                .ThenBy(channel => channel.CategoryPosition)
                .ThenBy(channel => channel.Position)
                .Select(channel => ToInfo(guild, channel))]
            : [];

    public ChannelInfo? FindVisibleChannel(Actor actor, ulong channelId) =>
        source.Find(actor.GuildId) is { } guild
        && guild.Channels.FirstOrDefault(channel => channel.Id == channelId) is { } channel
        && GetPermissions(guild, channel, actor).HasFlag(ChannelPermission.ViewChannel)
            ? ToInfo(guild, channel)
            : null;

    public Result<ChannelInfo> CheckPostable(Actor actor, ulong channelId)
    {
        if (source.Find(actor.GuildId) is not { } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        // The same answer for missing, hidden and read-only channels. The selection contains none of them.
        if (guild.Channels.FirstOrDefault(channel => channel.Id == channelId) is not { } channel
            || !CanPost(guild, channel, actor))
        {
            return new Error(ErrorCodes.ChannelNotFound);
        }

        var info = ToInfo(guild, channel);
        return info.BotCanPost ? info : new Error(ErrorCodes.BotCannotPost, info.Name);
    }

    public IReadOnlyList<MentionableRole> GetMentionableRoles(Actor actor, ulong channelId)
    {
        if (source.Find(actor.GuildId) is not { } guild
            || guild.Channels.FirstOrDefault(channel => channel.Id == channelId) is not { } channel)
        {
            return [];
        }

        var actorPermissions = GetPermissions(guild, channel, actor);
        if (!actorPermissions.HasFlag(ChannelPermission.ViewChannel))
        {
            return [];
        }

        var actorCanMentionAll = actorPermissions.HasFlag(ChannelPermission.MentionEveryone);
        return ToMentionable(guild, channel, guild.Roles.Where(role => actorCanMentionAll || IsMentionable(guild, role)));
    }

    public IReadOnlyList<MentionableRole>? FindRoles(
        ulong guildId, ulong channelId, IReadOnlyCollection<ulong> roleIds) =>
        source.Find(guildId) is { } guild
            ? ToMentionable(
                guild, guild.Channels.FirstOrDefault(channel => channel.Id == channelId),
                guild.Roles.Where(role => roleIds.Contains(role.Id)))
            : null;

    public Result CheckMentionable(Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds)
    {
        if (roleIds.Count == 0)
        {
            return Result.Success;
        }

        if (roleIds.Count > RoleMentions.MaxRoles)
        {
            return new Error(ErrorCodes.TooManyRoles, RoleMentions.MaxRoles);
        }

        var allowed = GetMentionableRoles(actor, channelId).ToDictionary(role => role.Id);
        foreach (var id in roleIds)
        {
            if (allowed.TryGetValue(id, out var role))
            {
                if (!role.BotCanMention)
                {
                    return new Error(ErrorCodes.BotCannotMentionRole, role.DisplayName);
                }
            }
            else
            {
                return source.Find(actor.GuildId)?.Roles.FirstOrDefault(known => known.Id == id) is { } forbidden
                    ? new Error(
                        ErrorCodes.CannotMentionRole,
                        new MentionableRole(id, forbidden.Name, forbidden.Color, false).DisplayName)
                    : new Error(ErrorCodes.RoleNotFound);
            }
        }

        return Result.Success;
    }

    private static List<MentionableRole> ToMentionable(
        GuildSnapshot guild, ChannelSnapshot? channel, IEnumerable<RoleSnapshot> roles)
    {
        var botCanMentionAll = channel is not null
            && PermissionCalculator.ForChannel(guild, channel, guild.BotUserId, guild.BotRoleIds)
                .HasFlag(ChannelPermission.MentionEveryone);
        return [.. roles
            .OrderByDescending(role => role.Id == guild.Id)
            .ThenByDescending(role => role.Position)
            .Select(role => new MentionableRole(
                role.Id, role.Name, role.Color, botCanMentionAll || IsMentionable(guild, role)))];
    }

    /// <summary>The setting has no effect on @everyone, which always needs the permission.</summary>
    private static bool IsMentionable(GuildSnapshot guild, RoleSnapshot role) =>
        role.IsMentionable && role.Id != guild.Id;

    private static bool CanPost(GuildSnapshot guild, ChannelSnapshot channel, Actor actor)
    {
        var isExemptFromTimeout = PermissionCalculator.ForGuild(guild, actor.UserId, actor.RoleIds)
            .HasFlag(GuildPermission.Administrator);
        return (!actor.IsTimedOut || isExemptFromTimeout)
            && GetPermissions(guild, channel, actor).HasFlag(ActorNeeds);
    }

    private static ChannelPermission GetPermissions(GuildSnapshot guild, ChannelSnapshot channel, Actor actor) =>
        PermissionCalculator.ForChannel(guild, channel, actor.UserId, actor.RoleIds);

    private static ChannelInfo ToInfo(GuildSnapshot guild, ChannelSnapshot channel) => new(
        channel.Id,
        channel.Name,
        channel.CategoryName,
        PermissionCalculator.ForChannel(guild, channel, guild.BotUserId, guild.BotRoleIds).HasFlag(BotNeeds));
}
