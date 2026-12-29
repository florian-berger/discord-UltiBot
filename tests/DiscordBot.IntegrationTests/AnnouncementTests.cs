using System.Globalization;
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Auditing;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Host.Content;
using DiscordBot.Modules.Announcements;
using DiscordBot.Modules.Announcements.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DiscordBot.IntegrationTests;

public sealed class AnnouncementTests(PostgreSqlFixture database)
{
    private const ulong Public = 301;
    private const ulong Secret = 302;

    private static readonly AnnouncementInput _input = new(
        "Title", "Text", "https://example.com", "https://example.com/a.png", "#5865F2");

    /// <summary>Owns the server, so also sees the hidden channel.</summary>
    private static Actor Owner => TestBot.Admin() with { UserId = 2 };

    private async Task<TestBot> StartAsync()
    {
        var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        return bot;
    }

    private static async Task<T> RunAsync<T>(TestBot bot, Func<AnnouncementService, Task<T>> action)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AnnouncementService>());
    }

    private static async Task<List<Announcement>> LoadAsync(TestBot bot)
    {
        await using var context = await bot.Get<IDbContextFactory<AnnouncementsDbContext>>().CreateDbContextAsync();
        return await context.Announcements.OrderBy(announcement => announcement.Id).ToListAsync();
    }

    [Fact]
    public async Task Only_allowed_users_can_post_and_only_in_channels_open_to_them()
    {
        await using var bot = await StartAsync();
        var member = TestBot.Member(roles: TestBot.RoleId);
        async Task<string?> SendAsync(Actor actor, ulong channel) =>
            (await RunAsync(bot, service => service.SendAsync(actor, channel, _input))).Error?.Code;

        Assert.Equal(ErrorCodes.AccessDenied, await SendAsync(member, Public));
        Assert.Equal(ErrorCodes.AccessDenied,
            (await RunAsync(bot, service => service.GetHistoryAsync(member, 1))).Error!.Code);

        await bot.Get<RoleGrantService>().SetAsync(
            TestBot.Admin(), AnnouncementsModule.Id, new HashSet<ulong> { TestBot.RoleId });
        // Not even an admin with only "Manage Server" gets into a hidden channel.
        Assert.Equal(ErrorCodes.ChannelNotFound, await SendAsync(member, Secret));
        Assert.Equal(ErrorCodes.ChannelNotFound, await SendAsync(TestBot.Admin(), Secret));
        Assert.Equal(ErrorCodes.ChannelNotFound, await SendAsync(member, 999));
        Assert.Equal(ErrorCodes.ChannelNotFound, await SendAsync(member with { IsTimedOut = true }, Public));
        Assert.Empty(bot.Publisher.Sent);
        Assert.Empty(await LoadAsync(bot));

        Assert.Null(await SendAsync(member, Public));

        bot.Discord.BotPermissions = default;
        Assert.Equal(ErrorCodes.BotCannotPost, await SendAsync(member, Public));
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, false);
        Assert.Equal(ErrorCodes.ModuleDisabled, await SendAsync(member, Public));
        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task A_failed_post_leaves_no_trace_in_the_history()
    {
        await using var bot = await StartAsync();
        bot.Publisher.Error = new Error(ErrorCodes.DiscordUnavailable);

        var result = await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, _input));

        Assert.Equal(ErrorCodes.DiscordUnavailable, result.Error!.Code);
        Assert.Empty(await LoadAsync(bot));
        Assert.DoesNotContain("announcements.sent", await bot.QueryAsync(context =>
            context.AuditLog.Select(entry => entry.Action).ToListAsync()));
    }

    [Fact]
    public async Task History_and_audit_log_do_not_reveal_hidden_channels()
    {
        await using var bot = await StartAsync();
        for (var i = 1; i <= 11; i++)
        {
            bot.Time.Now += TimeSpan.FromMinutes(1);
            await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, _input with { Title = $"Public {i}" }));
        }

        await RunAsync(bot, service => service.SendAsync(Owner, Secret, _input with { Title = "Confidential" }));

        var owner = (await RunAsync(bot, service => service.GetHistoryAsync(Owner, 1))).Value!;
        Assert.Equal("Confidential", owner.Entries[0].Title);
        var first = (await RunAsync(bot, service => service.GetHistoryAsync(TestBot.Admin(), 1))).Value!;
        var second = (await RunAsync(bot, service => service.GetHistoryAsync(TestBot.Admin(), 2))).Value!;
        Assert.Equal(2, first.PageCount);
        Assert.Equal("Public 11", first.Entries[0].Title);
        Assert.Equal("https://discord.com/channels/100/301/11", first.Entries[0].Url);
        Assert.Equal("Public 1", Assert.Single(second.Entries).Title);

        var log = (await bot.Get<AuditLogReader>().GetPageAsync(
            TestBot.Admin(), new AuditLogFilter("announcements.sent"), 1)).Value!.Entries;
        var formatter = bot.Get<AuditFormatter>();
        Assert.Equal(12, log.Count);
        Assert.DoesNotContain(log.SelectMany(entry => formatter.Details(entry, TestBot.Admin())),
            detail => detail.Contains("Confidential") || detail.Contains("secret") || detail.Contains("302"));
        Assert.Contains(formatter.Details(log[0], Owner), detail => detail.Contains("Confidential"));
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        Assert.Equal("Ankündigung gesendet", formatter.Action("announcements.sent"));
    }

    [Fact]
    public async Task Old_entries_and_data_of_departed_guilds_are_deleted()
    {
        await using var bot = await StartAsync();
        await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, _input with { Title = "Old" }));
        bot.Time.Now += TimeSpan.FromDays(300);
        await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, _input with { Title = "New" }));
        bot.Time.Now += TimeSpan.FromDays(66);

        await using (var scope = bot.Services.CreateAsyncScope())
        {
            foreach (var task in scope.ServiceProvider.GetServices<ICleanupTask>())
            {
                await task.RunAsync(TestContext.Current.CancellationToken);
            }
        }

        Assert.Equal("New", Assert.Single(await LoadAsync(bot)).Title);

        Assert.True((await bot.Get<GuildRemovalService>().RemoveAsync(TestBot.Admin(), "Guild 100", true)).Succeeded);
        Assert.Empty(await LoadAsync(bot));
    }

    [Fact]
    public async Task Website_and_command_create_the_same_message()
    {
        await using var bot = await StartAsync();
        await RunAsync(bot, service => service.SendAsync(TestBot.Admin() with { AvatarUrl = SimulatedInteraction.Avatar }, Public, _input));

        var form = await Discord.UseCommandAsync(bot);
        Assert.Equal("Neue Ankündigung", form.Title);
        Assert.Equal(5, Discord.Inputs(form).Count);
        var reply = await Discord.SubmitAsync(bot, form.CustomId, _input);

        Assert.Contains("https://discord.com/channels/100/301/2", reply.Text);
        Assert.Null(reply.EditButtonId);
        Assert.Equal(2, bot.Publisher.Sent.Count);
        var (fromWebsite, fromCommand) = (bot.Publisher.Sent[0], bot.Publisher.Sent[1]);
        Assert.Equal(fromWebsite.ChannelId, fromCommand.ChannelId);
        Assert.Equal(fromWebsite.Message.Embed, fromCommand.Message.Embed);
        Assert.Equal("User", fromCommand.Message.Embed!.Author!.Value.Name);
        Assert.Equal(bot.Time.Now, fromCommand.Message.Embed.Timestamp);
        Assert.Null(fromCommand.Message.Mentions);
    }

    [Fact]
    public async Task The_form_can_be_reopened_with_the_previous_input_until_it_is_sent()
    {
        await using var bot = await StartAsync();
        var form = await Discord.UseCommandAsync(bot);

        var rejected = await Discord.SubmitAsync(bot, form.CustomId, _input with { Color = "red" });
        Assert.Contains("#5865F2", rejected.Text);
        Assert.Empty(bot.Publisher.Sent);

        // Nobody else can open it.
        Assert.Null((await Discord.ClickAsync(bot, rejected.EditButtonId!, userId: 2)).Form);

        var reopened = (await Discord.ClickAsync(bot, rejected.EditButtonId!)).Form!;
        Assert.Equal(["Title", "Text", "https://example.com", "https://example.com/a.png", "red"],
            Discord.Inputs(reopened).Select(input => input.Value));

        Assert.Null((await Discord.SubmitAsync(bot, reopened.CustomId, _input)).EditButtonId);
        Assert.Single(bot.Publisher.Sent);
        var expired = await Discord.ClickAsync(bot, rejected.EditButtonId!);
        Assert.Null(expired.Form);
        Assert.Contains("nicht mehr verfügbar", expired.Text);
    }

    [Fact]
    public async Task The_form_is_not_opened_for_a_closed_channel_and_forged_forms_are_rejected()
    {
        await using var bot = await StartAsync();

        Assert.Null(await Discord.TryUseCommandAsync(bot, Secret));
        var form = await Discord.UseCommandAsync(bot);
        await Discord.SubmitAsync(bot, form.CustomId.Replace("301", "302"), _input);

        Assert.Empty(bot.Publisher.Sent);
    }

    [Fact]
    public async Task Several_roles_can_be_notified_from_the_website_and_the_command()
    {
        await using var bot = await StartAsync();
        var input = _input with { RoleIds = [TestBot.RoleId, TestBot.OtherRoleId] };
        await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, input));

        var form = await Discord.UseCommandAsync(bot, "<@&200> <@&202>");
        // The selection also survives a correction.
        var rejected = await Discord.SubmitAsync(bot, form.CustomId, _input with { Color = "red" });
        var reopened = (await Discord.ClickAsync(bot, rejected.EditButtonId!)).Form!;
        await Discord.SubmitAsync(bot, reopened.CustomId, _input);

        Assert.Equal(2, bot.Publisher.Sent.Count);
        Assert.All(bot.Publisher.Sent, sent =>
        {
            Assert.Equal("<@&200> <@&202>", sent.Message.Text);
            Assert.Equal([200UL, 202UL], sent.Message.Mentions!.RoleIds);
        });
        var log = (await bot.Get<AuditLogReader>().GetPageAsync(
            TestBot.Admin(), new AuditLogFilter("announcements.sent"), 1)).Value!.Entries;
        Assert.Contains(bot.Get<AuditFormatter>().Details(log[0], TestBot.Admin()), detail => detail.Contains("Role, Events"));
    }

    [Fact]
    public async Task Roles_that_cannot_be_notified_are_refused_instead_of_silently_ignored()
    {
        await using var bot = await StartAsync();

        foreach (var roles in new[] { "@everyone", "<@&201>", "<@&999>", "Events" })
        {
            Assert.Null(await Discord.TryUseCommandAsync(bot, Public, roles));
        }

        var input = _input with { RoleIds = [TestBot.GuildId] };
        Assert.Equal(ErrorCodes.CannotMentionRole,
            (await RunAsync(bot, service => service.SendAsync(TestBot.Admin(), Public, input))).Error!.Code);

        // Like after a restart, which clears the memory.
        var form = await Discord.UseCommandAsync(bot, "<@&200>");
        ((MemoryCache)bot.Get<IMemoryCache>()).Clear();
        var forgotten = await Discord.SubmitAsync(bot, form.CustomId, _input);
        Assert.Contains("nicht mehr verfügbar", forgotten.Text);
        Assert.Empty(bot.Publisher.Sent);

        // The text is still there and can be sent without a notification.
        var reopened = (await Discord.ClickAsync(bot, forgotten.EditButtonId!)).Form!;
        Assert.Equal("Text", Discord.Inputs(reopened)[1].Value);
        await Discord.SubmitAsync(bot, reopened.CustomId, _input);
        Assert.Null(Assert.Single(bot.Publisher.Sent).Message.Text);
    }

    /// <summary>Lets Discord.Net handle interactions as if they came from Discord. The user is an admin.</summary>
    private static class Discord
    {
        public static async Task<Modal> UseCommandAsync(TestBot bot, string? roles = null) =>
            (await TryUseCommandAsync(bot, Public, roles))!;

        public static async Task<Modal?> TryUseCommandAsync(TestBot bot, ulong channelId, string? roles = null)
        {
            var interaction = roles is null
                ? SimulatedInteraction.Command(channelId, "announce")
                : SimulatedInteraction.Command(channelId, "announce", ("roles", roles));
            return (await SimulatedInteraction.ExecuteAsync(bot, interaction)).Form;
        }

        public static Task<SimulatedInteraction.Reply> ClickAsync(TestBot bot, string customId, ulong userId = 1) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Button(customId), userId);

        public static Task<SimulatedInteraction.Reply> SubmitAsync(TestBot bot, string customId, AnnouncementInput input) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Form(
                customId, ("title", input.Title), ("description", input.Description), ("link", input.Link),
                ("thumbnail", input.ThumbnailUrl), ("color", input.Color)));

        public static IReadOnlyList<TextInputComponent> Inputs(Modal form) =>
            [.. form.Component.Components.SelectMany(Find)];

        private static IEnumerable<TextInputComponent> Find(IMessageComponent component) => component switch
        {
            TextInputComponent input => [input],
            ActionRowComponent row => row.Components.SelectMany(Find),
            LabelComponent label => Find(label.Component),
            _ => [],
        };
    }
}
