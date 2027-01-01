using System.Net;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Auditing;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Modules.Raffles;
using DiscordBot.Modules.Raffles.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DiscordBot.IntegrationTests;

public sealed class RaffleTests(PostgreSqlFixture database)
{
    private const ulong Public = 301;
    private const ulong Secret = 302;

    private static readonly RaffleInput _input = new("Summer", "Win something", "1", "1d");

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

    private static Task SetEnabledAsync(TestBot bot, bool enabled) =>
        bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), RafflesModule.Id, enabled);

    private static async Task<T> UseAsync<TService, T>(TestBot bot, Func<TService, Task<T>> action)
        where TService : notnull
    {
        await using var scope = bot.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static Task<T> RunAsync<T>(TestBot bot, Func<RaffleService, Task<T>> action) => UseAsync(bot, action);

    private static async Task<long> CreateAsync(
        TestBot bot, int winners = 1, Actor? actor = null, ulong channel = Public, params ulong[] entries)
    {
        var created = await RunAsync(bot, service => service.CreateAsync(
            actor ?? TestBot.Admin(), channel, _input with { Winners = $"{winners}" }));
        Assert.Null(created.Error);
        foreach (var user in entries)
        {
            Assert.True((await EnterAsync(bot, created.Value!.Id, user)).Value!.IsNew);
        }

        return created.Value!.Id;
    }

    private static Task<Result<EntryInfo>> EnterAsync(TestBot bot, long id, ulong user, ulong guild = TestBot.GuildId) =>
        UseAsync<RaffleEntryService, Result<EntryInfo>>(bot, service => service.EnterAsync(guild, user, $"User {user}", id));

    private static Task ScheduleAsync(TestBot bot, TimeSpan? after = null)
    {
        bot.Time.Now += after ?? TimeSpan.Zero;
        return UseAsync<RaffleScheduler, bool>(bot, async scheduler =>
        {
            await scheduler.DrawDueAsync(TestContext.Current.CancellationToken);
            return true;
        });
    }

    private static Task CountAsync(TestBot bot) => UseAsync<RaffleScheduler, bool>(bot, async scheduler =>
    {
        await scheduler.RefreshOutdatedAsync(TestContext.Current.CancellationToken);
        return true;
    });

    private static async Task CleanUpAsync(TestBot bot)
    {
        await using var scope = bot.Services.CreateAsyncScope();
        foreach (var task in scope.ServiceProvider.GetServices<ICleanupTask>())
        {
            await task.RunAsync(TestContext.Current.CancellationToken);
        }
    }

    private static async Task<T> QueryAsync<T>(TestBot bot, Func<RafflesDbContext, Task<T>> query)
    {
        await using var context = await bot.Get<IDbContextFactory<RafflesDbContext>>().CreateDbContextAsync();
        return await query(context);
    }

    private static Task<Raffle> LoadAsync(TestBot bot) => QueryAsync(bot, context => context.Raffles.SingleAsync());

    private static Task<List<ulong>> LoadWinnersAsync(TestBot bot) => QueryAsync(bot, context => context.Winners
        .Where(winner => winner.ReplacedAt == null).Select(winner => winner.UserId).Order().ToListAsync());

    private static string Field(Embed embed, string name) => embed.Fields.Single(field => field.Name == name).Value;

    private static ButtonComponent Button(MessageComponent components) =>
        components.Components.OfType<ActionRowComponent>().Single().Components.OfType<ButtonComponent>().Single();

    [Fact]
    public async Task A_raffle_is_posted_drawn_and_announced()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, entries: [11]);

        // The public messages are in the language of the server.
        var post = Assert.Single(bot.Publisher.Sent).Message;
        Assert.Equal(("Summer", "Win something"), (post.Embed!.Title, post.Embed.Description));
        Assert.Equal("0", Field(post.Embed, "Teilnahmen"));
        Assert.Contains($"<t:{bot.Time.Now.AddDays(1).ToUnixTimeSeconds()}:R>", Field(post.Embed, "Endet"));
        Assert.Equal(("Teilnehmen", $"raffles:enter:{id}"), (Button(post.Components!).Label, Button(post.Components!).CustomId));

        await CountAsync(bot);
        await CountAsync(bot);
        var counted = Assert.Single(bot.Publisher.Edited);
        Assert.Equal((1UL, "1"), (counted.MessageId, Field(counted.Message.Embed!, "Teilnahmen")));

        await ScheduleAsync(bot);
        Assert.Single(bot.Publisher.Sent);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        await ScheduleAsync(bot);

        Assert.Equal(2, bot.Publisher.Sent.Count);
        var result = bot.Publisher.Sent[1].Message;
        Assert.Contains("<@11>", result.Text);
        Assert.Contains("Du hast die Verlosung **Summer** gewonnen", result.Text);
        Assert.Equal([11UL], result.Mentions!.UserIds);
        Assert.Equal(1UL, bot.Publisher.ReplyTargets[1]);
        var final = bot.Publisher.Edited.Last().Message;
        Assert.Equal("<@11>", Field(final.Embed!, "Gewinner"));
        Assert.True(Button(final.Components!).IsDisabled);
        var raffle = await LoadAsync(bot);
        Assert.Equal((RaffleStatus.Completed, 2UL, bot.Time.Now), (raffle.Status, raffle.ResultMessageId, raffle.FinishedAt));

        // Nothing is left to do.
        var edits = bot.Publisher.Edited.Count;
        await CountAsync(bot);
        Assert.Equal(edits, bot.Publisher.Edited.Count);
    }

    [Fact]
    public async Task Simultaneous_clicks_create_only_one_entry()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot);

        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(() => EnterAsync(bot, id, 11))));

        Assert.All(results, result => Assert.True(result.Succeeded));
        Assert.Single(results, result => result.Value!.IsNew);
        Assert.Equal(1, await QueryAsync(bot, context => context.Entries.CountAsync()));
    }

    [Fact]
    public async Task Entering_during_the_draw_either_counts_or_is_refused()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, winners: 50, entries: [1000]);

        var entries = Enumerable.Range(1, 40).Select(user => Task.Run(() => EnterAsync(bot, id, (ulong)user))).ToList();
        Assert.Null((await RunAsync(bot, service => service.EndAsync(TestBot.Admin(), id))).Error);
        var results = await Task.WhenAll(entries);

        Assert.All(results.Where(result => !result.Succeeded), result => Assert.Equal(RaffleErrors.Closed, result.Error!.Code));
        // With enough places, everyone who got a confirmation has won.
        Assert.Equal(results.Count(result => result.Succeeded) + 1, (await LoadWinnersAsync(bot)).Count);
    }

    [Fact]
    public async Task Nobody_can_enter_late_or_in_another_server()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot);
        Assert.Equal(RaffleErrors.Gone, (await EnterAsync(bot, id, 11, guild: 101)).Error?.Code);
        Assert.Equal(RaffleErrors.Gone, (await EnterAsync(bot, 999, 11)).Error?.Code);

        bot.Time.Now += TimeSpan.FromDays(1);

        Assert.Equal(RaffleErrors.Closed, (await EnterAsync(bot, id, 11)).Error?.Code);
        Assert.Equal(0, await QueryAsync(bot, context => context.Entries.CountAsync()));
    }

    [Fact]
    public async Task A_raffle_that_ended_while_the_bot_was_offline_is_drawn_after_the_start()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot, entries: [11]);

        await using var restarted = await TestBot.StartAsync(bot.ConnectionString);
        restarted.Discord.IsConnected = true;
        restarted.Time.Now = bot.Time.Now;
        await ScheduleAsync(restarted, TimeSpan.FromDays(3));

        Assert.Contains("<@11>", Assert.Single(restarted.Publisher.Sent).Message.Text);
    }

    [Fact]
    public async Task A_crash_after_the_draw_does_not_change_the_winners()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, winners: 3, entries: [.. Enumerable.Range(11, 40).Select(user => (ulong)user)]);
        // Only the draw, as if the bot had stopped before announcing it.
        Assert.Null((await UseAsync<RaffleDrawer, Result>(bot, drawer => drawer.DrawAsync(id, endNow: true))).Error);
        var winners = await LoadWinnersAsync(bot);
        Assert.Equal(3, winners.Count);

        await using var restarted = await TestBot.StartAsync(bot.ConnectionString);
        restarted.Discord.IsConnected = true;
        restarted.Time.Now = bot.Time.Now;
        await ScheduleAsync(restarted);

        Assert.Equal(winners, await LoadWinnersAsync(restarted));
        Assert.Equal(winners, Assert.Single(restarted.Publisher.Sent).Message.Mentions!.UserIds.Order());
    }

    [Fact]
    public async Task Simultaneous_draws_announce_the_winners_once()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, winners: 2, entries: [11, 12, 13, 14, 15]);
        bot.Publisher.OnSend = () => Task.Delay(50);
        bot.Time.Now += TimeSpan.FromDays(1);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(number => Task.Run(() => number % 2 == 0
            ? ScheduleAsync(bot)
            : RunAsync(bot, service => service.EndAsync(TestBot.Admin(), id)))));

        Assert.Equal(2, bot.Publisher.Sent.Count);
        Assert.Equal(2, (await LoadWinnersAsync(bot)).Count);
    }

    [Fact]
    public async Task Former_members_cannot_win_and_everyone_wins_if_there_are_few_entries()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot, winners: 5, entries: [11, 12, 13]);
        bot.Discord.LeftUsers.Add(12);

        await ScheduleAsync(bot, TimeSpan.FromDays(1));

        Assert.Equal([11, 13], await LoadWinnersAsync(bot));
        Assert.Contains("Ihr habt", bot.Publisher.Sent[1].Message.Text);
    }

    [Fact]
    public async Task Without_entries_there_is_a_matching_message()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot);

        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        await ScheduleAsync(bot);

        Assert.Equal(2, bot.Publisher.Sent.Count);
        Assert.Contains("niemand teilgenommen", bot.Publisher.Sent[1].Message.Text);
        Assert.Equal("Es konnte niemand gezogen werden.", Field(bot.Publisher.Edited.Last().Message.Embed!, "Gewinner"));
    }

    [Fact]
    public async Task Every_entry_has_about_the_same_chance()
    {
        await using var bot = await StartAsync();
        var users = Enumerable.Range(11, 4).Select(user => (ulong)user).ToArray();
        var wins = users.ToDictionary(user => user, _ => 0);
        for (var raffle = 0; raffle < 100; raffle++)
        {
            var id = await CreateAsync(bot, entries: users);
            await UseAsync<RaffleDrawer, Result>(bot, drawer => drawer.DrawAsync(id, endNow: true));
            wins[await QueryAsync(bot, context => context.Winners
                .Where(winner => winner.RaffleId == id).Select(winner => winner.UserId).SingleAsync())]++;
        }

        // 25 on average. Outside of this range less than once in a million runs.
        Assert.All(wins.Values, count => Assert.InRange(count, 3, 50));
    }

    [Fact]
    public async Task If_discord_is_down_the_raffle_stays_closed_and_is_drawn_later()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, entries: [11]);
        bot.Discord.OnFetchMember = () => throw new HttpRequestException();

        Assert.Equal(
            RaffleErrors.DrawPostponed, (await RunAsync(bot, service => service.EndAsync(TestBot.Admin(), id))).Error?.Code);
        Assert.Equal(RaffleErrors.Closed, (await EnterAsync(bot, id, 12)).Error?.Code);
        await ScheduleAsync(bot);
        Assert.Empty(await LoadWinnersAsync(bot));

        bot.Discord.OnFetchMember = null;
        await ScheduleAsync(bot);
        Assert.Equal([11], await LoadWinnersAsync(bot));
        Assert.Equal(2, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task Winners_are_announced_later_if_the_bot_cannot_write()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, entries: [11]);
        bot.Publisher.Error = new Error(ErrorCodes.DiscordMissingAccess);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));

        var details = (await RunAsync(bot, service => service.GetDetailsAsync(TestBot.Admin(), id))).Value!;
        Assert.Equal(RaffleStatus.Drawn, details.Info.Status);
        Assert.Equal(ErrorCodes.DiscordMissingAccess, details.Error?.Code);
        Assert.Equal("User 11", Assert.Single(details.Winners).Name);

        // Not every two minutes, but immediately if someone asks for it.
        bot.Publisher.Error = null;
        await ScheduleAsync(bot, TimeSpan.FromMinutes(2));
        Assert.Single(bot.Publisher.Sent);
        Assert.Null((await RunAsync(bot, service => service.EndAsync(TestBot.Admin(), id))).Error);
        Assert.Contains("<@11>", bot.Publisher.Sent[1].Message.Text);
        Assert.Null((await RunAsync(bot, service => service.GetDetailsAsync(TestBot.Admin(), id))).Value!.Error);
    }

    [Fact]
    public async Task Announcing_is_given_up_after_a_day()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot, entries: [11]);
        bot.Publisher.Error = new Error(ErrorCodes.DiscordMissingAccess);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        await ScheduleAsync(bot, TimeSpan.FromHours(23));
        Assert.Equal(RaffleStatus.Drawn, (await LoadAsync(bot)).Status);

        await ScheduleAsync(bot, TimeSpan.FromHours(1));

        var raffle = await LoadAsync(bot);
        Assert.Equal((RaffleStatus.Completed, ErrorCodes.DiscordMissingAccess), (raffle.Status, raffle.LastError));
    }

    [Fact]
    public async Task Rerolls_replace_a_winner_and_nobody_wins_twice()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, winners: 2, entries: [11, 12, 13]);
        Task<Result<string>> RerollAsync(ulong? user) =>
            RunAsync(bot, service => service.RerollAsync(TestBot.Admin(), id, user));
        Assert.Equal(RaffleErrors.NotCompleted, (await RerollAsync(null)).Error?.Code);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        var first = await LoadWinnersAsync(bot);
        var other = new ulong[] { 11, 12, 13 }.Except(first).Single();

        Assert.Equal(RaffleErrors.ChooseWinner, (await RerollAsync(null)).Error?.Code);
        Assert.Equal(RaffleErrors.NotAWinner, (await RerollAsync(other)).Error?.Code);
        Assert.Equal($"User {other}", (await RerollAsync(first[0])).Value);

        Assert.Equal(new[] { first[1], other }.Order(), await LoadWinnersAsync(bot));
        // Only the new winner is notified.
        var message = bot.Publisher.Sent.Last().Message;
        Assert.Equal([other], message.Mentions!.UserIds);
        Assert.Contains("Neue Ziehung", message.Text);
        Assert.DoesNotContain($"{first[0]}", Field(bot.Publisher.Edited.Last().Message.Embed!, "Gewinner"));
        Assert.Equal(RaffleErrors.NotAWinner, (await RerollAsync(first[0])).Error?.Code);
        Assert.Equal(RaffleErrors.NoCandidates, (await RerollAsync(other)).Error?.Code);
        Assert.Equal(RaffleStatus.Completed, (await LoadAsync(bot)).Status);
    }

    [Fact]
    public async Task Simultaneous_rerolls_replace_a_winner_only_once()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, entries: [11, 12, 13, 14, 15, 16]);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        var winner = Assert.Single(await LoadWinnersAsync(bot));

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() =>
            RunAsync(bot, service => service.RerollAsync(TestBot.Admin(), id, winner)))));

        Assert.Single(results, result => result.Succeeded);
        Assert.Single(await LoadWinnersAsync(bot));
        Assert.Equal(3, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task Cancelled_raffles_are_closed_and_never_drawn()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot, entries: [11]);
        // The message is corrected later if Discord cannot be reached.
        bot.Publisher.Error = new Error(ErrorCodes.DiscordUnavailable);
        Assert.Null((await RunAsync(bot, service => service.CancelAsync(TestBot.Admin(), id))).Error);
        bot.Publisher.Error = null;
        await CountAsync(bot);

        Assert.Equal("Abgebrochen", Button(Assert.Single(bot.Publisher.Edited).Message.Components!).Label);
        Assert.Equal(RaffleErrors.Closed, (await EnterAsync(bot, id, 12)).Error?.Code);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        Assert.Single(bot.Publisher.Sent);
        Assert.Equal(RaffleErrors.AlreadyFinished, (await RunAsync(bot, service => service.EndAsync(TestBot.Admin(), id))).Error?.Code);
        Assert.Equal(RaffleErrors.AlreadyFinished, (await RunAsync(bot, service => service.CancelAsync(TestBot.Admin(), id))).Error?.Code);
    }

    [Fact]
    public async Task While_the_module_is_off_nothing_is_drawn()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot, entries: [11]);
        Assert.Equal("1 ", (await bot.Get<ModuleActivityService>().GetAsync(TestBot.Admin()))[RafflesModule.Id][..2]);
        await SetEnabledAsync(bot, false);
        await ScheduleAsync(bot, TimeSpan.FromDays(2));
        await CountAsync(bot);
        Assert.Single(bot.Publisher.Sent);
        Assert.Empty(bot.Publisher.Edited);

        await SetEnabledAsync(bot, true);
        await ScheduleAsync(bot);
        Assert.Equal(2, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task If_posting_fails_nothing_is_saved()
    {
        await using var bot = await StartAsync();
        bot.Publisher.Error = new Error(ErrorCodes.DiscordRejected);

        var created = await RunAsync(bot, service => service.CreateAsync(TestBot.Admin(), Public, _input));

        Assert.Equal(ErrorCodes.DiscordRejected, created.Error?.Code);
        Assert.Equal(0, await QueryAsync(bot, context => context.Raffles.CountAsync()));
    }

    [Fact]
    public async Task Raffles_left_behind_by_a_crash_while_posting_are_deleted()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot);
        await QueryAsync(bot, context => context.Raffles.ExecuteUpdateAsync(
            update => update.SetProperty(raffle => raffle.Status, RaffleStatus.Pending)));

        await ScheduleAsync(bot, TimeSpan.FromMinutes(5));
        Assert.Equal(1, await QueryAsync(bot, context => context.Raffles.CountAsync()));
        await ScheduleAsync(bot, TimeSpan.FromMinutes(6));
        Assert.Equal(0, await QueryAsync(bot, context => context.Raffles.CountAsync()));
    }

    [Fact]
    public async Task The_limit_also_holds_for_simultaneous_requests()
    {
        await using var bot = await StartAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(() =>
            RunAsync(bot, service => service.CreateAsync(TestBot.Admin(), Public, _input)))));

        Assert.Equal(25, results.Count(result => result.Succeeded));
        Assert.All(results.Where(result => !result.Succeeded), result => Assert.Equal(RaffleErrors.TooManyRaffles, result.Error!.Code));
        Assert.Equal(25, bot.Publisher.Sent.Count);
    }

    [Fact]
    public async Task Access_is_checked_and_hidden_raffles_do_not_exist()
    {
        await using var bot = await StartAsync();
        Assert.Equal(
            ErrorCodes.AccessDenied,
            (await RunAsync(bot, service => service.CreateAsync(TestBot.Member(), Public, _input))).Error?.Code);
        Assert.Equal(
            ErrorCodes.ChannelNotFound,
            (await RunAsync(bot, service => service.CreateAsync(TestBot.Admin(), Secret, _input))).Error?.Code);
        var hidden = await CreateAsync(bot, actor: Owner, channel: Secret, entries: [11]);

        Assert.Empty((await RunAsync(bot, service => service.GetListAsync(TestBot.Admin(), false))).Value!.Raffles);
        Assert.Single((await RunAsync(bot, service => service.GetListAsync(Owner, false))).Value!.Raffles);
        foreach (var actor in new[] { TestBot.Admin(), Owner with { GuildId = 101 } })
        {
            // The module is not even enabled in the other server.
            var expected = actor.GuildId == 101 ? ErrorCodes.GuildNotFound : RaffleErrors.NotFound;
            string?[] codes =
            [
                (await RunAsync(bot, service => service.GetDetailsAsync(actor, hidden))).Error?.Code,
                (await RunAsync(bot, service => service.GetParticipantsAsync(actor, hidden))).Error?.Code,
                (await RunAsync(bot, service => service.EndAsync(actor, hidden))).Error?.Code,
                (await RunAsync(bot, service => service.CancelAsync(actor, hidden))).Error?.Code,
                (await RunAsync(bot, service => service.RerollAsync(actor, hidden, null))).Error?.Code,
            ];
            Assert.All(codes, code => Assert.True(code == expected || actor.GuildId == 101 && code is not null, code));
        }

        Assert.Single(bot.Publisher.Sent);
    }

    [Fact]
    public async Task Finished_raffles_are_deleted_after_the_retention_period()
    {
        await using var bot = await StartAsync();
        await CreateAsync(bot, entries: [11]);
        await ScheduleAsync(bot, TimeSpan.FromDays(1));
        bot.Time.Now += TimeSpan.FromDays(89);
        // Turned off before the end, so never drawn.
        await CreateAsync(bot, entries: [11]);
        await SetEnabledAsync(bot, false);
        await CleanUpAsync(bot);
        Assert.Equal(2, await QueryAsync(bot, context => context.Raffles.CountAsync()));

        bot.Time.Now += TimeSpan.FromDays(2);
        await CleanUpAsync(bot);
        Assert.Equal(1, await QueryAsync(bot, context => context.Raffles.CountAsync()));
        Assert.Equal(0, await QueryAsync(bot, context => context.Winners.CountAsync()));

        bot.Time.Now += TimeSpan.FromDays(91);
        await CleanUpAsync(bot);
        Assert.Equal(0, await QueryAsync(bot, context => context.Entries.CountAsync()));
    }

    [Fact]
    public async Task Finished_raffles_are_listed_in_pages()
    {
        await using var bot = await StartAsync();
        for (var raffle = 0; raffle < 11; raffle++)
        {
            var id = await CreateAsync(bot);
            await RunAsync(bot, service => service.CancelAsync(TestBot.Admin(), id));
        }

        var second = (await RunAsync(bot, service => service.GetListAsync(TestBot.Admin(), finished: true, page: 2))).Value!;
        Assert.Equal((2, 1), (second.PageCount, second.Raffles.Count));
        var log = (await bot.Get<AuditLogReader>().GetPageAsync(
            TestBot.Admin(), new AuditLogFilter("raffles.cancelled"), 1)).Value!;
        Assert.NotEmpty(log.Entries);
    }

    [Fact]
    public async Task Participants_are_listed_in_pages_in_the_order_of_entering()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot);
        Task<Result<ParticipantList>> GetAsync(Actor actor, int page) =>
            RunAsync(bot, service => service.GetParticipantsAsync(actor, id, page));
        var empty = (await GetAsync(TestBot.Admin(), 1)).Value!;
        Assert.Equal((0, 1), (empty.Participants.Count, empty.PageCount));

        // Higher IDs first, so that the order is not the one of the primary key.
        for (var user = 130UL; user > 100; user--)
        {
            bot.Time.Now += TimeSpan.FromSeconds(1);
            await EnterAsync(bot, id, user);
        }

        var first = (await GetAsync(TestBot.Admin(), 1)).Value!;
        var second = (await GetAsync(TestBot.Admin(), 2)).Value!;
        Assert.Equal((25, 5, 2), (first.Participants.Count, second.Participants.Count, first.PageCount));
        Assert.Equal((130UL, "User 130"), (first.Participants[0].UserId, first.Participants[0].Name));
        Assert.Equal(new ParticipantInfo(101, "User 101", bot.Time.Now), second.Participants.Last());
        // A page that no longer exists.
        Assert.Equal(second.Participants, (await GetAsync(TestBot.Admin(), 9)).Value!.Participants);
        Assert.Equal(ErrorCodes.AccessDenied, (await GetAsync(TestBot.Member(), 1)).Error?.Code);
    }

    [Fact]
    public async Task Everything_works_with_commands_buttons_and_the_form()
    {
        await using var bot = await StartAsync();
        var form = (await CommandAsync("create")).Form!;
        Assert.Equal("Neue Verlosung", form.Title);

        // A mistake does not lose the input.
        var failed = await SubmitAsync(form.CustomId, "bald");
        Assert.Contains("3t 12h", failed.Text);
        var again = (await ClickAsync(failed.EditButtonId!)).Form!;
        Assert.Contains("erschienen", (await SubmitAsync(again.CustomId, "3t 12h")).Text);
        var raffle = await LoadAsync(bot);
        Assert.Equal((bot.Time.Now.AddHours(84), 2), (raffle.EndsAt, raffle.WinnerCount));

        var enterId = Button(bot.Publisher.Sent[0].Message.Components!).CustomId;
        Assert.Contains("Du nimmst an der Verlosung teil", (await ClickAsync(enterId, 11)).Text);
        var second = await ClickAsync(enterId, 11);
        Assert.Contains("bereits", second.Text);
        Assert.Contains("nicht mehr", (await ClickAsync(second.EditButtonId!, 11)).Text);
        Assert.Equal(0, await QueryAsync(bot, context => context.Entries.CountAsync()));
        foreach (var user in new ulong[] { 11, 12, 13 })
        {
            await ClickAsync(enterId, user);
        }

        Assert.All(
            (await RunAsync(bot, service => service.GetParticipantsAsync(TestBot.Admin(), raffle.Id))).Value!.Participants,
            participant => Assert.False(string.IsNullOrEmpty(participant.Name)));
        Assert.Contains("3 Teilnahmen", (await CommandAsync("list")).Text);
        Assert.Empty(await SuggestAsync("reroll", ""));
        var suggestion = Assert.Single(await SuggestAsync("end", "SUMM"));
        Assert.Equal("Summer (#public-channel)", suggestion.Name);
        Assert.Empty(await SuggestAsync("end", "winter"));
        Assert.Single(await SuggestAsync("cancel", ""));
        Assert.Contains("gibt es nicht", (await CommandAsync("end", ("raffle", "Summer"))).Text);
        Assert.Contains("gezogen und verkündet", (await CommandAsync("end", ("raffle", suggestion.Value))).Text);

        var id = Assert.Single(await SuggestAsync("reroll", "")).Value;
        Assert.Contains("mehrere Gewinner", (await CommandAsync("reroll", ("raffle", id))).Text);
        var winner = Substitute.For<IUser>();
        var winnerId = (await LoadWinnersAsync(bot))[0];
        winner.Id.Returns(winnerId);
        Assert.Contains("**User ", (await CommandAsync("reroll", ("raffle", id), ("user", winner))).Text);
        Assert.Contains("bereits gezogen", (await CommandAsync("cancel", ("raffle", id))).Text);
        Assert.Contains("keine laufenden", (await CommandAsync("list")).Text);

        Task<SimulatedInteraction.Reply> CommandAsync(string name, params (string, object)[] options) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Command(Public, $"raffle {name}", options));

        Task<SimulatedInteraction.Reply> ClickAsync(string customId, ulong user = 1) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Button(customId), user);

        Task<SimulatedInteraction.Reply> SubmitAsync(string customId, string end) =>
            SimulatedInteraction.ExecuteAsync(bot, SimulatedInteraction.Form(
                customId, ("name", "Summer"), ("description", "Text"), ("winners", "2"), ("end", end), ("image", "")));

        Task<List<AutocompleteResult>> SuggestAsync(string command, string text) =>
            SimulatedInteraction.SuggestAsync(bot, "raffle", command, "raffle", text);
    }

    [Fact]
    public async Task The_page_shows_the_seconds_of_an_entry()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot);
        bot.Time.Now += TimeSpan.FromSeconds(42);
        await EnterAsync(bot, id, 101);
        bot.Discord.MemberRoles = [TestBot.AdminRoleId];
        using var browser = await bot.LogInAsync();

        Assert.Contains(":00:42", await browser.GetStringAsync($"/dashboard/{TestBot.GuildId}/raffles/{id}"));
    }

    [Fact]
    public async Task All_pages_can_be_opened()
    {
        await using var bot = await StartAsync();
        var id = await CreateAsync(bot);
        bot.Discord.MemberRoles = [TestBot.AdminRoleId];
        using var browser = await bot.LogInAsync();

        foreach (var page in new[] { "raffles", "raffles/new", $"raffles/{id}", "raffles/999" })
        {
            using var response = await browser.GetAsync($"/dashboard/{TestBot.GuildId}/{page}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }
}
