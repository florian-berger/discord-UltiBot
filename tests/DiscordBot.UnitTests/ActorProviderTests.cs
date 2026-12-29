using Discord;
using DiscordBot.Core.Guilds;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiscordBot.UnitTests;

public sealed class ActorProviderTests : IDisposable
{
    private readonly TestGuild _guild = new();
    private readonly MutableTime _time = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly ActorProvider _actors;

    public ActorProviderTests() =>
        _actors = new ActorProvider(_guild, _cache, _time, NullLogger<ActorProvider>.Instance);

    public void Dispose() => _cache.Dispose();

    [Theory]
    [InlineData(GuildPermission.Administrator, true)]
    [InlineData(GuildPermission.ManageGuild, true)]
    [InlineData(GuildPermission.ManageRoles, false)]
    [InlineData(GuildPermission.ManageChannels, false)]
    public void Admins_are_recognized_by_the_permissions_of_their_roles(GuildPermission permission, bool isAdmin)
    {
        _guild.RoleAPermissions = permission;

        Assert.Equal(isAdmin, _actors.FromInteraction(TestGuild.Member(TestGuild.UserId, TestGuild.RoleA))!.IsGuildAdmin);
        Assert.False(_actors.FromInteraction(TestGuild.Member(TestGuild.UserId, TestGuild.RoleB))!.IsGuildAdmin);
    }

    [Fact]
    public void The_owner_is_admin_without_any_role() =>
        Assert.True(_actors.FromInteraction(TestGuild.Member(TestGuild.OwnerId))!.IsGuildAdmin);

    [Fact]
    public async Task Role_changes_take_effect_after_60_seconds()
    {
        var token = TestContext.Current.CancellationToken;
        _guild.RoleAPermissions = GuildPermission.ManageGuild;
        _guild.FetchMember = user => TestGuild.Member(user, TestGuild.RoleA);
        Assert.True((await _actors.GetForWebAsync(TestGuild.GuildId, TestGuild.UserId, token))!.IsGuildAdmin);

        _guild.FetchMember = user => TestGuild.Member(user);
        _time.Now += TimeSpan.FromSeconds(59);
        Assert.True((await _actors.GetForWebAsync(TestGuild.GuildId, TestGuild.UserId, token))!.IsGuildAdmin);
        Assert.Equal(1, _guild.FetchCount);

        _time.Now += TimeSpan.FromSeconds(1);
        Assert.False((await _actors.GetForWebAsync(TestGuild.GuildId, TestGuild.UserId, token))!.IsGuildAdmin);
    }

    [Fact]
    public async Task Access_is_denied_for_strangers_and_when_Discord_fails()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.Null(await _actors.GetForWebAsync(TestGuild.GuildId, 1, token));

        _guild.FetchMember = _ => throw new HttpRequestException();
        Assert.Null(await _actors.GetForWebAsync(TestGuild.GuildId, 2, token));

        // Not cached, so the next attempt succeeds.
        _guild.FetchMember = user => TestGuild.Member(user);
        Assert.NotNull(await _actors.GetForWebAsync(TestGuild.GuildId, 2, token));
    }

    [Fact]
    public void A_timeout_only_counts_until_it_ends()
    {
        var member = TestGuild.Member(TestGuild.UserId) with { TimedOutUntil = _time.Now + TimeSpan.FromMinutes(5) };
        Assert.True(_actors.FromInteraction(member)!.IsTimedOut);

        _time.Now += TimeSpan.FromMinutes(5);
        Assert.False(_actors.FromInteraction(member)!.IsTimedOut);
    }

    private sealed class MutableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
