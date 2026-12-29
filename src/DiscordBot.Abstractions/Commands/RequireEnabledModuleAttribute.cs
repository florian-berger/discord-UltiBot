using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Abstractions.Commands;

/// <summary>Finds the bot module that a Discord.Net command belongs to.</summary>
public interface ICommandModuleMap
{
    string? FindModuleId(ModuleInfo commandModule);
}

/// <summary>
/// Rejects interactions of disabled modules. Discord hides their commands, but old buttons remain. The error reason
/// is an error code.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class RequireEnabledModuleAttribute : PreconditionAttribute
{
    public override async Task<PreconditionResult> CheckRequirementsAsync(
        IInteractionContext context, ICommandInfo commandInfo, IServiceProvider services)
    {
        var moduleId = services.GetRequiredService<ICommandModuleMap>().FindModuleId(commandInfo.Module);
        if (moduleId is null || context.Interaction.GuildId is not { } guildId)
        {
            return PreconditionResult.FromError(ErrorCodes.ModuleNotFound);
        }

        return await services.GetRequiredService<IModuleStateService>().IsEnabledAsync(guildId, moduleId)
            ? PreconditionResult.FromSuccess()
            : PreconditionResult.FromError(ErrorCodes.ModuleDisabled);
    }
}
