using System.Globalization;
using Discord.Interactions;
using DiscordBot.Abstractions.Localization;

namespace DiscordBot.Gateway.Commands;

/// <param name="Usage">For example <c>/raffle end &lt;raffle&gt; [reason]</c>.</param>
public sealed record CommandHelp(string Usage, string Description);

/// <summary>Describes the slash commands for the documentation, from the same source as their registration.</summary>
public sealed class CommandOverview(CommandCatalog catalog, CommandLocalizationManager localization)
{
    /// <summary>The descriptions are in the current UI language.</summary>
    public IReadOnlyList<CommandHelp> GetCommands(string moduleId) =>
        [.. catalog.GetCommandModules(new HashSet<string> { moduleId })
            .SelectMany(GetAllCommands)
            .Select(Describe)
            .OrderBy(command => command.Usage, StringComparer.Ordinal)];

    private static IEnumerable<SlashCommandInfo> GetAllCommands(ModuleInfo module) =>
        module.SlashCommands.Concat(module.SubModules.SelectMany(GetAllCommands));

    private CommandHelp Describe(SlashCommandInfo command)
    {
        var path = new List<string> { command.Name };
        for (var module = command.Module; module is not null; module = module.Parent)
        {
            if (module.SlashGroupName is { } group)
            {
                path.Insert(0, group);
            }
        }

        var parameters = command.FlattenedParameters
            .Select(parameter => parameter.IsRequired ? $" <{parameter.Name}>" : $" [{parameter.Name}]");
        var locale = (SupportedLanguages.Find(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            ?? SupportedLanguages.Fallback).DiscordLocales[0];
        var descriptions = localization.GetAllDescriptions(path, LocalizationTarget.Command);
        return new CommandHelp(
            $"/{string.Join(' ', path)}{string.Concat(parameters)}",
            descriptions.TryGetValue(locale, out var description) ? description : command.Description);
    }
}
