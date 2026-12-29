using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Results;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;

namespace DiscordBot.Web.Shared;

/// <summary>Runs actions of dashboard pages with a fresh actor and shows their result in the same way everywhere.</summary>
public sealed partial class DashboardActions(
    CurrentActor currentActor, IErrorLocalizer errors, ISnackbar snackbar, NavigationManager navigation,
    ILogger<DashboardActions> logger)
{
    /// <param name="success">Message shown if everything worked.</param>
    /// <param name="onError">Shows the error instead of the usual message, e.g. inside a dialog.</param>
    /// <returns>True if the action has succeeded.</returns>
    public async Task<bool> RunAsync(
        ulong guildId, Func<Actor, Task<Result>> action, string? success = null, Action<Error>? onError = null)
    {
        Result result;
        try
        {
            result = await currentActor.GetAsync(guildId) is { } actor
                ? await action(actor)
                : new Error(ErrorCodes.AccessDenied);
        }
        catch (Exception exception)
        {
            LogFailed(exception, guildId);
            result = new Error(ErrorCodes.Unexpected);
        }

        if (result.Succeeded)
        {
            if (success is not null)
            {
                snackbar.Add(success, Severity.Success);
            }

            return true;
        }

        (onError ?? ShowError)(result.Error);
        if (result.Error.Code is ErrorCodes.AccessDenied or ErrorCodes.GuildNotFound)
        {
            navigation.NavigateTo("/dashboard");
        }

        return false;
    }

    public void ShowError(Error error) => snackbar.Add(errors.Localize(error), Severity.Error);

    [LoggerMessage(LogLevel.Error, "An action in guild {GuildId} failed")]
    private partial void LogFailed(Exception exception, ulong guildId);
}

public static class WebSharedServiceCollectionExtensions
{
    public static IServiceCollection AddWebShared(this IServiceCollection services) =>
        services.AddScoped<CurrentActor>().AddScoped<DashboardActions>();
}
