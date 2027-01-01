using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using DiscordBot.Core.Guilds;
using DiscordBot.Gateway;
using DiscordBot.Gateway.Commands;
using DiscordBot.Host.Authentication;
using DiscordBot.Modules.Announcements;
using DiscordBot.Modules.Rss.Fetching;
using DiscordBot.Modules.Twitch.Api;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DiscordBot.IntegrationTests;

/// <summary>The real application with its own empty database, but without a connection to Discord.</summary>
public sealed class TestBot(string connectionString, bool allowNewGuilds, byte encryptionKey)
    : WebApplicationFactory<Program>
{
    public const ulong GuildId = 100;
    public const ulong RoleId = 200;

    public const ulong OtherRoleId = 202;

    /// <summary>Has "Manage Server", but no access to hidden channels.</summary>
    public const ulong AdminRoleId = 201;

    public string ConnectionString { get; } = connectionString;
    public string PublicBaseUrl { get; init; } = "http://localhost";
    public FakeDiscord Discord { get; } = new();
    public FakePublisher Publisher { get; } = new();
    public FakeDiscordUserApi UserApi { get; } = new();
    public FakeFeeds Feeds { get; } = new();
    public FakeTwitch Twitch { get; } = new();

    /// <summary>Whether the operator has entered credentials for Twitch.</summary>
    public bool HasTwitch { get; init; } = true;

    /// <summary>As entered by the operator.</summary>
    public string SuperUserIds { get; init; } = "";
    public string WebsiteName { get; init; } = "";
    public string WebsiteImage { get; init; } = "";

    public MutableTime Time { get; } = new();
    public RecordingLifecycle Lifecycle { get; } = new();
    public string LegalDirectory { get; } = Directory.CreateTempSubdirectory("discord-bot-legal").FullName;
    public string BrandingDirectory { get; } = Directory.CreateTempSubdirectory("discord-bot-branding").FullName;

    public static async Task<TestBot> StartAsync(PostgreSqlFixture database, bool allowNewGuilds = true) =>
        await StartAsync(await database.CreateDatabaseAsync(), allowNewGuilds);

    /// <summary>With an existing database, like after a restart.</summary>
    public static async Task<TestBot> StartAsync(
        string connectionString, bool allowNewGuilds = true, byte encryptionKey = 0)
    {
        var bot = new TestBot(connectionString, allowNewGuilds, encryptionKey);
        _ = bot.Services; // Starts the application, including migrations.
        await bot.Get<CommandCatalog>().LoadAsync();
        return bot;
    }

    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    public async Task<TResult> QueryAsync<TResult>(Func<CoreDbContext, Task<TResult>> query)
    {
        await using var context = await Get<IDbContextFactory<CoreDbContext>>().CreateDbContextAsync();
        return await query(context);
    }

    public Task<bool> JoinAsync(ulong guildId = GuildId) =>
        Get<GuildMembershipService>().HandleJoinedAsync(new CurrentGuild(guildId, $"Guild {guildId}", null));

    /// <summary>A browser that has not logged in. It keeps cookies, but does not follow redirects.</summary>
    public HttpClient CreateBrowser() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Goes through the complete login, with a fake answer from Discord.</summary>
    public async Task<HttpClient> LogInAsync()
    {
        var browser = CreateBrowser();
        using var challenge = await browser.GetAsync("/login");
        var state = System.Web.HttpUtility.ParseQueryString(challenge.Headers.Location!.Query)["state"]!;
        using var callback = await browser.GetAsync($"/signin-discord?code=code&state={Uri.EscapeDataString(state)}");
        Assert.Equal("/dashboard", callback.Headers.Location?.OriginalString);
        return browser;
    }

    public static Actor Admin(ulong guildId = GuildId) => Member(guildId) with { IsGuildAdmin = true };

    public static Actor Member(ulong guildId = GuildId, params ulong[] roles) =>
        new(1, guildId, "User", "", false, roles.ToHashSet(), ActorSource.Web);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        foreach (var directory in new[] { LegalDirectory, BrandingDirectory })
        {
            if (disposing && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var key = new byte[32];
        key[0] = encryptionKey;
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Discord:Token", "token");
        builder.UseSetting("Discord:ClientId", "123456789012345678");
        builder.UseSetting("Discord:ClientSecret", "secret");
        builder.UseSetting("Bot:EncryptionKey", Convert.ToBase64String(key));
        builder.UseSetting("Bot:PublicBaseUrl", PublicBaseUrl);
        builder.UseSetting("Bot:AllowNewGuilds", allowNewGuilds.ToString());
        builder.UseSetting("Bot:DefaultLanguage", "de");
        builder.UseSetting("Bot:SuperUserIds", SuperUserIds);
        builder.UseSetting("Bot:SourceCodeUrl", "https://example.com/source");
        builder.UseSetting("Bot:LegalDirectory", LegalDirectory);
        builder.UseSetting("Bot:BrandingDirectory", BrandingDirectory);
        builder.UseSetting("Bot:WebsiteName", WebsiteName);
        builder.UseSetting("Bot:WebsiteImage", WebsiteImage);
        // Compose passes empty values if nothing is configured.
        builder.UseSetting("Twitch:ClientId", HasTwitch ? "twitch-id" : "");
        builder.UseSetting("Twitch:ClientSecret", HasTwitch ? "twitch-secret" : "");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
        builder.ConfigureTestServices(services =>
        {
            services.Remove(services.Single(service => service.ImplementationType == typeof(DiscordConnectionService)));
            services.Replace(ServiceDescriptor.Singleton<IGuildSource>(Discord));
            services.Replace(ServiceDescriptor.Singleton<IGuildActions>(Discord));
            services.Replace(ServiceDescriptor.Singleton<IGatewayStatus>(Discord));
            services.Replace(ServiceDescriptor.Singleton<IBotIdentity>(Discord));
            services.Replace(ServiceDescriptor.Singleton<ICommandSender>(Discord));
            services.Replace(ServiceDescriptor.Singleton<IDiscordPublisher>(Publisher));
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
            services.AddSingleton<IModuleLifecycle>(Lifecycle);
            services.AddHttpClient(DiscordUserApi.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => UserApi);
            services.AddHttpClient(FeedHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => Feeds);
            services.AddHttpClient(TwitchHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => Twitch);
            services.Configure<OAuthOptions>(
                AuthenticationSetup.DiscordScheme, options => options.BackchannelHttpHandler = UserApi);
        });
    }
}

/// <summary>What the bot sees and does. The bot is in all guilds with an ID below 1000, except those it has left.</summary>
public sealed class FakeDiscord : IGuildSource, IGuildActions, IBotIdentity, ICommandSender, IGatewayStatus
{
    public string? Name => "Test bot";
    public string? AvatarUrl { get; set; }

    public bool IsConnected { get; set; }

    /// <summary>Never, so that background jobs do not run during tests.</summary>
    public Task WaitUntilReadyAsync(CancellationToken cancellationToken) =>
        Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

    public List<(ulong GuildId, int Modules)> Registrations { get; } = [];
    public bool FailRegistration { get; set; }

    public HashSet<ulong> LeftGuilds { get; } = [];
    public string? Nickname { get; set; }
    public string? AboutMe { get; set; }
    public GuildPermission BotPermissions { get; set; } = GuildPermission.ChangeNickname | GuildPermission.EmbedLinks;

    /// <summary>Result of all changes to the bot itself.</summary>
    public Result ActionResult { get; set; } = Result.Success;

    /// <summary>Roles of the website user. Null if they are not a member.</summary>
    public HashSet<ulong>? MemberRoles { get; set; } = [];

    /// <summary>Former members.</summary>
    public HashSet<ulong> LeftUsers { get; } = [];

    /// <summary>Runs whenever a member is fetched, e.g. to simulate an outage.</summary>
    public Action? OnFetchMember { get; set; }

    public ulong OwnerId { get; set; } = 2;

    public HashSet<ulong> DeletedRoles { get; } = [];

    /// <summary>Not everyone may mention these roles any more.</summary>
    public HashSet<ulong> RestrictedRoles { get; } = [];

    public GuildSnapshot? Find(ulong guildId) => guildId >= 1000 || LeftGuilds.Contains(guildId) ? null : new GuildSnapshot(
        guildId, $"Guild {guildId}", null, OwnerId, 3, new HashSet<ulong>(),
        [.. new[]
        {
            new RoleSnapshot(guildId, "@everyone", 0, 0,
                GuildPermission.ViewChannel | GuildPermission.SendMessages | BotPermissions),
            new RoleSnapshot(TestBot.RoleId, "Role", 0, 1, default, !RestrictedRoles.Contains(TestBot.RoleId)),
            new RoleSnapshot(TestBot.OtherRoleId, "Events", 0, 1, default, !RestrictedRoles.Contains(TestBot.OtherRoleId)),
            new RoleSnapshot(TestBot.AdminRoleId, "Admins", 0, 2, GuildPermission.ManageGuild),
        }.Where(role => !DeletedRoles.Contains(role.Id))],
        [
            new ChannelSnapshot(301, "public-channel", 0, "Category", 0, []),
            new ChannelSnapshot(302, "secret-channel", 1, null, 0,
                [
                    new OverwriteSnapshot(guildId, PermissionTarget.Role, default, ChannelPermission.ViewChannel),
                    new OverwriteSnapshot(3, PermissionTarget.User, ChannelPermission.ViewChannel, default),
                ]),
        ],
        Nickname);

    public Task<GuildMember?> FetchMemberAsync(ulong guildId, ulong userId, CancellationToken cancellationToken)
    {
        OnFetchMember?.Invoke();
        return Task.FromResult(MemberRoles is null || LeftUsers.Contains(userId)
            ? null
            : new GuildMember(userId, guildId, userId == 1 ? "User" : $"User {userId}", "", MemberRoles, null));
    }

    public Task ReplaceAsync(ulong guildId, ModuleInfo[] modules)
    {
        if (FailRegistration)
        {
            throw new HttpRequestException();
        }

        Registrations.Add((guildId, modules.Length));
        return Task.CompletedTask;
    }

    public Task<Result> SetNicknameAsync(ulong guildId, string? nickname, CancellationToken cancellationToken) =>
        Act(() => Nickname = nickname);

    public Task<Result> SetAboutMeAsync(ulong guildId, string? aboutMe, CancellationToken cancellationToken) =>
        Act(() => AboutMe = aboutMe);

    public Task<Result> LeaveAsync(ulong guildId, CancellationToken cancellationToken) =>
        Act(() => LeftGuilds.Add(guildId));

    private Task<Result> Act(Action action)
    {
        if (ActionResult.Succeeded)
        {
            action();
        }

        return Task.FromResult(ActionResult);
    }
}

/// <summary>Remembers all messages. Their IDs are 1, 2, 3 and so on.</summary>
public sealed class FakePublisher : IDiscordPublisher
{
    public List<(ulong GuildId, ulong ChannelId, OutgoingMessage Message)> Sent { get; } = [];

    /// <summary>For each message in <see cref="Sent"/>, the ID of the message it replies to.</summary>
    public List<ulong?> ReplyTargets { get; } = [];

    /// <summary>Successful edits.</summary>
    public List<(ulong MessageId, OutgoingMessage Message)> Edited { get; } = [];

    /// <summary>Set to let all attempts fail.</summary>
    public Error? Error { get; set; }

    /// <summary>Runs before a message is sent.</summary>
    public Func<Task>? OnSend { get; set; }

    public async Task<Result<ulong>> SendAsync(
        ulong guildId, ulong channelId, OutgoingMessage message, ulong? replyToMessageId,
        CancellationToken cancellationToken)
    {
        if (OnSend is not null)
        {
            await OnSend();
        }

        if (Error is not null)
        {
            return Error;
        }

        lock (Sent)
        {
            Sent.Add((guildId, channelId, message));
            ReplyTargets.Add(replyToMessageId);
            return (ulong)Sent.Count;
        }
    }

    public Task<Result> EditAsync(
        ulong guildId, ulong channelId, ulong messageId, OutgoingMessage message, CancellationToken cancellationToken)
    {
        if (Error is not null)
        {
            return Task.FromResult<Result>(Error);
        }

        lock (Edited)
        {
            Edited.Add((messageId, message));
        }

        return Task.FromResult(Result.Success);
    }
}

/// <summary>Discord's answers to the login and to requests on behalf of the user (ID 1).</summary>
public sealed class FakeDiscordUserApi : HttpMessageHandler
{
    private int _tokens;
    private int _guildsRequests;

    public string Guilds { get; set; } = "[]";
    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode GuildsStatus { get; set; } = HttpStatusCode.OK;
    public TimeSpan? RetryAfter { get; set; }

    /// <summary>How often the servers of the user were requested.</summary>
    public int GuildsRequests => _guildsRequests;

    /// <summary>The refresh tokens in the order of their use.</summary>
    public List<string> UsedRefreshTokens { get; } = [];

    public static string Guild(ulong id, string name, GuildPermission permissions = default) =>
        $$"""{"id":"{{id}}","name":"{{name}}","icon":null,"owner":false,"permissions":"{{(ulong)permissions}}"}""";

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        switch (request.RequestUri!.AbsolutePath)
        {
            case "/api/v10/oauth2/token":
                var form = System.Web.HttpUtility.ParseQueryString(
                    await request.Content!.ReadAsStringAsync(cancellationToken));
                if (form["grant_type"] == "refresh_token")
                {
                    UsedRefreshTokens.Add(form["refresh_token"]!);
                }

                var number = Interlocked.Increment(ref _tokens);
                return Json(TokenStatus,
                    $$"""{"access_token":"access{{number}}","refresh_token":"refresh{{number}}","token_type":"Bearer","expires_in":604800}""");
            case "/api/v10/users/@me":
                return Json(HttpStatusCode.OK, """{"id":"1","username":"user","global_name":"Test User","avatar":null}""");
            case "/api/v10/users/@me/guilds":
                Interlocked.Increment(ref _guildsRequests);
                // Long enough for simultaneous requests to overlap.
                await Task.Delay(50, cancellationToken);
                var response = Json(GuildsStatus, Guilds);
                response.Headers.RetryAfter = RetryAfter is { } delay ? new(delay) : null;
                return response;
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    // The application disposes its clients, but this handler is used by all of them.
    protected override void Dispose(bool disposing)
    {
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>The web servers of all feeds.</summary>
public sealed class FakeFeeds : HttpMessageHandler
{
    public ConcurrentDictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> Servers { get; } = new();

    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>An RSS feed with these entries, given from the newest to the oldest.</summary>
    public void Publish(string url, params string[] entries) => Servers[url] = _ => new HttpResponseMessage
    {
        Content = new StringContent(
            $"<rss><channel><title>Feed</title>{string.Concat(entries.Select(entry =>
                $"<item><guid>{entry}</guid><title>{entry}</title><link>https://example.com/{entry}</link></item>"))}</channel></rss>"),
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        Requests.Enqueue(url);
        return Servers.TryGetValue(url, out var server)
            ? Task.FromResult(server(request))
            : throw new HttpRequestException("Unknown host");
    }

    protected override void Dispose(bool disposing)
    {
    }
}

/// <summary>The servers of Twitch. Everyone who is known here can go live.</summary>
public sealed class FakeTwitch : HttpMessageHandler
{
    private int _tokens;

    /// <summary>Names by login.</summary>
    public ConcurrentDictionary<string, string> Users { get; } = new();

    /// <summary>Current streams by login.</summary>
    public ConcurrentDictionary<string, (string Id, DateTimeOffset StartedAt)> Streams { get; } = new();

    public string Title { get; set; } = "Title";
    public string Category { get; set; } = "Chess";

    /// <summary>For everything except tokens.</summary>
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;

    /// <summary>Replaces the list of streams.</summary>
    public string? BrokenAnswer { get; set; }

    public int TokenRequests => _tokens;

    /// <summary>The numbers of streamers in the requests for streams.</summary>
    public ConcurrentQueue<int> StreamRequests { get; } = new();

    /// <summary>Also changes with every new token.</summary>
    public string? ValidToken { get; set; }

    public static string GetId(string login) => $"id_{login}";

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!;
        if (url.AbsoluteUri == "https://id.twitch.tv/oauth2/token")
        {
            var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(
                ("twitch-id", "twitch-secret", "client_credentials"),
                (form["client_id"], form["client_secret"], form["grant_type"]));
            ValidToken = $"token{Interlocked.Increment(ref _tokens)}";
            return Answer(TokenStatus, new { access_token = ValidToken, expires_in = 5_000_000, token_type = "bearer" });
        }

        Assert.Equal("api.twitch.tv", url.Host);
        Assert.Equal("twitch-id", request.Headers.GetValues("Client-Id").Single());
        if (request.Headers.Authorization?.ToString() != $"Bearer {ValidToken}")
        {
            return Answer(HttpStatusCode.Unauthorized, new { message = "Invalid OAuth token" });
        }

        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        if (url.AbsolutePath == "/helix/users")
        {
            var logins = query.GetValues("login") ?? [];
            var ids = query.GetValues("id") ?? [];
            return Answer(Status, new
            {
                data = Users.Where(user => logins.Contains(user.Key) || ids.Contains(GetId(user.Key))).Select(user => new
                {
                    id = GetId(user.Key),
                    login = user.Key,
                    display_name = user.Value,
                    profile_image_url = $"https://example.com/{user.Key}.png",
                }),
            });
        }

        Assert.Equal("/helix/streams", url.AbsolutePath);
        var userIds = query.GetValues("user_id") ?? [];
        StreamRequests.Enqueue(userIds.Length);
        return BrokenAnswer is not null
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(BrokenAnswer) }
            : Answer(Status, new
            {
                data = Streams.Where(stream => userIds.Contains(GetId(stream.Key))).Select(stream => new
                {
                    id = stream.Value.Id,
                    user_id = GetId(stream.Key),
                    user_login = stream.Key,
                    user_name = Users[stream.Key],
                    game_name = Category,
                    type = "live",
                    title = Title,
                    started_at = stream.Value.StartedAt.UtcDateTime,
                    thumbnail_url = "https://example.com/preview-{width}x{height}.jpg",
                }),
                pagination = new { },
            });
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, object content) => new(status)
    {
        Content = JsonContent.Create(status == HttpStatusCode.OK ? content : new { status = (int)status }),
    };

    protected override void Dispose(bool disposing)
    {
    }
}

public sealed class MutableTime : TimeProvider
{
    // PostgreSQL stores microseconds, so start without smaller parts.
    // The test browser expires cookies by the real clock, so this must stay in the future.
    public DateTimeOffset Now { get; set; } = new(2100, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class RecordingLifecycle : IModuleLifecycle
{
    public string ModuleId => AnnouncementsModule.Id;
    public List<string> Calls { get; } = [];

    public Task OnEnabledAsync(ulong guildId, CancellationToken cancellationToken) => Record($"enabled {guildId}");

    public Task OnDisabledAsync(ulong guildId, CancellationToken cancellationToken) => Record($"disabled {guildId}");

    public Task DeleteGuildDataAsync(ulong guildId, CancellationToken cancellationToken) => Record($"deleted {guildId}");

    private Task Record(string call)
    {
        Calls.Add(call);
        return Task.CompletedTask;
    }
}
