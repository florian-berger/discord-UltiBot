using System.Reflection;
using DiscordBot.Abstractions.Modules;

namespace DiscordBot.UnitTests;

internal static class ProjectAssemblies
{
    public static IReadOnlyList<Assembly> All { get; } =
        [.. Directory.GetFiles(AppContext.BaseDirectory, "DiscordBot.*.dll")
            .Where(file => !Path.GetFileName(file).Contains("Tests", StringComparison.Ordinal))
            .Select(Assembly.LoadFrom)];

    public static IReadOnlyList<Assembly> Modules { get; } =
        [.. All.Where(assembly => assembly.GetName().Name!.StartsWith("DiscordBot.Modules.", StringComparison.Ordinal))];

    public static IReadOnlyList<IBotModule> CreateModules() =>
        [.. Modules.Select(assembly => (IBotModule)Activator.CreateInstance(
            assembly.GetExportedTypes().Single(type => type.IsAssignableTo(typeof(IBotModule))))!)];
}
