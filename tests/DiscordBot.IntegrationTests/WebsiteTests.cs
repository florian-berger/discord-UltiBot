using System.Net;
using Discord;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Modules.Announcements;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class WebsiteTests(PostgreSqlFixture database)
{
    private static async Task<(HttpStatusCode Status, string Html)> OpenAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(path);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/docs")]
    [InlineData("/docs/getting-started")]
    [InlineData("/docs/permissions")]
    [InlineData("/docs/modules/announcements")]
    public async Task Public_pages_need_no_login_and_no_connection(string path)
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();

        var (status, html) = await OpenAsync(browser, path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Test bot", html);
        Assert.Contains("https://example.com/source", html);
        Assert.DoesNotContain("blazor.web.js", html);
        Assert.DoesNotContain("noindex", html);
        Assert.DoesNotContain("{{", html);
    }

    [Fact]
    public async Task Name_and_picture_of_the_bot_are_used_without_own_values()
    {
        await using var bot = await TestBot.StartAsync(database);
        bot.Discord.AvatarUrl = "https://cdn.example.com/avatar.png";
        using var browser = bot.CreateBrowser();

        var (_, html) = await OpenAsync(browser, "/");

        Assert.Contains("<h1>Test bot</h1>", html);
        Assert.Contains("class=\"avatar\" src=\"https://cdn.example.com/avatar.png\"", html);
        Assert.Matches("<link rel=\"icon\" type=\"image/svg\\+xml\" href=\"favicon[^\"]*\\.svg\"", html);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(browser, "/branding/image")).Status);
    }

    [Fact]
    public async Task The_operator_can_choose_name_and_image_of_the_website()
    {
        await using var bot = new TestBot(await database.CreateDatabaseAsync(), allowNewGuilds: true, encryptionKey: 0)
        {
            WebsiteName = "My <website>",
            WebsiteImage = "logo.png",
        };
        bot.Discord.AvatarUrl = "https://cdn.example.com/avatar.png";
        using var browser = bot.CreateBrowser();

        // As long as the file is missing, the picture of the bot is shown.
        Assert.Contains("avatar.png", (await OpenAsync(browser, "/")).Html);

        await File.WriteAllBytesAsync(Path.Combine(bot.BrandingDirectory, "logo.png"), [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(bot.BrandingDirectory, "other.png"), [4]);
        var html = await browser.GetStringAsync("/");
        Assert.Contains("<h1>My &lt;website&gt;</h1>", html);
        Assert.Contains("<title>My &lt;website&gt;</title>", html);
        Assert.DoesNotContain("Test bot", html);
        Assert.DoesNotContain("avatar", html);
        Assert.Contains("src=\"/branding/image?v=", html);
        Assert.Contains("<link rel=\"icon\" href=\"/branding/image?v=", html);
        Assert.DoesNotContain("favicon", html);

        using var image = await browser.GetAsync("/branding/image");
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal([1, 2, 3], await image.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(browser, "/branding/other.png")).Status);
    }

    [Fact]
    public async Task The_image_of_the_website_can_be_an_address()
    {
        await using var bot = new TestBot(await database.CreateDatabaseAsync(), allowNewGuilds: true, encryptionKey: 0)
        {
            WebsiteImage = "https://example.com/logo.png",
        };
        using var browser = bot.CreateBrowser();

        var (_, html) = await OpenAsync(browser, "/");

        Assert.Contains("src=\"https://example.com/logo.png\"", html);
        Assert.Contains("<h1>Test bot</h1>", html);
    }

    [Fact]
    public async Task Every_dashboard_page_requires_a_login()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();
        var routes = bot.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Where(route => route.StartsWith("/dashboard"))
            .Select(route => route.Replace("{GuildId:long}", "100"))
            .ToHashSet();
        Assert.Contains("/dashboard/100/announcements", routes);
        Assert.True(routes.Count >= 8);

        foreach (var route in routes.Append("/dashboard/does/not/exist").Append("/DASHBOARD/100"))
        {
            using var response = await browser.GetAsync(route);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/login", response.Headers.Location!.AbsolutePath);
        }
    }

    [Fact]
    public async Task Only_admins_and_allowed_roles_can_open_a_server()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        using var browser = await bot.LogInAsync();
        string[] adminPages = ["/dashboard/100/permissions", "/dashboard/100/settings", "/dashboard/100/audit"];
        string[] memberPages = ["/dashboard/100", "/dashboard/100/announcements"];

        // A normal member gets the same answer as for a server without the bot.
        foreach (var page in adminPages.Concat(memberPages).Append("/dashboard/5000"))
        {
            var (status, html) = await OpenAsync(browser, page);
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Contains("Seite nicht gefunden", html);
            Assert.DoesNotContain("Guild 100", html);
        }

        // With a granted role, the module can be opened.
        await bot.Get<RoleGrantService>().SetAsync(
            TestBot.Admin(), AnnouncementsModule.Id, new HashSet<ulong> { TestBot.RoleId });
        bot.Discord.MemberRoles = [TestBot.RoleId];
        bot.Time.Now += ActorProvider.MemberCacheDuration;
        foreach (var page in memberPages)
        {
            Assert.Equal(HttpStatusCode.OK, (await OpenAsync(browser, page)).Status);
        }

        foreach (var page in adminPages)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(browser, page)).Status);
        }

        bot.Discord.OwnerId = 1;
        foreach (var page in adminPages.Concat(memberPages))
        {
            var (status, html) = await OpenAsync(browser, page);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("Guild 100", html);
            Assert.Contains("noindex", html);
            Assert.DoesNotContain("secret-channel", html);
        }
    }

    [Fact]
    public async Task The_server_list_separates_servers_with_and_without_the_bot()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync(101);
        await bot.Get<RoleGrantService>().SetAsync(
            TestBot.Admin(101), AnnouncementsModule.Id, new HashSet<ulong> { TestBot.RoleId });
        bot.Discord.MemberRoles = [TestBot.RoleId];
        bot.UserApi.Guilds = "[" + string.Join(',',
            FakeDiscordUserApi.Guild(100, "Managed", GuildPermission.ManageGuild),
            FakeDiscordUserApi.Guild(101, "Allowed role"),
            FakeDiscordUserApi.Guild(102, "Only member"),
            FakeDiscordUserApi.Guild(5000, "Can add", GuildPermission.Administrator),
            FakeDiscordUserApi.Guild(5001, "Cannot add")) + "]";
        using var browser = await bot.LogInAsync();

        var (_, html) = await OpenAsync(browser, "/dashboard");

        Assert.Contains("href=\"/dashboard/100\"", html);
        Assert.Contains("href=\"/dashboard/101\"", html);
        Assert.Contains("href=\"/install/5000\"", html);
        Assert.DoesNotContain("Only member", html);
        Assert.DoesNotContain("Cannot add", html);
    }

    [Fact]
    public async Task Discord_is_asked_for_the_servers_of_a_user_only_once_a_minute()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        bot.UserApi.Guilds = $"[{FakeDiscordUserApi.Guild(100, "Managed", GuildPermission.ManageGuild)}]";
        using var browser = await bot.LogInAsync();
        var before = bot.UserApi.GuildsRequests;

        // The header and the page need the list at the same time, here even in several tabs.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => OpenAsync(browser, "/dashboard")));
        Assert.Equal(before + 1, bot.UserApi.GuildsRequests);

        bot.Time.Now += TimeSpan.FromSeconds(59);
        await OpenAsync(browser, "/dashboard");
        Assert.Equal(before + 1, bot.UserApi.GuildsRequests);

        bot.Time.Now += TimeSpan.FromSeconds(1);
        await OpenAsync(browser, "/dashboard");
        Assert.Equal(before + 2, bot.UserApi.GuildsRequests);
    }

    [Fact]
    public async Task After_too_many_requests_the_old_list_is_shown_until_Discord_allows_the_next_one()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        bot.UserApi.Guilds = $"[{FakeDiscordUserApi.Guild(100, "Managed", GuildPermission.ManageGuild)}]";
        using var browser = await bot.LogInAsync();
        await OpenAsync(browser, "/dashboard");
        var before = bot.UserApi.GuildsRequests;

        bot.UserApi.GuildsStatus = HttpStatusCode.TooManyRequests;
        bot.UserApi.RetryAfter = TimeSpan.FromSeconds(30);
        bot.Time.Now += TimeSpan.FromSeconds(60);
        for (var i = 0; i < 3; i++)
        {
            Assert.Contains("href=\"/dashboard/100\"", (await OpenAsync(browser, "/dashboard")).Html);
        }

        Assert.Equal(before + 1, bot.UserApi.GuildsRequests);

        bot.UserApi.GuildsStatus = HttpStatusCode.OK;
        bot.Time.Now += TimeSpan.FromSeconds(29);
        await OpenAsync(browser, "/dashboard");
        Assert.Equal(before + 1, bot.UserApi.GuildsRequests);

        bot.Time.Now += TimeSpan.FromSeconds(1);
        await OpenAsync(browser, "/dashboard");
        Assert.Equal(before + 2, bot.UserApi.GuildsRequests);

        // A list that is too old is not shown anymore.
        bot.UserApi.GuildsStatus = HttpStatusCode.TooManyRequests;
        bot.Time.Now += TimeSpan.FromMinutes(10);
        Assert.DoesNotContain("href=\"/dashboard/100\"", (await OpenAsync(browser, "/dashboard")).Html);
    }

    [Fact]
    public async Task Adding_the_bot_leads_through_Discord_and_checks_the_way_back()
    {
        await using var bot = await TestBot.StartAsync(database);
        bot.UserApi.Guilds = "[" + string.Join(',',
            FakeDiscordUserApi.Guild(5000, "Can add", GuildPermission.ManageGuild),
            FakeDiscordUserApi.Guild(5001, "Cannot add")) + "]";
        using var browser = await bot.LogInAsync();

        using var install = await browser.GetAsync("/install/5000");
        var query = System.Web.HttpUtility.ParseQueryString(install.Headers.Location!.Query);
        Assert.Equal("discord.com", install.Headers.Location.Host);
        Assert.Equal("5000", query["guild_id"]);
        Assert.Equal("bot applications.commands", query["scope"]);
        Assert.Equal("274945100800", query["permissions"]);
        Assert.Equal("http://localhost/install/callback", query["redirect_uri"]);

        using var callback = await browser.GetAsync(
            $"/install/callback?code=x&guild_id=666&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Equal("/dashboard/added/5000", callback.Headers.Location!.OriginalString);
        using var forged = await browser.GetAsync("/install/callback?code=x&guild_id=5000&state=forged");
        Assert.Equal("/dashboard", forged.Headers.Location!.OriginalString);

        Assert.Equal(HttpStatusCode.Forbidden, (await OpenAsync(browser, "/install/5001")).Status);
        using var anonymous = bot.CreateBrowser();
        Assert.Equal(HttpStatusCode.Redirect, (await OpenAsync(anonymous, "/install/5000")).Status);
    }

    [Fact]
    public async Task Without_ALLOW_NEW_GUILDS_the_bot_cannot_be_added()
    {
        await using var bot = await TestBot.StartAsync(database, allowNewGuilds: false);
        bot.UserApi.Guilds = "[" + FakeDiscordUserApi.Guild(5000, "Can add", GuildPermission.ManageGuild) + "]";
        using var browser = await bot.LogInAsync();

        Assert.DoesNotContain("/install/", (await OpenAsync(browser, "/dashboard")).Html);
        Assert.DoesNotContain("#add", (await OpenAsync(browser, "/")).Html);
        Assert.Equal(HttpStatusCode.Forbidden, (await OpenAsync(browser, "/install/5000")).Status);
    }

    [Fact]
    public async Task The_language_comes_from_the_cookie_the_browser_or_the_default()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();
        Assert.Contains("Mit Discord anmelden", (await OpenAsync(browser, "/")).Html);

        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        Assert.Contains("Log in with Discord", (await OpenAsync(browser, "/")).Html);

        using var change = await browser.GetAsync("/language/de?returnUrl=%2Fdocs");
        Assert.Equal("/docs", change.Headers.Location!.OriginalString);
        var (_, html) = await OpenAsync(browser, "/docs/modules/announcements");
        Assert.Contains("<html lang=\"de\" ", html);
        Assert.Contains("/announce [channel] [roles]", html);
        Assert.Contains("Schreibt eine Ankündigung", html);
    }

    [Theory]
    [InlineData("dark", "all", "dark")]
    [InlineData("light", "not all", "light")]
    [InlineData(null, "(prefers-color-scheme: dark)", "auto")]
    [InlineData("\"><script>", "(prefers-color-scheme: dark)", "auto")]
    public async Task The_color_mode_is_already_right_in_the_first_response(
        string? cookie, string media, string selected)
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();
        if (cookie is not null)
        {
            browser.DefaultRequestHeaders.Add("Cookie", $"theme={Uri.EscapeDataString(cookie)}");
        }

        var (_, html) = await OpenAsync(browser, "/");
        Assert.Contains($"id=\"theme-dark\" media=\"{media}\"", html);
        Assert.Contains($"data-theme=\"{selected}\"", html);
    }

    [Fact]
    public async Task Legal_texts_are_shown_as_soon_as_they_exist()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(browser, "/privacy")).Status);
        Assert.DoesNotContain("href=\"/privacy\"", (await OpenAsync(browser, "/")).Html);

        // Only in English, but the visitor uses German.
        await File.WriteAllTextAsync(
            Path.Combine(bot.LegalDirectory, "privacy.en.md"), "# Privacy\n\nDeleted after {{audit_log_retention_days}} days");

        Assert.Contains("href=\"/privacy\"", (await OpenAsync(browser, "/")).Html);
        Assert.Contains("Deleted after 180 days", (await OpenAsync(browser, "/privacy")).Html);
    }

    [Fact]
    public async Task Admins_are_told_about_missing_and_unfinished_legal_texts()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), AnnouncementsModule.Id, true);
        await bot.Get<RoleGrantService>().SetAsync(
            TestBot.Admin(), AnnouncementsModule.Id, new HashSet<ulong> { TestBot.RoleId });
        bot.Discord.MemberRoles = [TestBot.RoleId];
        using var browser = await bot.LogInAsync();

        async Task<string> OpenDashboardAsync()
        {
            var (status, html) = await OpenAsync(browser, $"/dashboard/{TestBot.GuildId}");
            Assert.Equal(HttpStatusCode.OK, status);
            return WebUtility.HtmlDecode(html);
        }

        // Users who are not admins see nothing.
        Assert.DoesNotContain("rechtlichen Texte", await OpenDashboardAsync());

        bot.Discord.OwnerId = 1;
        Assert.Contains("Diese rechtlichen Texte fehlen: Impressum, Datenschutzerklärung.", await OpenDashboardAsync());

        // The finished German text does not hide that the English one is still a template.
        await File.WriteAllTextAsync(Path.Combine(bot.LegalDirectory, "privacy.de.md"), "# Fertig");
        await File.WriteAllTextAsync(Path.Combine(bot.LegalDirectory, "privacy.en.md"), "# Privacy\n\n> Template. Replace");
        var html = await OpenDashboardAsync();
        Assert.Contains("Diese rechtlichen Texte fehlen: Impressum.", html);
        Assert.Contains("unfertige Vorlagen: Datenschutzerklärung.", html);

        await File.WriteAllTextAsync(Path.Combine(bot.LegalDirectory, "privacy.en.md"), "# Done");
        await File.WriteAllTextAsync(Path.Combine(bot.LegalDirectory, "legal-notice.de.md"), "# Fertig");
        Assert.DoesNotContain("rechtlichen Texte", await OpenDashboardAsync());
    }

    [Fact]
    public async Task Unknown_pages_show_an_error_page_with_the_right_status()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = bot.CreateBrowser();

        foreach (var path in new[] { "/unknown", "/docs/unknown", "/docs/modules/unknown", "/dev/guilds" })
        {
            var (status, html) = await OpenAsync(browser, path);
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Contains("Seite nicht gefunden", html);
        }
    }

    [Fact]
    public async Task Pages_cannot_be_embedded_or_load_foreign_scripts()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var browser = await bot.LogInAsync();

        foreach (var path in new[] { "/", "/dashboard" })
        {
            using var response = await browser.GetAsync(path);
            var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("default-src 'self'", policy);
            Assert.Contains("frame-ancestors 'none'", policy);
        }
    }
}
