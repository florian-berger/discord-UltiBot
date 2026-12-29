using System.Net;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Auditing;
using DiscordBot.Core.Data;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Host.Content;
using DiscordBot.Modules.Rss;
using DiscordBot.Modules.Rss.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class RssTests(PostgreSqlFixture database)
{
    private const ulong Public = 301;
    private const ulong Secret = 302;
    private const string Url = "https://example.com/feed";

    /// <summary>Owns the server, so also sees the hidden channel.</summary>
    private static Actor Owner => TestBot.Admin() with { UserId = 2 };

    private async Task<TestBot> StartAsync()
    {
        var bot = await TestBot.StartAsync(database);
        bot.Discord.IsConnected = true;
        await bot.JoinAsync();
        await SetEnabledAsync(bot, true);
        return bot;
    }

    private static Task SetEnabledAsync(TestBot bot, bool enabled, ulong guildId = TestBot.GuildId) =>
        bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(guildId), RssModule.Id, enabled);

    private static async Task<T> RunAsync<T>(TestBot bot, Func<FeedService, Task<T>> action)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<FeedService>());
    }

    private static async Task<SubscriptionInfo> AddAsync(
        TestBot bot, string url = Url, Actor? actor = null, ulong channel = Public, params ulong[] roles)
    {
        var added = await RunAsync(bot, service => service.AddAsync(actor ?? TestBot.Admin(), channel, url, roles));
        Assert.Null(added.Error);
        return added.Value!;
    }

    private static async Task PollAsync(TestBot bot, TimeSpan? after = null)
    {
        bot.Time.Now += after ?? TimeSpan.FromMinutes(10);
        await using var scope = bot.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FeedPoller>().RunAsync(TestContext.Current.CancellationToken);
    }

    private static async Task CleanUpAsync(TestBot bot)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        foreach (var task in scope.ServiceProvider.GetServices<ICleanupTask>())
        {
            await task.RunAsync(TestContext.Current.CancellationToken);
        }
    }

    private static async Task<T> QueryAsync<T>(TestBot bot, Func<RssDbContext, Task<T>> query)
    {
        await using var context = await bot.Get<IDbContextFactory<RssDbContext>>().CreateDbContextAsync();
        return await query(context);
    }

    private static Task<Subscription> LoadAsync(TestBot bot) => QueryAsync(bot, context => context.Subscriptions.SingleAsync());

    private static IEnumerable<string> Titles(TestBot bot) => bot.Publisher.Sent.Select(sent => sent.Message.Embed!.Title);

    [Fact]
    public async Task New_entries_are_posted_exactly_once_and_existing_ones_never()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "b", "a");
        await AddAsync(bot);
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        bot.Feeds.Publish(Url, "d", "c", "b", "a");
        await PollAsync(bot);
        await PollAsync(bot);
        // An entry that disappears for a while is still known.
        bot.Feeds.Publish(Url, "d");
        await PollAsync(bot);
        bot.Feeds.Publish(Url, "e", "d", "c", "b", "a");
        await PollAsync(bot);

        Assert.Equal(["c", "d", "e"], Titles(bot));
        Assert.All(bot.Publisher.Sent, sent =>
        {
            Assert.Equal((TestBot.GuildId, Public), (sent.GuildId, sent.ChannelId));
            Assert.Null(sent.Message.Mentions);
        });
    }

    [Fact]
    public async Task A_restart_neither_loses_nor_repeats_entries()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        await AddAsync(bot);
        bot.Feeds.Publish(Url, "g", "f", "e", "d", "c", "b", "a");
        await PollAsync(bot);
        Assert.Equal(["b", "c", "d", "e", "f"], Titles(bot));

        await using var restarted = await TestBot.StartAsync(bot.ConnectionString);
        restarted.Discord.IsConnected = true;
        restarted.Time.Now = bot.Time.Now;
        restarted.Feeds.Publish(Url, "h", "g", "f", "e", "d", "c", "b", "a");
        await PollAsync(restarted);
        await PollAsync(restarted);

        Assert.Equal(["g", "h"], Titles(restarted));
    }

    [Fact]
    public async Task Many_new_entries_keep_their_order_and_arrive_in_groups()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url);
        await AddAsync(bot);
        var entries = Enumerable.Range(1, 60).Select(number => $"{number}").ToArray();
        bot.Feeds.Publish(Url, [.. entries.Reverse()]);

        await PollAsync(bot);
        Assert.Equal(FeedPoller.MaxPostsPerRun, bot.Publisher.Sent.Count);
        for (var run = 0; run < 12; run++)
        {
            await PollAsync(bot, TimeSpan.FromSeconds(30));
        }

        Assert.Equal(entries, Titles(bot));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("module")]
    [InlineData("leave")]
    public async Task Nothing_is_caught_up_after_an_interruption(string kind)
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot)).Id;

        await SetActiveAsync(false);
        await PollAsync(bot);
        bot.Feeds.Publish(Url, "b", "a");
        await PollAsync(bot);
        await SetActiveAsync(true);
        // Even right after the interruption, before the next regular check is due.
        await PollAsync(bot, TimeSpan.FromSeconds(30));
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        bot.Feeds.Publish(Url, "c", "b", "a");
        await PollAsync(bot);
        Assert.Equal(["c"], Titles(bot));

        async Task SetActiveAsync(bool active)
        {
            switch (kind)
            {
                case "pause":
                    Assert.Null((await RunAsync(bot, service => active
                        ? service.ResumeAsync(TestBot.Admin(), id)
                        : service.PauseAsync(TestBot.Admin(), id))).Error);
                    break;
                case "module":
                    await SetEnabledAsync(bot, active);
                    break;
                case "leave" when active:
                    await bot.JoinAsync();
                    break;
                default:
                    await bot.Get<GuildMembershipService>().MarkAsRemovedAsync(
                        TestBot.GuildId, false, TestContext.Current.CancellationToken);
                    break;
            }
        }
    }

    [Fact]
    public async Task A_shared_feed_is_fetched_once_and_every_subscription_has_its_own_position()
    {
        await using var bot = await StartAsync();
        await bot.JoinAsync(101);
        await SetEnabledAsync(bot, true, 101);
        bot.Feeds.Publish(Url, "a");
        await AddAsync(bot);
        // The other server adds the feed when there is an entry that the first one has not received yet.
        bot.Feeds.Publish(Url, "b", "a");
        // In another channel, because the simulated servers have the same channel IDs.
        await AddAsync(bot, actor: TestBot.Admin(101) with { UserId = 2 }, channel: Secret);

        bot.Feeds.Requests.Clear();
        await PollAsync(bot);
        Assert.Single(bot.Feeds.Requests);
        bot.Feeds.Publish(Url, "c", "b", "a");
        await PollAsync(bot);

        Assert.Equal(
            [(100UL, "b"), (100UL, "c"), (101UL, "c")],
            bot.Publisher.Sent.Select(sent => (sent.GuildId, sent.Message.Embed!.Title)).Order());
    }

    [Fact]
    public async Task Unchanged_feeds_are_recognized_and_their_entries_survive_the_cleanup()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Servers[Url] = request =>
        {
            if (request.Headers.NonValidated.Contains("If-None-Match"))
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            var response = new HttpResponseMessage
            {
                Content = new StringContent("<rss><channel><item><guid>a</guid><title>a</title></item></channel></rss>"),
            };
            response.Headers.TryAddWithoutValidation("ETag", "\"1\"");
            return response;
        };
        await AddAsync(bot);
        await PollAsync(bot, TimeSpan.FromDays(200));
        await CleanUpAsync(bot);
        Assert.Equal(1, await QueryAsync(bot, context => context.FeedItems.CountAsync()));

        // Entries that are no longer in the feed are deleted after 90 days.
        bot.Feeds.Publish(Url, "b", "a");
        await PollAsync(bot);
        bot.Feeds.Publish(Url, "b");
        await PollAsync(bot, TimeSpan.FromDays(89));
        await CleanUpAsync(bot);
        Assert.Equal(2, await QueryAsync(bot, context => context.FeedItems.CountAsync()));
        await PollAsync(bot, TimeSpan.FromDays(2));
        await CleanUpAsync(bot);
        Assert.Equal("b", await QueryAsync(bot, context => context.FeedItems.Select(item => item.ItemKey).SingleAsync()));
        Assert.Equal(["b"], Titles(bot));
    }

    [Fact]
    public async Task Broken_feeds_are_checked_less_and_less_often()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        await AddAsync(bot);
        bot.Feeds.Servers[Url] = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        bot.Feeds.Requests.Clear();

        await PollAsync(bot);
        await PollAsync(bot);
        Assert.Equal(2, bot.Feeds.Requests.Count);
        await PollAsync(bot);
        Assert.Equal(2, bot.Feeds.Requests.Count);
        var error = (await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value![0].Error!;
        Assert.Equal((RssErrors.HttpStatus, 500), (error.Code, error.Args[0]));

        for (var run = 0; run < 12; run++)
        {
            await PollAsync(bot, TimeSpan.FromDays(1));
        }

        Assert.Equal(14, bot.Feeds.Requests.Count);
        bot.Feeds.Publish(Url, "b", "a");
        await PollAsync(bot, TimeSpan.FromDays(1));
        Assert.Equal(["b"], Titles(bot));
        Assert.Null((await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value![0].Error);

        bot.Feeds.Servers[Url] = _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromHours(3));
            return response;
        };
        await PollAsync(bot);
        Assert.Equal(
            bot.Time.Now + TimeSpan.FromHours(3),
            await QueryAsync(bot, context => context.Feeds.Select(feed => feed.NextPollAt).SingleAsync()));
    }

    [Fact]
    public async Task Without_a_connection_entries_wait_and_nothing_counts_as_a_failure()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        await AddAsync(bot);
        bot.Feeds.Publish(Url, "b", "a");
        bot.Discord.IsConnected = false;
        await PollAsync(bot);
        bot.Discord.IsConnected = true;
        bot.Publisher.Error = new Error(ErrorCodes.DiscordUnavailable);
        await PollAsync(bot);
        Assert.Equal(0, (await LoadAsync(bot)).FailureCount);

        bot.Publisher.Error = null;
        await PollAsync(bot, TimeSpan.FromSeconds(30));
        Assert.Equal(["b"], Titles(bot));
    }

    [Fact]
    public async Task Subscriptions_are_paused_after_five_failures_and_continue_in_another_channel()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot, actor: Owner, channel: Secret)).Id;
        bot.Feeds.Publish(Url, "b", "a");
        bot.Publisher.Error = new Error(ErrorCodes.DiscordTargetGone);

        await PollAsync(bot);
        await PollAsync(bot, TimeSpan.FromMinutes(1));
        Assert.Equal(1, (await LoadAsync(bot)).FailureCount);
        for (var run = 0; run < 4; run++)
        {
            Assert.False((await LoadAsync(bot)).Paused);
            await PollAsync(bot, TimeSpan.FromHours(3));
        }

        Assert.True((await LoadAsync(bot)).Paused);
        bot.Publisher.Error = null;
        Assert.Null((await RunAsync(bot, service => service.EditAsync(TestBot.Admin(), id, Public, []))).Error);
        await PollAsync(bot);
        bot.Feeds.Publish(Url, "c", "b", "a");
        await PollAsync(bot);

        Assert.Equal(["c"], Titles(bot));
        var subscription = await LoadAsync(bot);
        Assert.Equal((false, 0, null), (subscription.Paused, subscription.FailureCount, subscription.LastError));
    }

    [Fact]
    public async Task An_entry_that_discord_rejects_does_not_hold_back_the_others()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        await AddAsync(bot);
        bot.Publisher.Error = new Error(ErrorCodes.DiscordRejected);
        bot.Feeds.Publish(Url, "b", "a");
        await PollAsync(bot);
        bot.Publisher.Error = null;
        bot.Feeds.Publish(Url, "c", "b", "a");
        await PollAsync(bot);

        Assert.Equal(["c"], Titles(bot));
    }

    [Fact]
    public async Task Adding_checks_everything_and_saves_nothing_after_an_error()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Servers["https://example.com/page"] = _ => new HttpResponseMessage { Content = new StringContent("<html/>") };
        bot.Feeds.Publish(Url, "a");
        async Task<string?> TryAsync(Actor actor, ulong channel, string url) =>
            (await RunAsync(bot, service => service.AddAsync(actor, channel, url, []))).Error?.Code;

        Assert.Equal(ErrorCodes.AccessDenied, await TryAsync(TestBot.Member(), Public, Url));
        Assert.Equal(ErrorCodes.ChannelNotFound, await TryAsync(TestBot.Admin(), Secret, Url));
        Assert.Equal(RssErrors.InvalidUrl, await TryAsync(TestBot.Admin(), Public, "ftp://example.com"));
        Assert.Empty(bot.Feeds.Requests);
        Assert.Equal(RssErrors.NotAFeed, await TryAsync(TestBot.Admin(), Public, "https://example.com/page"));
        Assert.Equal(RssErrors.Unreachable, await TryAsync(TestBot.Admin(), Public, "https://missing.example.com"));
        Assert.Equal(0, await QueryAsync(bot, context => context.Feeds.CountAsync()));

        await AddAsync(bot);
        Assert.Equal(RssErrors.AlreadyAdded, await TryAsync(TestBot.Admin(), Public, "example.com/feed#top"));
        await AddAsync(bot, actor: Owner, channel: Secret);
    }

    [Fact]
    public async Task The_limit_also_holds_for_simultaneous_requests()
    {
        await using var bot = await StartAsync();
        var urls = Enumerable.Range(1, 55).Select(number => $"https://example.com/{number}").ToList();
        urls.ForEach(url => bot.Feeds.Publish(url, "a"));

        await Parallel.ForEachAsync(
            urls,
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = TestContext.Current.CancellationToken },
            async (url, _) => await RunAsync(bot, service => service.AddAsync(TestBot.Admin(), Public, url, [])));

        Assert.Equal(50, await QueryAsync(bot, context => context.Subscriptions.CountAsync()));
        Assert.Equal(
            RssErrors.TooManyFeeds,
            (await RunAsync(bot, service => service.AddAsync(TestBot.Admin(), Public, "https://example.com/56", []))).Error?.Code);
    }

    [Fact]
    public async Task Feeds_in_hidden_channels_are_listed_without_the_channel_and_cannot_post_for_others()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot, actor: Owner, channel: Secret)).Id;

        var seen = Assert.Single((await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value!);
        Assert.Null(seen.ChannelId);
        Assert.Null(seen.ChannelName);
        Assert.Equal("secret-channel", (await RunAsync(bot, service => service.GetAllAsync(Owner))).Value![0].ChannelName);

        Assert.Equal(ErrorCodes.ChannelNotFound, (await RunAsync(bot, service => service.SendTestAsync(TestBot.Admin(), id))).Error?.Code);
        Assert.Null((await RunAsync(bot, service => service.PauseAsync(TestBot.Admin(), id))).Error);
        Assert.Equal(ErrorCodes.ChannelNotFound, (await RunAsync(bot, service => service.ResumeAsync(TestBot.Admin(), id))).Error?.Code);
        Assert.Null((await RunAsync(bot, service => service.RemoveAsync(TestBot.Admin(), id))).Error);
        Assert.Empty(bot.Publisher.Sent);

        var log = (await bot.Get<AuditLogReader>().GetPageAsync(
            TestBot.Admin(), new AuditLogFilter("rss.feed.removed"), 1)).Value!.Entries;
        Assert.Single(log);
    }

    [Fact]
    public async Task Feeds_of_other_servers_cannot_be_changed()
    {
        await using var bot = await StartAsync();
        await bot.JoinAsync(101);
        await SetEnabledAsync(bot, true, 101);
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot)).Id;
        var other = TestBot.Admin(101);

        Assert.Equal(RssErrors.FeedNotFound, (await RunAsync(bot, service => service.PauseAsync(other, id))).Error?.Code);
        Assert.Equal(RssErrors.FeedNotFound, (await RunAsync(bot, service => service.RemoveAsync(other, id))).Error?.Code);
        Assert.Equal(RssErrors.FeedNotFound, (await RunAsync(bot, service => service.SendTestAsync(other, id))).Error?.Code);
        Assert.Empty((await RunAsync(bot, service => service.GetAllAsync(other))).Value!);
    }

    [Fact]
    public async Task A_test_posts_the_newest_entry_and_does_not_change_the_position()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "b", "a");
        var id = (await AddAsync(bot)).Id;

        Assert.Null((await RunAsync(bot, service => service.SendTestAsync(TestBot.Admin(), id))).Error);
        await PollAsync(bot);

        Assert.Equal(["b"], Titles(bot));
    }

    [Fact]
    public async Task Roles_are_notified_about_new_entries_but_not_by_tests()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot, roles: [TestBot.RoleId, TestBot.OtherRoleId])).Id;
        bot.Feeds.Publish(Url, "b", "a");
        await PollAsync(bot);
        var post = Assert.Single(bot.Publisher.Sent).Message;
        Assert.Equal("<@&200> <@&202>", post.Text);
        Assert.Equal([200UL, 202UL], post.Mentions!.RoleIds);

        // The mentions are visible, but nobody is notified.
        Assert.Null((await RunAsync(bot, service => service.SendTestAsync(TestBot.Admin(), id))).Error);
        Assert.Equal("<@&200> <@&202>", bot.Publisher.Sent.Last().Message.Text);
        Assert.Null(bot.Publisher.Sent.Last().Message.Mentions);

        // Deleted roles are left out.
        bot.Discord.DeletedRoles.Add(TestBot.RoleId);
        bot.Feeds.Publish(Url, "c", "b", "a");
        await PollAsync(bot);
        Assert.Equal("<@&202>", bot.Publisher.Sent.Last().Message.Text);
        Assert.Equal(
            [TestBot.OtherRoleId],
            (await RunAsync(bot, service => service.GetAllAsync(TestBot.Admin()))).Value![0].Roles.Select(role => role.Id));

        Assert.Null((await RunAsync(bot, service => service.EditAsync(TestBot.Admin(), id, Public, []))).Error);
        bot.Feeds.Publish(Url, "d", "c", "b", "a");
        await PollAsync(bot);
        Assert.Null(bot.Publisher.Sent.Last().Message.Text);
        Assert.Equal(["b", "b", "c", "d"], Titles(bot));
    }

    [Fact]
    public async Task Only_roles_that_user_and_bot_can_mention_are_accepted()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        async Task<string?> TryAddAsync(Actor actor, params ulong[] roles) =>
            (await RunAsync(bot, service => service.AddAsync(actor, Public, Url, roles))).Error?.Code;

        Assert.Equal(ErrorCodes.CannotMentionRole, await TryAddAsync(TestBot.Admin(), TestBot.AdminRoleId));
        Assert.Equal(ErrorCodes.CannotMentionRole, await TryAddAsync(TestBot.Admin(), TestBot.GuildId));
        Assert.Equal(ErrorCodes.BotCannotMentionRole, await TryAddAsync(Owner, TestBot.GuildId));
        Assert.Equal(ErrorCodes.RoleNotFound, await TryAddAsync(Owner, 999));
        Assert.Empty(bot.Feeds.Requests);

        var id = (await AddAsync(bot)).Id;
        Assert.Equal(
            ErrorCodes.CannotMentionRole,
            (await RunAsync(bot, service => service.EditAsync(TestBot.Admin(), id, Public, [TestBot.AdminRoleId]))).Error?.Code);
        Assert.Empty((await LoadAsync(bot)).MentionRoleIds);

        Assert.Null((await RunAsync(bot, service => service.EditAsync(TestBot.Admin(), id, Public, [TestBot.RoleId]))).Error);
        var log = (await bot.Get<AuditLogReader>().GetPageAsync(
            TestBot.Admin(), new AuditLogFilter("rss.feed.changed"), 1)).Value!.Entries;
        Assert.Contains(bot.Get<AuditFormatter>().Details(Assert.Single(log), TestBot.Admin()), detail => detail.EndsWith("Role"));
    }

    [Fact]
    public async Task Changing_only_the_roles_does_not_resume_a_paused_feed()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        var id = (await AddAsync(bot)).Id;
        await QueryAsync(bot, context => context.Subscriptions.ExecuteUpdateAsync(update => update
            .SetProperty(found => found.Paused, true)
            .SetProperty(found => found.LastError, ErrorCodes.DiscordTargetGone)));

        Assert.Null((await RunAsync(bot, service => service.EditAsync(TestBot.Admin(), id, Public, [TestBot.RoleId]))).Error);

        var subscription = await LoadAsync(bot);
        Assert.True(subscription.Paused);
        Assert.NotNull(subscription.LastError);
        Assert.Equal([TestBot.RoleId], subscription.MentionRoleIds);
    }

    [Fact]
    public async Task Old_entries_that_move_up_after_a_deletion_are_not_new()
    {
        await using var bot = await StartAsync();
        Publish(5, 4, 3);
        await AddAsync(bot);
        Publish(5, 3, 2);
        await PollAsync(bot);
        Assert.Empty(bot.Publisher.Sent);

        Publish(6, 5, 3);
        await PollAsync(bot);
        Assert.Equal(["6"], Titles(bot));

        void Publish(params int[] days) => bot.Feeds.Servers[Url] = _ => new HttpResponseMessage
        {
            Content = new StringContent($"<rss><channel>{string.Concat(days.Select(day =>
                $"<item><guid>{day}</guid><title>{day}</title><pubDate>{day} Jan 2027 10:00:00 GMT</pubDate></item>"))}</channel></rss>"),
        };
    }

    [Fact]
    public async Task Admins_learn_what_is_active_and_unused_feeds_are_deleted()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        bot.Feeds.Publish("https://example.com/2", "a");
        var activities = bot.Get<ModuleActivityService>();
        Assert.Empty(await activities.GetAsync(TestBot.Admin()));

        var id = (await AddAsync(bot)).Id;
        await AddAsync(bot, "https://example.com/2");
        Assert.StartsWith("2 ", (await activities.GetAsync(TestBot.Admin()))[RssModule.Id]);
        Assert.Empty(await activities.GetAsync(TestBot.Member()));
        await RunAsync(bot, service => service.PauseAsync(TestBot.Admin(), id));
        Assert.StartsWith("1 ", (await activities.GetAsync(TestBot.Admin()))[RssModule.Id]);
        await SetEnabledAsync(bot, false);
        Assert.Empty(await activities.GetAsync(TestBot.Admin()));

        await SetEnabledAsync(bot, true);
        await RunAsync(bot, service => service.RemoveAsync(TestBot.Admin(), id));
        await CleanUpAsync(bot);
        Assert.Equal(["https://example.com/2"], await QueryAsync(bot, context => context.Feeds.Select(feed => feed.Url).ToListAsync()));
        Assert.Equal(1, await QueryAsync(bot, context => context.FeedItems.CountAsync()));
    }

    [Fact]
    public async Task Commands_add_list_suggest_and_remove_feeds()
    {
        await using var bot = await StartAsync();
        bot.Feeds.Publish(Url, "a");
        bot.Feeds.Publish("https://other.example.com/", "a");
        await AddAsync(bot, "https://other.example.com/", Owner, Secret);

        Assert.Contains("Feed", (await UseAsync("add", ("url", "example.com/feed"))).Text);
        Assert.Contains("vollständige Adresse", (await UseAsync("add", ("url", "ftp://x"))).Text);
        Assert.Contains("Bitte gib nur Rollen an", (await UseAsync("add", ("url", "example.com/2"), ("roles", "Events"))).Text);
        bot.Feeds.Publish("https://example.com/2", "a");
        Assert.Contains("benachrichtigen <@&200>, <@&202>",
            (await UseAsync("add", ("url", "example.com/2"), ("roles", "<@&200> <@&202>"))).Text);
        var list = (await UseAsync("list")).Text!;
        Assert.Contains("Benachrichtigt <@&200>, <@&202>", list);
        Assert.Contains("<#301>", list);
        Assert.Contains("Verborgener Kanal", list);
        Assert.DoesNotContain("302", list);

        var suggestion = Assert.Single(await SuggestAsync("https://example.com/feed"));
        Assert.Equal("Feed (#public-channel)", suggestion.Name);
        Assert.Equal(3, (await SuggestAsync("")).Count);
        Assert.Contains("gibt es nicht", (await UseAsync("remove", ("feed", "typed text"))).Text);
        Assert.Contains("entfernt", (await UseAsync("remove", ("feed", (string)suggestion.Value))).Text);
        Assert.Equal(2, (await SuggestAsync("")).Count);

        // The bot cannot notify the role any more. Without this note, nobody would know why.
        Assert.DoesNotContain("zurzeit nicht", list);
        bot.Discord.RestrictedRoles.Add(TestBot.RoleId);
        Assert.Contains("Der Bot kann <@&200> zurzeit nicht benachrichtigen", (await UseAsync("list")).Text);

        Task<SimulatedInteraction.Reply> UseAsync(string command, params (string, object)[] options) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Command(Public, $"rss {command}", options));

        Task<List<AutocompleteResult>> SuggestAsync(string text) =>
            SimulatedInteraction.SuggestAsync(bot, "rss", "remove", "feed", text);
    }
}
