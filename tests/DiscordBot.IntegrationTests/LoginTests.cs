using System.Net;
using DiscordBot.Core.Data;
using DiscordBot.Host.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DiscordBot.IntegrationTests;

public sealed class LoginTests(PostgreSqlFixture database)
{
    private static async Task<HttpStatusCode> GetStatusAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(path);
        return response.StatusCode;
    }

    [Fact]
    public async Task Login_asks_Discord_for_the_minimum_and_returns_to_the_requested_page()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();

        using var dashboard = await browser.GetAsync("/dashboard/100/settings");
        Assert.Equal("/login", dashboard.Headers.Location!.AbsolutePath);
        using var login = await browser.GetAsync(dashboard.Headers.Location);

        var query = System.Web.HttpUtility.ParseQueryString(login.Headers.Location!.Query);
        Assert.Equal("discord.com", login.Headers.Location.Host);
        Assert.Equal("identify guilds", query["scope"]);
        Assert.Equal("none", query["prompt"]);
        Assert.Equal("http://localhost/signin-discord", query["redirect_uri"]);

        using var callback = await browser.GetAsync(
            $"/signin-discord?code=code&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Equal("/dashboard/100/settings", callback.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    public async Task Login_and_language_never_lead_to_other_websites(string returnUrl)
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();
        var query = "?returnUrl=" + Uri.EscapeDataString(returnUrl);

        using var login = await browser.GetAsync("/login" + query);
        using var language = await browser.GetAsync("/language/en" + query);

        Assert.Equal("/dashboard", login.Headers.Location!.OriginalString);
        Assert.Equal("/", language.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_cancelled_or_forged_login_returns_to_the_landing_page()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();

        using var forged = await browser.GetAsync("/signin-discord?code=code&state=forged");

        Assert.Equal("/?login=failed", forged.Headers.Location!.OriginalString);
        Assert.Equal(0, await bot.QueryAsync(context => context.WebSessions.CountAsync()));
    }

    [Fact]
    public void Reasons_from_the_address_cannot_add_lines_to_the_log() =>
        Assert.Equal("a  b c", AuthenticationSetup.ToSingleLine("a\r\nb\u001bc"));

    [Fact]
    public async Task Sessions_last_with_regular_use_and_end_after_seven_days_without()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();

        // Much longer than 7 days in total, but never unused for that long.
        for (var i = 0; i < 5; i++)
        {
            bot.Time.Now += TimeSpan.FromDays(6.9);
            Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(browser, "/dashboard"));
        }

        bot.Time.Now += TimeSpan.FromDays(7.1);
        Assert.Equal(HttpStatusCode.Redirect, await GetStatusAsync(browser, "/dashboard"));
    }

    [Fact]
    public async Task Sessions_are_extended_at_most_once_per_hour()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();
        var start = bot.Time.Now;
        Task<DateTimeOffset> GetEndAsync() => bot.QueryAsync(context =>
            context.WebSessions.Select(session => session.ExpiresAt).SingleAsync());

        bot.Time.Now = start.AddMinutes(59);
        using var early = await browser.PostAsync("/session/extend", null);
        Assert.Equal(HttpStatusCode.NoContent, early.StatusCode);
        Assert.Equal(start.AddDays(7), await GetEndAsync());

        bot.Time.Now = start.AddMinutes(60);
        using var extended = await browser.PostAsync("/session/extend", null);
        Assert.Equal(start.AddMinutes(60).AddDays(7), await GetEndAsync());
    }

    [Fact]
    public async Task Logging_out_needs_a_valid_form_and_ends_the_session()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();

        using var forged = await browser.PostAsync("/logout", null);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(browser, "/dashboard"));

        var page = await browser.GetStringAsync("/dashboard");
        var token = System.Text.RegularExpressions.Regex.Match(
            page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using var content = new FormUrlEncodedContent([new("__RequestVerificationToken", token)]);
        using var logout = await browser.PostAsync("/logout", content);

        Assert.Equal("/", logout.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Redirect, await GetStatusAsync(browser, "/dashboard"));
        Assert.Equal(0, await bot.QueryAsync(context => context.WebSessions.CountAsync()));
    }

    [Fact]
    public async Task Logins_survive_a_restart_but_not_a_changed_encryption_key()
    {
        var connection = await database.CreateDatabaseAsync();
        string cookie;
        await using (var bot = await TestBot.StartAsync(connection))
        {
            using var browser = bot.CreateBrowser();
            using var challenge = await browser.GetAsync("/login");
            var state = System.Web.HttpUtility.ParseQueryString(challenge.Headers.Location!.Query)["state"]!;
            using var callback = await browser.GetAsync(
                $"/signin-discord?code=code&state={Uri.EscapeDataString(state)}");
            cookie = callback.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("session="))
                .Split(';')[0];

            // Neither the tokens nor the master key are readable in the database.
            var keys = await bot.QueryAsync(context =>
                context.DataProtectionKeys.Select(key => key.Xml!).ToListAsync());
            Assert.All(keys, xml => Assert.Contains("MasterKeyDecryptor", xml));
            Assert.All(keys, xml => Assert.DoesNotContain("<masterKey", xml));
            var ticket = await bot.QueryAsync(context => context.WebSessions.Select(row => row.Ticket).SingleAsync());
            Assert.DoesNotContain("access1", System.Text.Encoding.UTF8.GetString(ticket));
        }

        async Task<HttpStatusCode> OpenDashboardAsync(byte encryptionKey)
        {
            await using var bot = await TestBot.StartAsync(connection, encryptionKey: encryptionKey);
            using var browser = bot.CreateBrowser();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/dashboard");
            request.Headers.Add("Cookie", cookie);
            using var response = await browser.SendAsync(request);
            if (encryptionKey != 0)
            {
                // A new login works, because a new master key was created.
                using var second = await bot.LogInAsync();
                Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(second, "/dashboard"));
            }

            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await OpenDashboardAsync(0));
        Assert.Equal(HttpStatusCode.Redirect, await OpenDashboardAsync(1));
    }

    [Fact]
    public async Task Discord_tokens_are_renewed_once_even_with_parallel_requests()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();
        await GetStatusAsync(browser, "/dashboard");
        Assert.Empty(bot.UserApi.UsedRefreshTokens);

        bot.Time.Now += TimeSpan.FromDays(6.5);
        ClearCache(bot);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => GetStatusAsync(browser, "/dashboard")));
        Assert.Equal(["refresh1"], bot.UserApi.UsedRefreshTokens);

        // The new refresh token was saved, although the session was extended by the same requests.
        bot.Time.Now += TimeSpan.FromDays(6.5);
        ClearCache(bot);
        await GetStatusAsync(browser, "/dashboard");
        Assert.Equal(["refresh1", "refresh2"], bot.UserApi.UsedRefreshTokens);
    }

    [Fact]
    public async Task A_rejected_refresh_token_ends_the_session_but_an_outage_does_not()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();

        bot.Time.Now += TimeSpan.FromDays(6.5);
        bot.UserApi.TokenStatus = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(browser, "/dashboard"));

        ClearCache(bot);
        bot.UserApi.TokenStatus = HttpStatusCode.BadRequest;
        await GetStatusAsync(browser, "/dashboard");
        Assert.Equal(0, await bot.QueryAsync(context => context.WebSessions.CountAsync()));
    }

    private static void ClearCache(TestBot bot) => ((MemoryCache)bot.Get<IMemoryCache>()).Clear();
}
