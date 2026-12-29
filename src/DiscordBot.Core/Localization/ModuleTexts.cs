using DiscordBot.Abstractions.Modules;
using DiscordBot.Core.Modules;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Core.Localization;

/// <summary>Texts that modules provide about themselves, in the current UI language.</summary>
public sealed class ModuleTexts(IStringLocalizerFactory factory, ModuleRegistry registry)
{
    public string Name(RegisteredModule module) => For(module)[ModuleDescriptor.NameKey].Value;

    /// <summary>The ID itself for modules that no longer exist, e.g. in old audit log entries.</summary>
    public string Name(string moduleId) => registry.Find(moduleId) is { } module ? Name(module) : moduleId;

    public string Description(RegisteredModule module) => For(module)[ModuleDescriptor.DescriptionKey].Value;

    public string? UnavailableReason(RegisteredModule module) =>
        module.Availability.ReasonKey is { } key ? For(module)[key].Value : null;

    /// <summary>Looks for a text in all modules, e.g. for an audit log action.</summary>
    public string? Find(string key) =>
        registry.All.Select(module => For(module)[key]).FirstOrDefault(text => !text.ResourceNotFound)?.Value;

    private IStringLocalizer For(RegisteredModule module) => factory.Create(module.Module.Descriptor.Texts);
}
