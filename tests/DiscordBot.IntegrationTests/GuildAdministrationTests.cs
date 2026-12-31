using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Auditing;
using DiscordBot.Core.Guilds;
using DiscordBot.Host.Content;
using DiscordBot.Modules.Announcements;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.IntegrationTests;

public sealed class GuildAdministrationTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task Everything_here_is_only_for_admins()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var member = TestBot.Member(roles: TestBot.RoleId);

        string?[] codes =
        [
            (await bot.Get<GuildSettingsService>().UpdateAsync(member, "en", "UTC")).Error?.Code,
            (await bot.Get<BotProfileService>().GetAsync(member)).Error?.Code,
            (await bot.Get<BotProfileService>().SetNicknameAsync(member, "x")).Error?.Code,
            (await bot.Get<BotProfileService>().SetAboutMeAsync(member, "x")).Error?.Code,
            (await bot.Get<GuildRemovalService>().RemoveAsync(member, "Guild 100", false)).Error?.Code,
            (await bot.Get<AuditLogReader>().GetPageAsync(member, new AuditLogFilter(), 1)).Error?.Code,
            (await bot.Get<AuditLogReader>().GetChoicesAsync(member)).Error?.Code,
        ];

        Assert.All(codes, code => Assert.Equal(ErrorCodes.AccessDenied, code));
        Assert.Empty(bot.Discord.LeftGuilds);
    }

    [Fact]
    public async Task Language_and_time_zone_are_checked_and_saved()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var settings = bot.Get<GuildSettingsService>();

        Assert.Equal(ErrorCodes.InvalidLanguage, (await settings.UpdateAsync(TestBot.Admin(), "xx", "UTC")).Error!.Code);
        Assert.Equal(ErrorCodes.InvalidTimeZone, (await settings.UpdateAsync(TestBot.Admin(), "en", "Mars")).Error!.Code);
        Assert.True((await settings.UpdateAsync(TestBot.Admin(), "en", "Europe/Berlin")).Succeeded);

        var saved = await settings.GetAsync(TestBot.GuildId);
        Assert.Equal("en", saved.Language.Code);
        Assert.Equal("Europe/Berlin", TimeZones.ToIanaId(saved.TimeZone));
        Assert.Contains("Europe/Berlin", TimeZones.All);
    }

    [Fact]
    public async Task The_display_name_is_only_changed_in_Discord()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var profile = bot.Get<BotProfileService>();

        Assert.True((await profile.SetNicknameAsync(TestBot.Admin(), " Helper ")).Succeeded);
        Assert.Equal("Helper", (await profile.GetAsync(TestBot.Admin())).Value!.Nickname);
        Assert.Equal(ErrorCodes.TextTooLong,
            (await profile.SetNicknameAsync(TestBot.Admin(), new string('x', 33))).Error!.Code);

        bot.Discord.ActionResult = new Error(ErrorCodes.DiscordRejected);
        Assert.Equal(ErrorCodes.ProfileRejected, (await profile.SetNicknameAsync(TestBot.Admin(), "x")).Error!.Code);
        bot.Discord.ActionResult = Result.Success;

        Assert.True((await profile.SetNicknameAsync(TestBot.Admin(), " ")).Succeeded);
        Assert.Null(bot.Discord.Nickname);

        bot.Discord.BotPermissions = default;
        Assert.Equal(ErrorCodes.BotCannotChangeNickname,
            (await profile.SetNicknameAsync(TestBot.Admin(), "x")).Error!.Code);
    }

    [Fact]
    public async Task The_about_me_text_is_saved_if_accepted_and_restored_after_returning()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var profile = bot.Get<BotProfileService>();

        bot.Discord.ActionResult = new Error(ErrorCodes.DiscordUnavailable);
        Assert.False((await profile.SetAboutMeAsync(TestBot.Admin(), "Text")).Succeeded);
        Assert.Null((await profile.GetAsync(TestBot.Admin())).Value!.AboutMe);

        bot.Discord.ActionResult = Result.Success;
        Assert.True((await profile.SetAboutMeAsync(TestBot.Admin(), "Line 1\r\nLine 2")).Succeeded);
        Assert.Equal("Line 1\nLine 2", bot.Discord.AboutMe);
        var details = await bot.QueryAsync(context => context.AuditLog
            .Where(entry => entry.Action == "bot.about_me_changed")
            .Select(entry => entry.Details)
            .SingleAsync());
        using (var json = System.Text.Json.JsonDocument.Parse(details!))
        {
            Assert.Equal("Line 1\nLine 2", json.RootElement.GetProperty("text").GetString());
        }

        bot.Discord.AboutMe = null;
        await profile.RestoreAsync(TestBot.GuildId);
        Assert.Equal("Line 1\nLine 2", bot.Discord.AboutMe);
    }

    [Fact]
    public async Task Removing_the_bot_needs_the_right_name_and_keeps_the_data_for_30_days()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        var removal = bot.Get<GuildRemovalService>();

        Assert.Equal(ErrorCodes.GuildNameMismatch,
            (await removal.RemoveAsync(TestBot.Admin(), "guild 100", false)).Error!.Code);
        bot.Discord.ActionResult = new Error(ErrorCodes.DiscordUnavailable);
        Assert.False((await removal.RemoveAsync(TestBot.Admin(), "Guild 100", false)).Succeeded);
        Assert.Null(await bot.QueryAsync(context => context.Guilds.Select(guild => guild.LeftAt).SingleAsync()));

        bot.Discord.ActionResult = Result.Success;
        Assert.True((await removal.RemoveAsync(TestBot.Admin(), "Guild 100", false)).Succeeded);

        Assert.Contains(TestBot.GuildId, bot.Discord.LeftGuilds);
        Assert.Equal(bot.Time.Now.AddDays(30),
            await bot.QueryAsync(context => context.Guilds.Select(guild => guild.PurgeAt).SingleAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Immediate_deletion_works_no_matter_when_the_leave_event_arrives(bool eventFirst)
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        var membership = bot.Get<GuildMembershipService>();

        if (eventFirst)
        {
            await membership.HandleLeftAsync(TestBot.GuildId);
        }

        Assert.True((await bot.Get<GuildRemovalService>().RemoveAsync(TestBot.Admin(), "Guild 100", true)).Succeeded);
        await membership.HandleLeftAsync(TestBot.GuildId);

        Assert.Contains("deleted 100", bot.Lifecycle.Calls);
        Assert.Equal(0, await bot.QueryAsync(context => context.Guilds.CountAsync()));
        Assert.Equal(0, await bot.QueryAsync(context => context.AuditLog.CountAsync()));
    }

    [Fact]
    public async Task The_audit_log_can_be_filtered_and_hides_secret_channels()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.JoinAsync(101);
        var log = bot.Get<Abstractions.Auditing.IAuditLog>();
        var other = TestBot.Admin() with { UserId = 7, DisplayName = "Other" };
        for (var i = 0; i < 30; i++)
        {
            await log.RecordAsync(TestBot.Admin(), "module.enabled", new { module = AnnouncementsModule.Id });
        }

        await log.RecordAsync(other, "test.posted", new { channel = "301" });
        await log.RecordAsync(other, "test.posted", new { channel = "302" });
        await log.RecordAsync(TestBot.Admin(101), "module.enabled", new { module = AnnouncementsModule.Id });
        var reader = bot.Get<AuditLogReader>();

        var all = (await reader.GetPageAsync(TestBot.Admin(), new AuditLogFilter(), 2)).Value!;
        Assert.Equal(2, all.PageCount);
        Assert.Equal(7, all.Entries.Count);
        Assert.Equal(30, (await reader.GetPageAsync(TestBot.Admin(), new AuditLogFilter(UserId: 1), 1)).Value!.Entries.Count
            + (await reader.GetPageAsync(TestBot.Admin(), new AuditLogFilter(UserId: 1), 2)).Value!.Entries.Count);
        var choices = (await reader.GetChoicesAsync(TestBot.Admin())).Value!;
        Assert.Equal("Other", choices.Users[7]);
        Assert.Equal(2, choices.Actions.Count);

        var posted = (await reader.GetPageAsync(TestBot.Admin(), new AuditLogFilter("test.posted"), 1)).Value!.Entries;
        var formatter = bot.Get<AuditFormatter>();
        var details = posted.SelectMany(entry => formatter.Details(entry, TestBot.Admin())).ToList();
        Assert.Contains(details, detail => detail.Contains("#public-channel"));
        Assert.DoesNotContain(details, detail => detail.Contains("secret") || detail.Contains("302"));
    }
}
