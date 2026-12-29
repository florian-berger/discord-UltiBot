using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Core.Guilds;

namespace DiscordBot.UnitTests;

/// <summary>A small server. Members can see and write in channels unless a test changes that.</summary>
internal sealed class TestGuild : IGuildSource
{
    public const ulong GuildId = 1;
    public const ulong OwnerId = 10;
    public const ulong BotId = 11;
    public const ulong UserId = 12;
    public const ulong RoleA = 21;
    public const ulong RoleB = 22;
    public const ulong ChannelId = 31;

    public GuildPermission Everyone { get; set; } = GuildPermission.ViewChannel | GuildPermission.SendMessages;
    public GuildPermission RoleAPermissions { get; set; }
    public GuildPermission RoleBPermissions { get; set; }
    public GuildPermission BotPermissions { get; set; } = GuildPermission.EmbedLinks;
    public List<OverwriteSnapshot> Overwrites { get; } = [];
    public HashSet<ulong> MentionableRoles { get; } = [];
    public bool IsAvailable { get; set; } = true;
    public Func<ulong, GuildMember?> FetchMember { get; set; } = _ => null;
    public int FetchCount { get; private set; }

    public GuildSnapshot Snapshot => new(
        GuildId, "Test", null, OwnerId, BotId, new HashSet<ulong> { GuildId, 23 },
        [
            new RoleSnapshot(GuildId, "@everyone", 0, 0, Everyone, MentionableRoles.Contains(GuildId)),
            new RoleSnapshot(RoleA, "A", 0, 1, RoleAPermissions, MentionableRoles.Contains(RoleA)),
            new RoleSnapshot(RoleB, "B", 0, 2, RoleBPermissions, MentionableRoles.Contains(RoleB)),
            new RoleSnapshot(23, "Bot", 0, 3, BotPermissions),
        ],
        [new ChannelSnapshot(ChannelId, "general", 0, null, 0, Overwrites)]);

    public GuildSnapshot? Find(ulong guildId) => IsAvailable && guildId == GuildId ? Snapshot : null;

    public Task<GuildMember?> FetchMemberAsync(ulong guildId, ulong userId, CancellationToken cancellationToken)
    {
        FetchCount++;
        return Task.FromResult(FetchMember(userId));
    }

    public void Overwrite(
        ulong target, PermissionTarget type, ChannelPermission allow = default, ChannelPermission deny = default) =>
        Overwrites.Add(new OverwriteSnapshot(target, type, allow, deny));

    public static GuildMember Member(ulong userId, params ulong[] roles) =>
        new(userId, GuildId, "User", "", roles.ToHashSet(), null);

    public static Actor Actor(ulong userId, params ulong[] roles) =>
        new(userId, GuildId, "User", "", false, roles.ToHashSet(), ActorSource.Web);
}
