using Discord;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;

namespace DiscordBot.UnitTests;

public sealed class GuildDirectoryTests
{
    private readonly TestGuild _guild = new();
    private readonly GuildDirectory _directory;

    public GuildDirectoryTests() => _directory = new GuildDirectory(_guild);

    private bool CanSee(ulong user, params ulong[] roles) =>
        _directory.FindVisibleChannel(TestGuild.Actor(user, roles), TestGuild.ChannelId) is not null;

    private bool CanPost(ulong user, params ulong[] roles)
    {
        var actor = TestGuild.Actor(user, roles);
        var selectable = _directory.GetPostableChannels(actor).Count == 1;
        // The selection and the check before posting must never disagree.
        Assert.Equal(selectable, _directory.CheckPostable(actor, TestGuild.ChannelId).Error?.Code != ErrorCodes.ChannelNotFound);
        return selectable;
    }

    [Fact]
    public void Members_can_post_in_a_public_channel() => Assert.True(CanPost(TestGuild.UserId));

    [Fact]
    public void A_channel_hidden_from_everyone_is_only_visible_with_an_allowed_role()
    {
        _guild.Overwrite(TestGuild.GuildId, PermissionTarget.Role, deny: ChannelPermission.ViewChannel);
        _guild.Overwrite(TestGuild.RoleA, PermissionTarget.Role, allow: ChannelPermission.ViewChannel);

        Assert.False(CanSee(TestGuild.UserId));
        Assert.False(CanSee(TestGuild.UserId, TestGuild.RoleB));
        Assert.True(CanPost(TestGuild.UserId, TestGuild.RoleA));
    }

    [Fact]
    public void A_hidden_channel_gives_the_same_error_as_a_missing_one()
    {
        _guild.Overwrite(TestGuild.GuildId, PermissionTarget.Role, deny: ChannelPermission.ViewChannel);
        var actor = TestGuild.Actor(TestGuild.UserId);

        var hidden = _directory.CheckPostable(actor, TestGuild.ChannelId).Error!;
        var missing = _directory.CheckPostable(actor, 999).Error!;

        Assert.Equal(ErrorCodes.ChannelNotFound, hidden.Code);
        Assert.Equal(missing.Code, hidden.Code);
        Assert.Empty(hidden.Args);
    }

    [Fact]
    public void A_read_only_channel_is_visible_but_not_selectable()
    {
        _guild.Overwrite(TestGuild.GuildId, PermissionTarget.Role, deny: ChannelPermission.SendMessages);

        Assert.True(CanSee(TestGuild.UserId));
        Assert.False(CanPost(TestGuild.UserId));
    }

    [Fact]
    public void Allowing_one_role_wins_over_denying_another()
    {
        _guild.Overwrite(TestGuild.RoleA, PermissionTarget.Role, deny: ChannelPermission.ViewChannel);
        _guild.Overwrite(TestGuild.RoleB, PermissionTarget.Role, allow: ChannelPermission.ViewChannel);

        Assert.False(CanSee(TestGuild.UserId, TestGuild.RoleA));
        Assert.True(CanSee(TestGuild.UserId, TestGuild.RoleA, TestGuild.RoleB));
    }

    [Fact]
    public void A_member_overwrite_wins_over_roles()
    {
        _guild.Overwrite(TestGuild.RoleA, PermissionTarget.Role, allow: ChannelPermission.ViewChannel);
        _guild.Overwrite(TestGuild.UserId, PermissionTarget.User, deny: ChannelPermission.ViewChannel);

        Assert.False(CanSee(TestGuild.UserId, TestGuild.RoleA));
    }

    [Fact]
    public void Owner_and_administrator_see_everything_but_manage_server_does_not()
    {
        _guild.Overwrite(TestGuild.GuildId, PermissionTarget.Role, deny: ChannelPermission.ViewChannel);
        _guild.RoleAPermissions = GuildPermission.Administrator;
        _guild.RoleBPermissions = GuildPermission.ManageGuild;

        Assert.True(CanPost(TestGuild.OwnerId));
        Assert.True(CanPost(TestGuild.UserId, TestGuild.RoleA));
        Assert.False(CanSee(TestGuild.UserId, TestGuild.RoleB));
    }

    [Fact]
    public void Members_in_timeout_cannot_post()
    {
        var actor = TestGuild.Actor(TestGuild.UserId) with { IsTimedOut = true };

        Assert.Empty(_directory.GetPostableChannels(actor));
        Assert.False(_directory.CheckPostable(actor, TestGuild.ChannelId).Succeeded);
    }

    [Fact]
    public void Reports_when_the_bot_itself_cannot_post()
    {
        _guild.BotPermissions = default;
        var actor = TestGuild.Actor(TestGuild.UserId);

        Assert.False(Assert.Single(_directory.GetPostableChannels(actor)).BotCanPost);
        Assert.Equal(ErrorCodes.BotCannotPost, _directory.CheckPostable(actor, TestGuild.ChannelId).Error!.Code);
    }

    [Fact]
    public void Roles_do_not_contain_everyone_and_start_with_the_highest() =>
        Assert.Equal(["Bot", "B", "A"], _directory.GetRoles(TestGuild.GuildId).Select(role => role.Name));

    [Fact]
    public void Nothing_is_found_while_the_guild_is_unavailable()
    {
        _guild.IsAvailable = false;

        Assert.Null(_directory.FindGuild(TestGuild.GuildId));
        Assert.Equal(ErrorCodes.GuildNotFound,
            _directory.CheckPostable(TestGuild.Actor(TestGuild.OwnerId), TestGuild.ChannelId).Error!.Code);
    }
}
