using System.Net;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Modules;
using DiscordBot.Modules.Twitch;
using DiscordBot.Modules.Twitch.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class TwitchTests(PostgreSqlFixture database)
{
    private const ulong Public = 301;
    private const ulong Secret = 302;

    /// <summary>Owns the server, so also sees the hidden channel.</summary>
    private static Actor Owner => TestBot.Admin() with { UserId = 2 };

    private async Task<TestBot> StartAsync()
    {
        var bot = await TestBot.StartAsync(database);
        Prepare(bot);
        await bot.JoinAsync();
        await SetEnabledAsync(bot, true);
        return bot;
    }

    private static async Task<TestBot> RestartAsync(TestBot bot)
    {
        var restarted = await TestBot.StartAsync(bot.ConnectionString);
        Prepare(restarted);
        restarted.Time.Now = bot.Time.Now;
        foreach (var stream in bot.Twitch.Streams)
        {
            restarted.Twitch.Streams[stream.Key] = stream.Value;
        }

        return restarted;
    }

    private static void Prepare(TestBot bot)
    {
        bot.Discord.IsConnected = true;
        bot.Twitch.Users["anna"] = "Anna";
        bot.Twitch.Users["ben"] = "Ben";
    }

    private static Task SetEnabledAsync(TestBot bot, bool enabled, ulong guildId = TestBot.GuildId) =>
        bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(guildId), TwitchModule.Id, enabled);

    private static async Task<T> RunAsync<T>(TestBot bot, Func<TwitchService, Task<T>> action)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TwitchService>());
    }

    private static Task<Result<SubscriptionInfo>> TryAddAsync(
        TestBot bot, string name = "anna", Actor? actor = null, ulong channel = Public, string? message = null,
        params ulong[] roles) =>
        RunAsync(bot, service => service.AddAsync(actor ?? TestBot.Admin(), channel, name, roles, message));

    private static async Task<SubscriptionInfo> AddAsync(
        TestBot bot, string name = "anna", Actor? actor = null, ulong channel = Public, string? message = null,
        params ulong[] roles)
    {
        var added = await TryAddAsync(bot, name, actor, channel, message, roles);
        Assert.Null(added.Error);
        return added.Value!;
    }

    /// <summary>The stream starts now.</summary>
    private static void GoLive(TestBot bot, string stream, string login = "anna") =>
        bot.Twitch.Streams[login] = (stream, bot.Time.Now);

    private static void GoOffline(TestBot bot, string login = "anna") => bot.Twitch.Streams.TryRemove(login, out _);

    private static async Task PollAsync(TestBot bot, double afterMinutes = 1)
    {
        bot.Time.Now += TimeSpan.FromMinutes(afterMinutes);
        await using var scope = bot.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TwitchPoller>().RunAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<T> QueryAsync<T>(TestBot bot, Func<TwitchDbContext, Task<T>> query)
    {
        await using var context = await bot.Get<IDbContextFactory<TwitchDbContext>>().CreateDbContextAsync();
        return await query(context);
    }

    private static async Task<SubscriptionInfo> LoadAsync(TestBot bot) =>
        Assert.Single((await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value!);

    [Fact]
    public async Task A_stream_is_posted_exactly_once()
    {
        await using var bot = await StartAsync();
        bot.Twitch.Title = "Playing *chess*";
        await AddAsync(bot);
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        GoLive(bot, "1");
        var start = bot.Time.Now;
        await PollAsync(bot);
        await PollAsync(bot);
        await PollAsync(bot, 120);

        var (guildId, channelId, message) = Assert.Single(bot.Publisher.Sent);
        Assert.Equal((TestBot.GuildId, Public), (guildId, channelId));
        // In the language of the server.
        Assert.Equal("Anna ist jetzt live auf Twitch!", message.Text);
        Assert.Null(message.Mentions);
        var embed = message.Embed!;
        Assert.Equal((@"Playing \*chess\*", "https://www.twitch.tv/anna"), (embed.Title, embed.Url));
        Assert.Equal("Anna", embed.Author!.Value.Name);
        var timestamp = start.AddMinutes(1).ToUnixTimeSeconds();
        Assert.Equal($"https://example.com/anna.png?_ts={timestamp}", embed.Author.Value.IconUrl);
        Assert.Equal($"https://example.com/preview-1280x720.jpg?_ts={timestamp}", embed.Image!.Value.Url);
        Assert.Equal(["Chess", $"<t:{start.ToUnixTimeSeconds()}:R>"], embed.Fields.Select(field => field.Value));
        var button = Assert.IsType<ButtonComponent>(
            Assert.Single(Assert.IsType<ActionRowComponent>(Assert.Single(message.Components!.Components)).Components));
        Assert.Equal(("Ansehen", "https://www.twitch.tv/anna"), (button.Label, button.Url));

        GoOffline(bot);
        await PollAsync(bot);
        Assert.False((await LoadAsync(bot)).IsLive);
        await PollAsync(bot, 30);
        GoLive(bot, "2");
        await PollAsync(bot);
        Assert.True((await LoadAsync(bot)).IsLive);
        Assert.Equal(2, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task A_short_interruption_causes_no_second_notification()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        GoLive(bot, "1");
        await PollAsync(bot);
        GoOffline(bot);
        await PollAsync(bot);
        await PollAsync(bot, 7);
        GoLive(bot, "2");
        await PollAsync(bot);
        Assert.Single(bot.Publisher.Sent);

        // The same stream disappears for a while.
        GoOffline(bot);
        await PollAsync(bot, 30);
        bot.Twitch.Streams["anna"] = ("2", bot.Time.Now.AddMinutes(-31));
        await PollAsync(bot);
        Assert.Single(bot.Publisher.Sent);

        GoOffline(bot);
        await PollAsync(bot, 11);
        GoLive(bot, "3");
        await PollAsync(bot);
        Assert.Equal(2, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task A_running_stream_is_not_posted_when_adding_and_the_reply_says_so()
    {
        await using var bot = await StartAsync();
        GoLive(bot, "1");
        bot.Time.Now += TimeSpan.FromMinutes(2);

        Assert.True((await AddAsync(bot)).IsLive);
        await PollAsync(bot);
        // Also not after an interruption.
        GoLive(bot, "2");
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        GoOffline(bot);
        await PollAsync(bot, 20);
        GoLive(bot, "3");
        await PollAsync(bot);
        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task A_stream_that_twitch_reports_late_is_posted()
    {
        await using var bot = await StartAsync();
        var start = bot.Time.Now;
        bot.Time.Now += TimeSpan.FromMinutes(1);
        Assert.False((await AddAsync(bot)).IsLive);

        bot.Twitch.Streams["anna"] = ("1", start);
        await PollAsync(bot);

        Assert.Single(bot.Publisher.Sent);
    }

    [Theory]
    [InlineData(58, 1)]
    [InlineData(62, 0)]
    public async Task After_a_restart_only_recent_streams_are_posted(int minutes, int expected)
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        await PollAsync(bot);
        GoLive(bot, "1");

        await using var restarted = await RestartAsync(bot);
        await PollAsync(restarted, minutes);
        await PollAsync(restarted);

        Assert.Equal(expected, restarted.Publisher.Sent.Count);
    }

    [Fact]
    public async Task A_restart_does_not_repeat_notifications()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        GoLive(bot, "1");
        await PollAsync(bot);

        await using var restarted = await RestartAsync(bot);
        await PollAsync(restarted);

        Assert.Empty(restarted.Publisher.Sent);
    }

    [Fact]
    public async Task Problems_of_twitch_never_count_as_offline()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        GoLive(bot, "1");
        await PollAsync(bot);

        bot.Twitch.Status = HttpStatusCode.ServiceUnavailable;
        await PollAsync(bot);
        Assert.True(await IsLiveAsync());
        Assert.Equal(TwitchErrors.Unreachable, bot.Get<TwitchStatus>().LastError?.Code);
        bot.Twitch.Status = HttpStatusCode.OK;
        foreach (var answer in new[] { "", "{}", "<html>", """{"data":null}""" })
        {
            bot.Twitch.BrokenAnswer = answer;
            await PollAsync(bot);
            Assert.True(await IsLiveAsync(), answer);
            Assert.Equal(TwitchErrors.Unreachable, bot.Get<TwitchStatus>().LastError?.Code);
        }

        bot.Twitch.BrokenAnswer = null;
        await PollAsync(bot);
        Assert.Null(bot.Get<TwitchStatus>().LastError);
        Assert.Single(bot.Publisher.Sent);

        Task<bool> IsLiveAsync() => QueryAsync(bot, context => context.Streamers.Select(streamer => streamer.IsLive).SingleAsync());
    }

    [Fact]
    public async Task Tokens_are_reused_and_renewed_when_twitch_rejects_them_or_they_expire()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        await PollAsync(bot);
        Assert.Equal(1, bot.Twitch.TokenRequests);

        bot.Twitch.ValidToken = "other";
        GoLive(bot, "1");
        await PollAsync(bot);
        Assert.Equal(2, bot.Twitch.TokenRequests);
        Assert.Single(bot.Publisher.Sent);

        await PollAsync(bot, TimeSpan.FromDays(58).TotalMinutes);
        Assert.Equal(3, bot.Twitch.TokenRequests);

        bot.Twitch.ValidToken = "other";
        bot.Twitch.TokenStatus = HttpStatusCode.Forbidden;
        Assert.Equal(TwitchErrors.InvalidCredentials, (await TryAddAsync(bot, "ben")).Error?.Code);
        await PollAsync(bot);
        Assert.Equal(TwitchErrors.InvalidCredentials, bot.Get<TwitchStatus>().LastError?.Code);
    }

    [Fact]
    public async Task Several_roles_are_notified_with_an_own_text()
    {
        await using var bot = await StartAsync();
        var id = (await AddAsync(
            bot, message: " Come @everyone\r\n<@&201> ", roles: [TestBot.RoleId, TestBot.OtherRoleId])).Id;
        GoLive(bot, "1");
        await PollAsync(bot);

        var message = Assert.Single(bot.Publisher.Sent).Message;
        Assert.Equal($"<@&{TestBot.RoleId}> <@&{TestBot.OtherRoleId}>\nCome @everyone\n<@&201>", message.Text);
        // The own text cannot notify anyone.
        Assert.Equal([TestBot.RoleId, TestBot.OtherRoleId], message.Mentions!.RoleIds);
        Assert.Equal(AllowedMentionTypes.None, message.Mentions.AllowedTypes);

        // Tests show the same, but notify nobody. Also while the streamer is offline.
        Assert.Null((await RunAsync(bot, service => service.SendTestAsync(TestBot.Admin(), id))).Error);
        Assert.Equal((message.Text, null), (bot.Publisher.Sent[1].Message.Text, bot.Publisher.Sent[1].Message.Mentions));
        GoOffline(bot);
        Assert.Null((await RunAsync(bot, service => service.SendTestAsync(TestBot.Admin(), id))).Error);
        Assert.StartsWith("Test:", bot.Publisher.Sent[2].Message.Embed!.Title);

        // Deleted roles are left out.
        bot.Discord.DeletedRoles.Add(TestBot.OtherRoleId);
        await PollAsync(bot, 30);
        GoLive(bot, "2");
        await PollAsync(bot);
        Assert.Equal([TestBot.RoleId], bot.Publisher.Sent[3].Message.Mentions!.RoleIds);
    }

    [Fact]
    public async Task Each_server_is_retried_separately()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        GoLive(bot, "1");
        bot.Publisher.Error = new Error(ErrorCodes.DiscordMissingAccess);
        await PollAsync(bot);
        Assert.Equal(ErrorCodes.DiscordMissingAccess, (await LoadAsync(bot)).Error?.Code);

        bot.Publisher.Error = null;
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);
        // Another server is not affected. The stream is interrupted in the meantime.
        await bot.JoinAsync(101);
        await SetEnabledAsync(bot, true, 101);
        GoLive(bot, "2");
        await PollAsync(bot, 10);
        Assert.Single(bot.Publisher.Sent);
        Assert.Null((await LoadAsync(bot)).Error);

        await PollAsync(bot, 10);
        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task Without_a_connection_to_discord_the_notification_waits()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        GoLive(bot, "1");
        bot.Discord.IsConnected = false;
        await PollAsync(bot);
        bot.Discord.IsConnected = true;
        bot.Publisher.Error = new Error(ErrorCodes.DiscordUnavailable);
        await PollAsync(bot);
        Assert.Null((await LoadAsync(bot)).Error);

        bot.Publisher.Error = null;
        await PollAsync(bot);
        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task Streams_during_a_pause_or_while_the_module_is_off_are_skipped()
    {
        await using var bot = await StartAsync();
        var id = (await AddAsync(bot)).Id;
        await RunAsync(bot, service => service.PauseAsync(TestBot.Admin(), id));
        GoLive(bot, "1");
        await PollAsync(bot);
        Assert.Empty(bot.Twitch.StreamRequests.Skip(1));
        Assert.Null((await RunAsync(bot, service => service.ResumeAsync(TestBot.Admin(), id))).Error);
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        await SetEnabledAsync(bot, false);
        GoOffline(bot);
        bot.Time.Now += TimeSpan.FromMinutes(30);
        GoLive(bot, "2");
        await PollAsync(bot);
        await SetEnabledAsync(bot, true);
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        GoOffline(bot);
        await PollAsync(bot, 30);
        GoLive(bot, "3");
        await PollAsync(bot);
        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task Renamed_streamers_are_still_recognized()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        await QueryAsync(bot, context => context.Streamers.ExecuteUpdateAsync(update => update
            .SetProperty(streamer => streamer.Login, "old").SetProperty(streamer => streamer.DisplayName, "Old")));

        GoLive(bot, "1");
        await PollAsync(bot);

        Assert.Equal("https://www.twitch.tv/anna", Assert.Single(bot.Publisher.Sent).Message.Embed!.Url);
        Assert.Equal("Anna", (await LoadAsync(bot)).Name);
    }

    [Fact]
    public async Task More_than_a_hundred_streamers_are_checked_in_several_requests()
    {
        await using var bot = await StartAsync();
        await QueryAsync(bot, async context =>
        {
            var streamers = Enumerable.Range(0, 230).Select(number => new Streamer
            {
                TwitchUserId = FakeTwitch.GetId($"s{number}"),
                Login = $"s{number}",
                DisplayName = $"S{number}",
            }).ToList();
            context.AddRange(streamers);
            await context.SaveChangesAsync();
            context.AddRange(streamers.Select(streamer => new Subscription
            {
                StreamerId = streamer.Id,
                GuildId = TestBot.GuildId,
                ChannelId = Public,
                ActiveSince = bot.Time.Now.AddDays(-1),
            }));
            return await context.SaveChangesAsync();
        });
        foreach (var login in new[] { "s0", "s229" })
        {
            bot.Twitch.Users[login] = login;
            GoLive(bot, login, login);
        }

        await PollAsync(bot);

        Assert.Equal([100, 100, 30], bot.Twitch.StreamRequests);
        Assert.Equal(["s0", "s229"], bot.Publisher.Sent.Select(sent => sent.Message.Embed!.Author!.Value.Name));
    }

    [Fact]
    public async Task Input_and_access_are_checked()
    {
        await using var bot = await StartAsync();
        async Task FailsAsync(string code, Task<Result<SubscriptionInfo>> added) =>
            Assert.Equal(code, (await added).Error?.Code);

        await FailsAsync(ErrorCodes.AccessDenied, TryAddAsync(bot, actor: TestBot.Member()));
        await FailsAsync(ErrorCodes.ChannelNotFound, TryAddAsync(bot, channel: Secret));
        await FailsAsync(TwitchErrors.InvalidName, TryAddAsync(bot, "https://example.com/anna"));
        await FailsAsync(TwitchErrors.StreamerNotFound, TryAddAsync(bot, "unknown"));
        await FailsAsync(TwitchErrors.MessageTooLong, TryAddAsync(bot, message: new string('a', 1001)));
        await AddAsync(bot);
        await FailsAsync(TwitchErrors.AlreadyAdded, TryAddAsync(bot, "https://www.twitch.tv/Anna"));

        // The same streamer in another channel, which this admin cannot see.
        var hidden = (await AddAsync(bot, actor: Owner, channel: Secret)).Id;
        var listed = (await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value!;
        Assert.Equal([null, "public-channel"], listed.Select(info => info.ChannelName).Order());
        Assert.Equal(1, await QueryAsync(bot, context => context.Streamers.CountAsync()));
        Assert.Equal(ErrorCodes.ChannelNotFound, (await RunAsync(
            bot, service => service.SendTestAsync(TestBot.Admin(), hidden))).Error?.Code);
        Assert.Equal(TwitchErrors.AlreadyAdded, (await RunAsync(
            bot, service => service.EditAsync(TestBot.Admin(), hidden, Public, [], null))).Error?.Code);
        Assert.False((await RunAsync(bot, service => service.RemoveAsync(TestBot.Admin(101), hidden))).Succeeded);
    }

    [Fact]
    public async Task The_limit_also_holds_for_simultaneous_requests()
    {
        await using var bot = await StartAsync();
        for (var number = 0; number < 60; number++)
        {
            bot.Twitch.Users[$"s{number}"] = $"S{number}";
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 60).Select(number =>
            Task.Run(() => TryAddAsync(bot, $"s{number}"))));

        Assert.Equal(50, results.Count(result => result.Succeeded));
        Assert.All(
            results.Where(result => !result.Succeeded),
            result => Assert.Equal(TwitchErrors.TooManyStreamers, result.Error!.Code));
    }

    [Fact]
    public async Task Unused_streamers_and_the_data_of_a_server_are_deleted()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        var ben = (await AddAsync(bot, "ben")).Id;
        Assert.Equal("2 ", (await bot.Get<ModuleActivityService>().GetAsync(TestBot.Admin()))[TwitchModule.Id][..2]);
        await RunAsync(bot, service => service.RemoveAsync(TestBot.Admin(), ben));

        await using var scope = bot.Services.CreateAsyncScope();
        await CleanUpAsync();
        Assert.Equal("anna", await QueryAsync(bot, context => context.Streamers.Select(streamer => streamer.Login).SingleAsync()));

        foreach (var hook in scope.ServiceProvider.GetServices<IModuleLifecycle>())
        {
            await hook.DeleteGuildDataAsync(TestBot.GuildId, TestContext.Current.CancellationToken);
        }

        await CleanUpAsync();
        Assert.Equal(0, await QueryAsync(bot, context => context.Streamers.CountAsync()));

        async Task CleanUpAsync()
        {
            foreach (var task in scope.ServiceProvider.GetServices<ICleanupTask>())
            {
                await task.RunAsync(TestContext.Current.CancellationToken);
            }
        }
    }

    [Fact]
    public async Task Everything_works_with_commands()
    {
        await using var bot = await StartAsync();
        Assert.Contains("noch keine Streamer", (await CommandAsync("list")).Text);
        GoLive(bot, "1", "ben");
        var added = await CommandAsync(
            "add", ("streamer", "twitch.tv/ben"), ("roles", $"<@&{TestBot.RoleId}> <@&{TestBot.OtherRoleId}>"),
            ("message", "Hallo"));
        Assert.Contains("**Ben** wurde hinzugefügt", added.Text);
        Assert.Contains($"<@&{TestBot.RoleId}>, <@&{TestBot.OtherRoleId}>", added.Text);
        Assert.Contains("gerade live", added.Text);
        Assert.DoesNotContain("gerade live", (await CommandAsync("add", ("streamer", "anna"))).Text);
        Assert.Contains("Rollen", (await CommandAsync("add", ("streamer", "anna"), ("roles", "everyone"))).Text);
        Assert.Equal("Hallo", (await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value![1].Message);

        var list = (await CommandAsync("list")).Text;
        Assert.Contains("**Ben** → <#301> (Live)", list);
        var suggestion = Assert.Single(await SimulatedInteraction.SuggestAsync(bot, "twitch", "remove", "streamer", "BE"));
        Assert.Equal("Ben (#public-channel)", suggestion.Name);
        // A typed name that happens to be a number must not remove another streamer.
        Assert.Contains("nicht hinzugefügt", (await CommandAsync("remove", ("streamer", "1"))).Text);
        Assert.Contains("wurde entfernt", (await CommandAsync("remove", ("streamer", suggestion.Value))).Text);
        Assert.Equal("Anna", (await LoadAsync(bot)).Name);

        Task<SimulatedInteraction.Reply> CommandAsync(string name, params (string, object)[] options) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Command(Public, $"twitch {name}", options));
    }

    [Fact]
    public async Task Without_credentials_the_bot_works_and_explains_why_the_module_is_missing()
    {
        await using var bot = new TestBot(await database.CreateDatabaseAsync(), true, 0) { HasTwitch = false };
        await bot.Get<Gateway.Commands.CommandCatalog>().LoadAsync();
        await bot.JoinAsync();
        bot.Discord.MemberRoles = [TestBot.AdminRoleId];

        Assert.Equal(
            ErrorCodes.ModuleUnavailable,
            (await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), TwitchModule.Id, true)).Error?.Code);
        await PollAsync(bot);
        Assert.Equal(0, bot.Twitch.TokenRequests);
        using var browser = await bot.LogInAsync();
        Assert.Contains("keinen Zugang zu Twitch", await browser.GetStringAsync($"/dashboard/{TestBot.GuildId}"));
    }

    [Fact]
    public async Task The_page_can_be_opened()
    {
        await using var bot = await StartAsync();
        await AddAsync(bot);
        bot.Discord.MemberRoles = [TestBot.AdminRoleId];
        using var browser = await bot.LogInAsync();

        Assert.Contains("https://www.twitch.tv/anna", await browser.GetStringAsync($"/dashboard/{TestBot.GuildId}/twitch"));
    }
}
