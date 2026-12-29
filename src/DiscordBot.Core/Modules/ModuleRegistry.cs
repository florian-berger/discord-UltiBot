using System.Reflection;
using DiscordBot.Abstractions.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DiscordBot.Core.Modules;

public sealed record RegisteredModule(IBotModule Module, ModuleAvailability Availability)
{
    public string Id => Module.Descriptor.Id;
    public Assembly Assembly => Module.GetType().Assembly;
}

/// <summary>All modules of this installation, including unavailable ones.</summary>
public sealed class ModuleRegistry(IEnumerable<RegisteredModule> modules)
{
    public IReadOnlyList<RegisteredModule> All { get; } = [.. modules];

    public RegisteredModule? Find(string moduleId) => All.FirstOrDefault(module => module.Id == moduleId);
}

public static class ModuleBuilderExtensions
{
    /// <summary>
    /// The only line needed to add a module. Its services are also registered while it is unavailable, so that its
    /// data can still be migrated and deleted.
    /// </summary>
    public static IHostApplicationBuilder AddBotModule<TModule>(this IHostApplicationBuilder builder)
        where TModule : IBotModule, new()
    {
        var module = new TModule();
        if (builder.Services.Any(service =>
                service.ImplementationInstance is RegisteredModule other && other.Id == module.Descriptor.Id))
        {
            throw new InvalidOperationException($"Two modules have the ID '{module.Descriptor.Id}'.");
        }

        builder.Services.AddSingleton(new RegisteredModule(module, module.GetAvailability(builder.Configuration)));
        module.ConfigureServices(builder.Services, builder.Configuration);
        return builder;
    }
}
