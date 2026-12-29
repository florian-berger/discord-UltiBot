using System.Globalization;
using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Modules.Announcements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class DataTests(PostgreSqlFixture database)
{
    private static async Task CleanUpAsync(TestBot bot)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        foreach (var task in scope.ServiceProvider.GetServices<ICleanupTask>())
        {
            await task.RunAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Migrations_match_the_entities_of_all_contexts()
    {
        await using var bot = await TestBot.StartAsync(database);

        Assert.All(bot.Services.GetServices<MigrationTarget>(), target =>
        {
            using var context = target.CreateContext(bot.Services);
            Assert.False(context.Database.HasPendingModelChanges(), $"{context.GetType().Name} needs a new migration");
        });
    }

    [Fact]
    public async Task Audit_log_entries_are_deleted_after_the_retention_period()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        bot.Time.Now += TimeSpan.FromDays(100);
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, false);
        bot.Time.Now += TimeSpan.FromDays(81);

        await CleanUpAsync(bot);

        Assert.Equal("module.disabled", await bot.QueryAsync(context =>
            context.AuditLog.Select(entry => entry.Action).SingleAsync()));
    }

    [Fact]
    public async Task Data_of_departed_guilds_is_deleted_after_30_days_and_not_before()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.JoinAsync(101);
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(101), AnnouncementsModule.Id, true);
        await bot.Get<RoleGrantService>().SetAsync(TestBot.Admin(), AnnouncementsModule.Id, new HashSet<ulong> { TestBot.RoleId });
        await bot.Get<GuildMembershipService>().HandleLeftAsync(TestBot.GuildId);
        bot.Lifecycle.Calls.Clear();

        bot.Time.Now += TimeSpan.FromDays(29);
        await CleanUpAsync(bot);
        Assert.Equal(2, await bot.QueryAsync(context => context.Guilds.CountAsync()));
        Assert.Empty(bot.Lifecycle.Calls);

        bot.Time.Now += TimeSpan.FromDays(1);
        await CleanUpAsync(bot);

        Assert.Equal(["deleted 100"], bot.Lifecycle.Calls);
        Assert.Equal([101UL], await bot.QueryAsync(context => context.Guilds.Select(guild => guild.GuildId).ToListAsync()));
        Assert.Equal([101UL], await bot.QueryAsync(context => context.GuildModules.Select(module => module.GuildId).ToListAsync()));
        Assert.Equal([101UL], await bot.QueryAsync(context => context.AuditLog.Select(entry => entry.GuildId).ToListAsync()));
        Assert.Equal(0, await bot.QueryAsync(context => context.ModuleRoleGrants.CountAsync()));
    }

    [Fact]
    public async Task Errors_are_translated_into_the_current_language()
    {
        await using var bot = await TestBot.StartAsync(database);
        var errors = bot.Get<IErrorLocalizer>();

        CultureInfo.CurrentUICulture = SupportedLanguages.Find("de")!.Culture;
        Assert.Contains("#allgemein", errors.Localize(new Error(ErrorCodes.BotCannotPost, "allgemein")));
        Assert.StartsWith("Du hast", errors.Localize(new Error(ErrorCodes.AccessDenied)));

        CultureInfo.CurrentUICulture = SupportedLanguages.Fallback.Culture;
        Assert.StartsWith("You do not", errors.Localize(new Error(ErrorCodes.AccessDenied)));
        Assert.StartsWith("Something", errors.Localize(new Error("no.such.code")));
    }
}
