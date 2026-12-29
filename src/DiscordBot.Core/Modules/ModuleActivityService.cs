using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Modules;

/// <summary>Tells admins what stops when they turn off a module or remove the bot.</summary>
public sealed partial class ModuleActivityService(
    IModuleAuthorizer authorizer,
    IModuleStateService states,
    IServiceScopeFactory scopes,
    ILogger<ModuleActivityService> logger)
{
    /// <summary>
    /// Module IDs with a description in the current UI language, such as "3 feeds". Only contains enabled modules in
    /// which something is active. Empty for users who are not admins.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> GetAsync(
        Actor actor, CancellationToken cancellationToken = default)
    {
        var activities = new Dictionary<string, string>();
        if (!authorizer.AuthorizeAdmin(actor).Succeeded)
        {
            return activities;
        }

        await using var scope = scopes.CreateAsyncScope();
        foreach (var hook in scope.ServiceProvider.GetServices<IModuleLifecycle>())
        {
            try
            {
                if (await states.IsEnabledAsync(actor.GuildId, hook.ModuleId, cancellationToken)
                    && await hook.DescribeActivityAsync(actor.GuildId, cancellationToken) is { } activity)
                {
                    activities[hook.ModuleId] = activity;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A broken module must still be possible to turn off.
                LogFailed(exception, hook.ModuleId);
            }
        }

        return activities;
    }

    [LoggerMessage(LogLevel.Error, "Module {ModuleId} could not describe what is active")]
    private partial void LogFailed(Exception exception, string moduleId);
}
