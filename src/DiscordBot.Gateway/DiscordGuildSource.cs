using Discord;
using Discord.WebSocket;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Core.Guilds;

namespace DiscordBot.Gateway;

public sealed class DiscordGuildSource(DiscordSocketClient client) : IGuildSource
{
    public GuildSnapshot? Find(ulong guildId)
    {
        // The bot's own member is missing while a guild is unavailable.
        if (client.GetGuild(guildId) is not { CurrentUser: { } bot } guild)
        {
            return null;
        }

        return new GuildSnapshot(
            guild.Id,
            guild.Name,
            guild.IconUrl,
            guild.OwnerId,
            bot.Id,
            bot.Roles.Select(role => role.Id).ToHashSet(),
            [.. guild.Roles.Select(role => new RoleSnapshot(
                role.Id, role.Name, role.Colors.PrimaryColor.RawValue, role.Position,
                (GuildPermission)role.Permissions.RawValue, role.IsMentionable))],
            [.. guild.Channels
                .Where(channel => channel.ChannelType is ChannelType.Text or ChannelType.News)
                .Cast<SocketTextChannel>()
                .Select(ToSnapshot)],
            bot.Nickname);
    }

    public async Task<GuildMember?> FetchMemberAsync(ulong guildId, ulong userId, CancellationToken cancellationToken)
    {
        var user = await client.Rest.GetGuildUserAsync(
            guildId, userId, new RequestOptions { CancelToken = cancellationToken, Timeout = 5000 });
        return user is null ? null : GuildMember.From(user);
    }

    private static ChannelSnapshot ToSnapshot(SocketTextChannel channel) => new(
        channel.Id,
        channel.Name,
        channel.Position,
        channel.Category?.Name,
        channel.Category?.Position ?? 0,
        [.. channel.PermissionOverwrites.Select(overwrite => new OverwriteSnapshot(
            overwrite.TargetId,
            overwrite.TargetType,
            (ChannelPermission)overwrite.Permissions.AllowValue,
            (ChannelPermission)overwrite.Permissions.DenyValue))]);
}
