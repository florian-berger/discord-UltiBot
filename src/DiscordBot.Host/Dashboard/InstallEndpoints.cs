using System.Globalization;
using System.Security.Cryptography;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Guilds;
using DiscordBot.Host.Authentication;
using DiscordBot.Web.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Dashboard;

/// <summary>Leads through Discord's dialog for adding the bot to a server.</summary>
public static class InstallEndpoints
{
    /// <summary>
    /// View Channels, Send Messages, Send Messages in Threads, Embed Links, Read Message History, Change Nickname.
    /// </summary>
    public const ulong BotPermissions = 274945100800;

    private const string CallbackPath = "/install/callback";

    private static readonly TimeSpan _stateLifetime = TimeSpan.FromMinutes(15);

    public static void MapInstallEndpoints(this IEndpointRouteBuilder app)
    {
        var install = app.MapGroup("/install").RequireAuthorization();

        install.MapGet("/{guildId}", async (
            ulong guildId, HttpContext context, ServerListService servers, IDataProtectionProvider dataProtection,
            IGuildSource guilds, IOptions<BotOptions> bot, IOptions<DiscordOptions> discord) =>
        {
            var userGuilds = await servers.GetUserGuildsAsync(
                context.User, cancellationToken: context.RequestAborted);
            if (!bot.Value.AllowNewGuilds || !userGuilds.Succeeded
                || !userGuilds.Value.Any(guild => guild.Id == guildId && guild.CanManage))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (guilds.Find(guildId) is not null)
            {
                return Results.LocalRedirect($"{AuthenticationSetup.DashboardPath}/{guildId}");
            }

            var state = CreateProtector(dataProtection)
                .Protect($"{context.User.GetUserId()}:{guildId}", _stateLifetime);
            return Results.Redirect(QueryHelpers.AddQueryString(
                DiscordUserApi.AuthorizationEndpoint, new Dictionary<string, string?>
                {
                    ["client_id"] = discord.Value.ClientId.ToString(CultureInfo.InvariantCulture),
                    ["scope"] = "bot applications.commands",
                    ["permissions"] = BotPermissions.ToString(CultureInfo.InvariantCulture),
                    ["guild_id"] = guildId.ToString(CultureInfo.InvariantCulture),
                    ["disable_guild_select"] = "true",
                    // Discord only returns to the website if it can deliver a code, which is not needed here.
                    ["response_type"] = "code",
                    ["redirect_uri"] = bot.Value.PublicBaseUrl.TrimEnd('/') + CallbackPath,
                    ["state"] = state,
                }));
        });

        // The parameters do not prove that the bot was added. The next page waits for Discord's join event.
        install.MapGet("/callback", (string? state, HttpContext context, IDataProtectionProvider dataProtection) =>
            context.Request.Query.ContainsKey("error") || ReadGuildId(state, context, dataProtection) is not { } id
                ? Results.LocalRedirect(AuthenticationSetup.DashboardPath)
                : Results.LocalRedirect($"{AuthenticationSetup.DashboardPath}/added/{id}"));
    }

    private static ulong? ReadGuildId(string? state, HttpContext context, IDataProtectionProvider dataProtection)
    {
        try
        {
            var parts = CreateProtector(dataProtection).Unprotect(state ?? "").Split(':');
            return parts[0] == context.User.GetUserId()?.ToString(CultureInfo.InvariantCulture)
                ? ulong.Parse(parts[1], CultureInfo.InvariantCulture)
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static ITimeLimitedDataProtector CreateProtector(IDataProtectionProvider dataProtection) =>
        dataProtection.CreateProtector("DiscordBot.Install").ToTimeLimitedDataProtector();
}
