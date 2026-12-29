using System.Collections;
using System.Globalization;
using System.Resources;
using System.Security.Cryptography;
using System.Text;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Gateway.Commands;

/// <summary>Finds the commands of all available modules and remembers which module they belong to.</summary>
public sealed class CommandCatalog(InteractionService interactions, ModuleRegistry registry, IServiceScopeFactory scopes)
    : ICommandModuleMap
{
    private readonly Dictionary<ModuleInfo, string> _moduleIds = [];

    public async Task LoadAsync()
    {
        await using var scope = scopes.CreateAsyncScope();
        foreach (var module in registry.All.Where(module => module.Availability.IsAvailable))
        {
            foreach (var info in await interactions.AddModulesAsync(module.Assembly, scope.ServiceProvider))
            {
                _moduleIds[info] = module.Id;
            }
        }
    }

    public string? FindModuleId(ModuleInfo commandModule)
    {
        for (var info = commandModule; info is not null; info = info.Parent)
        {
            if (_moduleIds.TryGetValue(info, out var id))
            {
                return id;
            }
        }

        return null;
    }

    public ModuleInfo[] GetCommandModules(IReadOnlySet<string> moduleIds) =>
        [.. _moduleIds.Where(entry => entry.Key.Parent is null && moduleIds.Contains(entry.Value)).Select(entry => entry.Key)];

    /// <summary>
    /// Changes whenever the code or the translated descriptions of these modules change. May also change without a
    /// visible difference, which only causes an unnecessary registration.
    /// </summary>
    public string ComputeHash(IReadOnlySet<string> moduleIds)
    {
        var content = new StringBuilder();
        content.Append(typeof(InteractionService).Assembly.GetName().Version);
        foreach (var module in registry.All.Where(module => moduleIds.Contains(module.Id)).OrderBy(module => module.Id))
        {
            content.Append('\n').Append(module.Id).Append(module.Assembly.ManifestModule.ModuleVersionId);
            if (CommandLocalizationManager.FindResources(module.Assembly) is { } resources)
            {
                AppendTexts(content, resources);
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
    }

    private static void AppendTexts(StringBuilder content, ResourceManager resources)
    {
        var keys = resources.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .Order(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            content.Append('\n').Append(key);
            foreach (var language in SupportedLanguages.All)
            {
                content.Append('\t').Append(language.Code).Append('=')
                    .Append(resources.GetString(key, language.Culture));
            }
        }
    }
}
