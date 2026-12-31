using System.Net;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Statistics;
using DiscordBot.Modules.Rss;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class AdminDashboardTests(PostgreSqlFixture database)
{
    private const string Page = "/dashboard/admin";

    private async Task<TestBot> StartAsync(string superUserIds)
    {
        var bot = new TestBot(await database.CreateDatabaseAsync(), allowNewGuilds: true, encryptionKey: 0)
        {
            SuperUserIds = superUserIds,
        };
        await bot.JoinAsync();
        await bot.JoinAsync(101);
        await bot.JoinAsync(102);
        await bot.Get<GuildMembershipService>().HandleLeftAsync(102);
        bot.UserApi.Guilds = $"[{FakeDiscordUserApi.Guild(100, "Guild 100", Discord.GuildPermission.ManageGuild)}]";
        return bot;
    }

    [Theory]
    [InlineData("")]
    [InlineData("2,11")]
    public async Task Nobody_else_learns_that_the_page_exists(string superUserIds)
    {
        await using var bot = await StartAsync(superUserIds);
        // Even the owner of a server.
        bot.Discord.OwnerId = 1;
        using var browser = await bot.LogInAsync();

        using var response = await browser.GetAsync(Page);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("PostgreSQL", await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(Page, await browser.GetStringAsync("/dashboard/100"));
        Assert.Equal(ErrorCodes.AccessDenied, (await bot.Get<GlobalStatisticsService>().GetAsync(1)).Error!.Code);
        Assert.Equal(ErrorCodes.AccessDenied, (await bot.Get<GlobalStatisticsService>().GetAsync(null)).Error!.Code);
    }

    [Fact]
    public async Task Super_users_see_numbers_but_no_servers_of_others()
    {
        await using var bot = await StartAsync("5, 1");
        using var browser = await bot.LogInAsync();

        var html = await browser.GetStringAsync(Page);

        Assert.Contains("Admin-Dashboard", html);
        Assert.Contains("PostgreSQL", html);
        Assert.Contains("core.guilds", html);
        // The menu lists the servers of the user, as on other pages.
        Assert.Contains("href=\"/dashboard/100\"", html);
        foreach (var other in new[] { 101, 102 })
        {
            Assert.DoesNotContain($"Guild {other}", html);
            Assert.DoesNotContain($"/dashboard/{other}", html);
        }

        var servers = await browser.GetStringAsync("/dashboard");
        Assert.Contains("Guild 100", servers);
        Assert.Contains($"href=\"{Page}\"", servers);

        // No additional permissions on servers.
        using var server = await browser.GetAsync("/dashboard/101");
        Assert.Equal(HttpStatusCode.NotFound, server.StatusCode);
    }

    [Fact]
    public async Task The_numbers_cover_all_servers()
    {
        await using var bot = await StartAsync("1");
        const string Url = "https://example.com/feed";
        bot.Feeds.Publish(Url, "b", "a");
        foreach (var guild in new ulong[] { 100, 101 })
        {
            await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(guild), RssModule.Id, true);
        }

        await using (var scope = bot.Services.CreateAsyncScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<FeedService>()
                .AddAsync(TestBot.Admin(), 301, Url, [])).Succeeded);
        }

        using var first = await bot.LogInAsync();
        using var second = await bot.LogInAsync();

        var numbers = (await bot.Get<GlobalStatisticsService>().GetAsync(1)).Value!;

        Assert.Equal(new ServerStatistics(2, 2, 1), numbers.Servers);
        Assert.Equal(new LoginStatistics(1, 2), numbers.Logins);
        var rss = numbers.Modules.Single(module => module.Module.Id == RssModule.Id);
        Assert.Equal(2, rss.Servers);
        Assert.Equal([1L, 0, 1, 0, 2], rss.Values!.Select(value => value.Value));
        Assert.All(numbers.Modules, module => Assert.NotEmpty(module.Values!));
        Assert.All(numbers.Modules.SelectMany(module => module.Values!), value => Assert.DoesNotContain("Statistics.", value.Label));
        Assert.StartsWith("18", numbers.Database.Version);
        Assert.True(numbers.Database.Size > 0 && numbers.Database.Connections > 0);
        Assert.Contains(numbers.Database.Tables, table => (table.Schema, table.Name) == ("twitch", "subscriptions"));
    }
}
