using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using DiscordBot.Core.Configuration;
using DiscordBot.Web.Shared;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Authentication;

public static class AuthenticationSetup
{
    public const string DiscordScheme = "Discord";
    public const string LoginPath = "/login";
    public const string DashboardPath = "/dashboard";

    /// <summary>Avoids a database write for every request, but still counts every day of use.</summary>
    public static readonly TimeSpan ExtendAfter = TimeSpan.FromHours(1);

    public static IServiceCollection AddWebsiteAuthentication(this IServiceCollection services)
    {
        services.AddSingleton<WebSessionStore>();
        services.AddSingleton<DiscordUserApi>();
        services.AddSingleton<DiscordTokenService>();
        services.AddHttpClient(DiscordUserApi.HttpClientName, ConfigureClient);
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, SessionAuthenticationStateProvider>();
        services.AddAuthorization();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie()
            .AddOAuth(DiscordScheme, _ => { });

        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<WebSessionStore>((options, sessions) =>
            {
                options.Cookie.Name = "session";
                options.LoginPath = LoginPath;
                options.ReturnUrlParameter = "returnUrl";
                options.ExpireTimeSpan = WebSessionStore.Lifetime;
                options.SlidingExpiration = true;
                options.SessionStore = sessions;
                options.Events.OnCheckSlidingExpiration = context =>
                {
                    context.ShouldRenew = context.ElapsedTime >= ExtendAfter;
                    return Task.CompletedTask;
                };
            });

        services.AddOptions<OAuthOptions>(DiscordScheme)
            .Configure<IOptions<DiscordOptions>>((options, discord) =>
            {
                options.ClientId = discord.Value.ClientId.ToString(CultureInfo.InvariantCulture);
                options.ClientSecret = discord.Value.ClientSecret;
                options.AuthorizationEndpoint = DiscordUserApi.AuthorizationEndpoint;
                options.TokenEndpoint = DiscordUserApi.TokenEndpoint;
                options.UserInformationEndpoint = DiscordUserApi.UserEndpoint;
                options.CallbackPath = "/signin-discord";
                options.Scope.Add("identify");
                options.Scope.Add("guilds");
                options.SaveTokens = true;
                // Discord returns with a normal link, for which "Lax" is enough. The default would need HTTPS.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Events.OnRedirectToAuthorizationEndpoint = context =>
                {
                    // Users who have already authorized the app do not see Discord's approval screen again.
                    context.Response.Redirect(context.RedirectUri + "&prompt=none");
                    return Task.CompletedTask;
                };
                options.Events.OnCreatingTicket = AddUserAsync;
                options.Events.OnRemoteFailure = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(typeof(AuthenticationSetup))
                        .LogInformation("A login was not completed: {Reason}", ToSingleLine(context.Failure?.Message));
                    context.Response.Redirect("/?login=failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });

        return services;
    }

    public static void MapAuthenticationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(LoginPath, (HttpContext context, string? returnUrl) =>
        {
            // Never redirect to other websites.
            var target = RedirectHttpResult.IsLocalUrl(returnUrl) ? returnUrl : DashboardPath;
            return context.User.Identity?.IsAuthenticated == true
                ? Results.LocalRedirect(target)
                : Results.Challenge(
                    new AuthenticationProperties { RedirectUri = target, IsPersistent = true }, [DiscordScheme]);
        });

        app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest();
            }

            await context.SignOutAsync();
            return Results.LocalRedirect("/");
        });

        // The authentication itself extends the session; this only gives open pages something to call.
        app.MapPost("/session/extend", (HttpContext context) =>
            context.User.Identity?.IsAuthenticated == true ? Results.NoContent() : Results.Unauthorized());
    }

    /// <summary>Everything below /dashboard requires a login, so that no page can be left open by accident.</summary>
    public static IApplicationBuilder UseDashboardLogin(this IApplicationBuilder app) =>
        app.Use((context, next) =>
            context.Request.Path.StartsWithSegments(DashboardPath) && context.User.Identity?.IsAuthenticated != true
                ? context.ChallengeAsync()
                : next(context));

    public static void ConfigureClient(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(10);
        // Discord rejects requests without this format.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordBot (self-hosted, 1.0)");
    }

    /// <summary>The reason can come from the address, which must not be able to add lines of its own to the log.</summary>
    public static string ToSingleLine(string? text) =>
        string.Concat((text ?? "").Select(character => char.IsControl(character) ? ' ' : character));

    private static async Task AddUserAsync(OAuthCreatingTicketContext context)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
        request.Headers.Authorization = new("Bearer", context.AccessToken);
        request.Headers.UserAgent.ParseAdd("DiscordBot (self-hosted, 1.0)");
        using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
        response.EnsureSuccessStatusCode();
        using var user = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted));

        var id = user.RootElement.GetProperty("id").GetString()!;
        var name = GetText("global_name") ?? GetText("username")!;
        context.Identity!.AddClaim(new Claim(ClaimTypes.NameIdentifier, id));
        context.Identity.AddClaim(new Claim(ClaimTypes.Name, name));
        if (GetText("avatar") is { } avatar)
        {
            context.Identity.AddClaim(new Claim(
                UserClaims.AvatarUrl, $"https://cdn.discordapp.com/avatars/{id}/{avatar}.png?size=64"));
        }

        string? GetText(string property) =>
            user.RootElement.TryGetProperty(property, out var value) ? value.GetString() : null;
    }
}
