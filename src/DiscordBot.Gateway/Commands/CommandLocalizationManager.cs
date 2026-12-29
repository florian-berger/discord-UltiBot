using System.Reflection;
using System.Resources;
using Discord.Interactions;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Modules;

namespace DiscordBot.Gateway.Commands;

/// <summary>
/// Reads command descriptions from the <c>Resources/Commands.resx</c> files of all modules. Names are not
/// translated, so that instructions such as "/raffle create" work for everyone in a server.
/// </summary>
public sealed class CommandLocalizationManager : ILocalizationManager
{
    private readonly IReadOnlyList<ResourceManager> _resources;

    public CommandLocalizationManager(ModuleRegistry registry) =>
        _resources = [.. registry.All.Select(module => FindResources(module.Assembly)).OfType<ResourceManager>()];

    public static ResourceManager? FindResources(Assembly assembly)
    {
        var baseName = $"{assembly.GetName().Name}.Resources.Commands";
        return assembly.GetManifestResourceNames().Contains($"{baseName}.resources")
            ? new ResourceManager(baseName, assembly)
            : null;
    }

    public IDictionary<string, string> GetAllNames(IList<string> key, LocalizationTarget destinationType) =>
        new Dictionary<string, string>();

    public IDictionary<string, string> GetAllDescriptions(IList<string> key, LocalizationTarget destinationType)
    {
        var descriptions = new Dictionary<string, string>();
        foreach (var language in SupportedLanguages.All)
        {
            var text = _resources
                .Select(resources => resources.GetString($"{string.Join('.', key)}.description", language.Culture))
                .FirstOrDefault(found => found is not null);
            if (text is null)
            {
                continue;
            }

            // Every locale is set explicitly, otherwise Discord may choose an unexpected fallback.
            foreach (var locale in language.DiscordLocales)
            {
                descriptions[locale] = text;
            }
        }

        return descriptions;
    }
}
