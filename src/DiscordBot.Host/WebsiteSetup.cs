using System.Globalization;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Modules;
using DiscordBot.Host.Authentication;
using DiscordBot.Host.Components;
using DiscordBot.Host.Content;
using DiscordBot.Host.Dashboard;
using DiscordBot.Web.Shared;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;

namespace DiscordBot.Host;

public static class WebsiteSetup
{
    // Images may come from any https address, because users enter addresses of their own.
    private const string ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data: https:; style-src 'self' 'unsafe-inline'; object-src 'none'; "
        + "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static IServiceCollection AddWebsite(this IServiceCollection services)
    {
        services.AddWebsiteAuthentication();
        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddMudServices(options =>
        {
            options.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomLeft;
            options.SnackbarConfiguration.PreventDuplicates = true;
            options.SnackbarConfiguration.VisibleStateDuration = 3000;
            options.SnackbarConfiguration.HideTransitionDuration = 300;
        });
        services.AddTransient<MudLocalizer, TranslatedMudLocalizer>();
        services.AddWebShared();

        services.AddSingleton<ServerListService>();
        services.AddSingleton<TextPlaceholders>();
        services.AddSingleton<MarkdownRenderer>();
        services.AddSingleton<LegalTexts>();
        services.AddSingleton<WebsiteBranding>();
        services.AddSingleton<AuditFormatter>();
        services.AddScoped<DashboardState>();

        services.AddOptions<RequestLocalizationOptions>().Configure<IOptions<BotOptions>>((localization, bot) =>
        {
            // Order of the built-in providers: address (removed), cookie, browser.
            var cultures = SupportedLanguages.All.Select(language => language.Culture).ToList();
            localization.SupportedCultures = cultures;
            localization.SupportedUICultures = cultures;
            localization.DefaultRequestCulture = new(bot.Value.DefaultLanguage);
            localization.RequestCultureProviders.RemoveAt(0);
        });
        return services;
    }

    public static void UseWebsite(this WebApplication app)
    {
        UsePublicBaseUrl(app);
        app.UseExceptionHandler("/error/500", createScopeForErrors: true);
        app.UseWhen(
            context => !context.Request.Path.StartsWithSegments("/health"),
            branch => branch.UseStatusCodePagesWithReExecute("/error/{0}", createScopeForStatusCodePages: true));
        app.UseRouting();
        app.Use((context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            return next(context);
        });
        app.UseRequestLocalization();
        app.UseAuthentication();
        app.UseDashboardLogin();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.MapStaticAssets();
        app.MapAuthenticationEndpoints();
        app.MapInstallEndpoints();
        app.MapLanguageEndpoint();
        app.MapGet(WebsiteBranding.ImagePath,
            (HttpContext context, WebsiteBranding branding) => branding.GetImageFile(context));
        app.MapRazorComponents<App>()
            // The policy above is stricter than Blazor's own header, which would replace it.
            .AddInteractiveServerRenderMode(options => options.ContentSecurityFrameAncestorsPolicy = null)
            .AddAdditionalAssemblies(GetPageAssemblies(app.Services.GetRequiredService<ModuleRegistry>()));

        app.Services.GetRequiredService<LegalTexts>().WarnIfMissing();
        app.Services.GetRequiredService<WebsiteBranding>().WarnIfMissing();
    }

    /// <summary>Modules bring their own pages. Those of unavailable modules cannot be opened.</summary>
    public static System.Reflection.Assembly[] GetPageAssemblies(ModuleRegistry registry) =>
        [.. registry.All.Where(module => module.Availability.IsAvailable).Select(module => module.Assembly)];

    /// <summary>
    /// The configured address is used for all links and redirects, so nothing depends on headers of a proxy.
    /// </summary>
    private static void UsePublicBaseUrl(IApplicationBuilder app)
    {
        var url = new Uri(app.ApplicationServices.GetRequiredService<IOptions<BotOptions>>().Value.PublicBaseUrl);
        // Without the default port, because Discord compares redirect addresses exactly.
        var host = url.IsDefaultPort ? new HostString(url.Host) : new HostString(url.Host, url.Port);
        app.Use((context, next) =>
        {
            context.Request.Scheme = url.Scheme;
            context.Request.Host = host;
            return next(context);
        });
    }

    private static void MapLanguageEndpoint(this IEndpointRouteBuilder app) =>
        app.MapGet("/language/{code}", (string code, string? returnUrl, HttpContext context) =>
        {
            if (SupportedLanguages.Find(code) is not { } language)
            {
                return Results.NotFound();
            }

            context.Response.Cookies.Append(
                Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.DefaultCookieName,
                Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(new(language.Culture)),
                new CookieOptions
                {
                    MaxAge = TimeSpan.FromDays(365),
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps,
                    HttpOnly = true,
                    IsEssential = true,
                });
            return Results.LocalRedirect(
                Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult.IsLocalUrl(returnUrl) ? returnUrl : "/");
        });
}
