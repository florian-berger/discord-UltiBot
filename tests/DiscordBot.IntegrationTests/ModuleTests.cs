using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Modules.Announcements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class ModuleTests(PostgreSqlFixture database)
{
    private const string Module = AnnouncementsModule.Id;

    private static Task<Result> SetAsync(TestBot bot, bool enabled, Actor? actor = null) =>
        bot.Get<IModuleStateService>().SetEnabledAsync(actor ?? TestBot.Admin(), Module, enabled);

    private static async Task<string?> AuthorizeAsync(TestBot bot, Actor actor) =>
        (await bot.Get<IModuleAuthorizer>().AuthorizeModuleAsync(actor, Module)).Error?.Code;

    [Fact]
    public async Task Switching_a_module_adds_and_removes_its_commands()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var states = bot.Get<IModuleStateService>();
        Assert.False(await states.IsEnabledAsync(TestBot.GuildId, Module));

        Assert.True((await SetAsync(bot, true)).Succeeded);
        Assert.True(await states.IsEnabledAsync(TestBot.GuildId, Module));
        Assert.Equal([TestBot.GuildId], await states.GetEnabledGuildsAsync(Module));

        Assert.True((await SetAsync(bot, false)).Succeeded);
        Assert.False(await states.IsEnabledAsync(TestBot.GuildId, Module));
        Assert.Empty(await states.GetEnabledGuildsAsync(Module));

        Assert.Equal([(TestBot.GuildId, 1), (TestBot.GuildId, 0)], bot.Discord.Registrations);
        Assert.Equal(["enabled 100", "disabled 100"], bot.Lifecycle.Calls);
        Assert.Equal(["module.enabled", "module.disabled"], await bot.QueryAsync(context =>
            context.AuditLog.OrderBy(entry => entry.Id).Select(entry => entry.Action).ToListAsync()));
    }

    [Fact]
    public async Task Unchanged_commands_are_not_registered_again()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await SetAsync(bot, true);
        await SetAsync(bot, true);
        await bot.Get<ICommandRegistrar>().SyncAsync(TestBot.GuildId, TestContext.Current.CancellationToken);

        Assert.Single(bot.Discord.Registrations);
    }

    [Fact]
    public async Task A_failed_registration_is_repeated_later()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        bot.Discord.FailRegistration = true;
        Assert.True((await SetAsync(bot, true)).Succeeded);

        bot.Discord.FailRegistration = false;
        await bot.Get<ICommandRegistrar>().SyncAsync(TestBot.GuildId, TestContext.Current.CancellationToken);

        Assert.Equal([(TestBot.GuildId, 1)], bot.Discord.Registrations);
    }

    [Fact]
    public async Task Only_admins_can_switch_modules()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();

        Assert.Equal(ErrorCodes.AccessDenied, (await SetAsync(bot, true, TestBot.Member())).Error!.Code);
        Assert.False(await bot.Get<IModuleStateService>().IsEnabledAsync(TestBot.GuildId, Module));
    }

    [Fact]
    public async Task Access_needs_an_enabled_module_and_admin_rights_or_a_granted_role()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.JoinAsync(101);
        var member = TestBot.Member(roles: TestBot.RoleId);

        Assert.Equal(ErrorCodes.ModuleDisabled, await AuthorizeAsync(bot, TestBot.Admin()));
        await SetAsync(bot, true);
        await SetAsync(bot, true, TestBot.Admin(101));

        Assert.Null(await AuthorizeAsync(bot, TestBot.Admin()));
        Assert.Equal(ErrorCodes.AccessDenied, await AuthorizeAsync(bot, member));

        Assert.True((await bot.Get<RoleGrantService>().SetAsync(
            TestBot.Admin(), Module, new HashSet<ulong> { TestBot.RoleId })).Succeeded);
        Assert.Null(await AuthorizeAsync(bot, member));
        Assert.Equal(ErrorCodes.AccessDenied, await AuthorizeAsync(bot, TestBot.Member()));
        // A grant only counts in its own guild.
        Assert.Equal(ErrorCodes.AccessDenied, await AuthorizeAsync(bot, TestBot.Member(101, TestBot.RoleId)));

        await SetAsync(bot, false);
        Assert.Equal(ErrorCodes.ModuleDisabled, await AuthorizeAsync(bot, member));

        await bot.Get<RoleGrantService>().SetAsync(TestBot.Admin(), Module, new HashSet<ulong>());
        Assert.Equal(ErrorCodes.AccessDenied, await AuthorizeAsync(bot, member));
    }

    [Fact]
    public async Task Everyone_and_unknown_roles_cannot_be_granted_and_members_cannot_grant()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var grants = bot.Get<RoleGrantService>();

        foreach (var role in new[] { TestBot.GuildId, 999UL })
        {
            var result = await grants.SetAsync(TestBot.Admin(), Module, new HashSet<ulong> { role });
            Assert.Equal(ErrorCodes.RoleNotFound, result.Error!.Code);
        }

        var denied = await grants.SetAsync(TestBot.Member(), Module, new HashSet<ulong> { TestBot.RoleId });
        Assert.Equal(ErrorCodes.AccessDenied, denied.Error!.Code);
    }

    [Fact]
    public async Task Modules_are_off_after_leaving_and_restored_when_returning()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await SetAsync(bot, true);
        var states = bot.Get<IModuleStateService>();

        await bot.Get<GuildMembershipService>().HandleLeftAsync(TestBot.GuildId);
        Assert.False(await states.IsEnabledAsync(TestBot.GuildId, Module));
        Assert.Empty(await states.GetEnabledGuildsAsync(Module));

        await bot.JoinAsync();
        Assert.True(await states.IsEnabledAsync(TestBot.GuildId, Module));
        // Discord has deleted the commands, so they have to be sent again.
        await bot.Get<ICommandRegistrar>().SyncAsync(TestBot.GuildId, TestContext.Current.CancellationToken);
        Assert.Equal(2, bot.Discord.Registrations.Count);
    }
}
