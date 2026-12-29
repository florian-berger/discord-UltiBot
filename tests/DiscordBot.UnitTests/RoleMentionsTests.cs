using Discord;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;

namespace DiscordBot.UnitTests;

public sealed class RoleMentionsTests
{
    private readonly TestGuild _guild = new();
    private readonly GuildDirectory _directory;

    public RoleMentionsTests() => _directory = new GuildDirectory(_guild);

    private string? Check(ulong[] roles, params ulong[] actorRoles)
    {
        var actor = TestGuild.Actor(TestGuild.UserId, actorRoles);
        var error = _directory.CheckMentionable(actor, TestGuild.ChannelId, roles).Error?.Code;
        // The selection and the check before posting must never disagree.
        var selectable = _directory.GetMentionableRoles(actor, TestGuild.ChannelId)
            .Where(role => role.BotCanMention).Select(role => role.Id).ToHashSet();
        Assert.Equal(error is null, roles.All(selectable.Contains));
        return error;
    }

    [Theory]
    [InlineData("<@&21> <@&22>", new ulong[] { 21, 22 })]
    [InlineData("<@&21><@&22>, <@&21>", new ulong[] { 21, 22 })]
    [InlineData("@everyone <@&21>", new ulong[] { 1, 21 })]
    [InlineData(null, new ulong[0])]
    [InlineData("  ", new ulong[0])]
    [InlineData("Members", null)]
    [InlineData("<@&21> hello", null)]
    [InlineData("<@21>", null)]
    [InlineData("@here", null)]
    [InlineData("<@&99999999999999999999999>", null)]
    public void Reads_several_roles_and_rejects_everything_else(string? text, ulong[]? expected) =>
        Assert.Equal(expected, RoleMentions.Parse(text, TestGuild.GuildId));

    [Fact]
    public void Only_the_given_roles_are_notified()
    {
        var message = new OutgoingMessage().WithRoleMentions(TestGuild.GuildId, [21, 22]);
        Assert.Equal("<@&21> <@&22>", message.Text);
        Assert.Equal([21UL, 22UL], message.Mentions!.RoleIds);
        Assert.Equal(AllowedMentionTypes.None, message.Mentions.AllowedTypes);

        var everyone = new OutgoingMessage().WithRoleMentions(TestGuild.GuildId, [TestGuild.GuildId, 21]);
        Assert.Equal("@everyone <@&21>", everyone.Text);
        Assert.Equal([21UL], everyone.Mentions!.RoleIds);
        Assert.Equal(AllowedMentionTypes.Everyone, everyone.Mentions.AllowedTypes);

        Assert.Null(new OutgoingMessage().WithRoleMentions(TestGuild.GuildId, []).Mentions);
    }

    [Fact]
    public void Members_can_only_mention_mentionable_roles()
    {
        _guild.MentionableRoles.Add(TestGuild.RoleA);
        // Even if everyone could mention it, this setting has no meaning for @everyone.
        _guild.MentionableRoles.Add(TestGuild.GuildId);

        Assert.Null(Check([TestGuild.RoleA]));
        Assert.Equal(ErrorCodes.CannotMentionRole, Check([TestGuild.RoleA, TestGuild.RoleB]));
        Assert.Equal(ErrorCodes.CannotMentionRole, Check([TestGuild.GuildId]));
        Assert.Equal(ErrorCodes.RoleNotFound, Check([999]));
    }

    [Fact]
    public void Mentioning_all_roles_needs_the_permission_for_user_and_bot()
    {
        _guild.RoleAPermissions = GuildPermission.MentionEveryone;
        ulong[] roles = [TestGuild.GuildId, TestGuild.RoleB];

        Assert.Equal(ErrorCodes.CannotMentionRole, Check(roles));
        Assert.Equal(ErrorCodes.BotCannotMentionRole, Check(roles, TestGuild.RoleA));
        _guild.BotPermissions |= GuildPermission.MentionEveryone;
        Assert.Equal(ErrorCodes.CannotMentionRole, Check(roles));
        Assert.Null(Check(roles, TestGuild.RoleA));

        // Permissions can be taken away in a single channel.
        _guild.Overwrite(TestGuild.RoleA, PermissionTarget.Role, deny: ChannelPermission.MentionEveryone);
        Assert.Equal(ErrorCodes.CannotMentionRole, Check(roles, TestGuild.RoleA));
    }

    [Fact]
    public void Hidden_channels_offer_no_roles_and_the_number_is_limited()
    {
        _guild.MentionableRoles.Add(TestGuild.RoleA);
        Assert.Equal(ErrorCodes.TooManyRoles, _directory.CheckMentionable(
            TestGuild.Actor(TestGuild.OwnerId), TestGuild.ChannelId, [.. Enumerable.Range(1, 11).Select(id => (ulong)id)]).Error!.Code);

        _guild.Overwrite(TestGuild.GuildId, PermissionTarget.Role, deny: ChannelPermission.ViewChannel);
        Assert.Empty(_directory.GetMentionableRoles(TestGuild.Actor(TestGuild.UserId), TestGuild.ChannelId));
    }
}
