using Discord;

namespace DiscordBot.Core.Guilds;

/// <summary>Discord's permission rules, see https://discord.com/developers/docs/topics/permissions.</summary>
public static class PermissionCalculator
{
    private const GuildPermission All = (GuildPermission)ulong.MaxValue;

    public static GuildPermission ForGuild(GuildSnapshot guild, ulong userId, IReadOnlySet<ulong> roleIds)
    {
        if (guild.OwnerId == userId)
        {
            return All;
        }

        var permissions = guild.Roles
            .Where(role => role.Id == guild.Id || roleIds.Contains(role.Id))
            .Aggregate(default(GuildPermission), (sum, role) => sum | role.Permissions);
        return permissions.HasFlag(GuildPermission.Administrator) ? All : permissions;
    }

    public static ChannelPermission ForChannel(
        GuildSnapshot guild, ChannelSnapshot channel, ulong userId, IReadOnlySet<ulong> roleIds)
    {
        var guildPermissions = ForGuild(guild, userId, roleIds);
        var permissions = (ChannelPermission)guildPermissions;
        if (guildPermissions == All)
        {
            return permissions;
        }

        Apply(channel.Overwrites.Where(overwrite =>
            overwrite.TargetType == PermissionTarget.Role && overwrite.TargetId == guild.Id));
        Apply(channel.Overwrites.Where(overwrite =>
            overwrite.TargetType == PermissionTarget.Role && overwrite.TargetId != guild.Id
            && roleIds.Contains(overwrite.TargetId)));
        Apply(channel.Overwrites.Where(overwrite =>
            overwrite.TargetType == PermissionTarget.User && overwrite.TargetId == userId));

        // Without access to the channel, no other permission counts.
        return permissions.HasFlag(ChannelPermission.ViewChannel) ? permissions : default;

        // On the same level, allowing wins over denying.
        void Apply(IEnumerable<OverwriteSnapshot> overwrites)
        {
            ChannelPermission allow = default, deny = default;
            foreach (var overwrite in overwrites)
            {
                allow |= overwrite.Allow;
                deny |= overwrite.Deny;
            }

            permissions = (permissions & ~deny) | allow;
        }
    }
}
