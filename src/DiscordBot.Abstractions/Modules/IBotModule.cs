using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Abstractions.Modules;

public interface IBotModule
{
    ModuleDescriptor Descriptor { get; }

    void ConfigureServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>Whether the module can be used in this installation, e.g. whether credentials are configured.</summary>
    ModuleAvailability GetAvailability(IConfiguration configuration) => ModuleAvailability.Available;
}

/// <param name="Id">Stable ID, used in the database and in URLs.</param>
/// <param name="Icon">MudBlazor icon.</param>
/// <param name="Texts">
/// Marker class of the module's texts. They contain <see cref="NameKey"/> and <see cref="DescriptionKey"/>.
/// </param>
public sealed record ModuleDescriptor(string Id, string Icon, Type Texts)
{
    public const string NameKey = "Module.Name";
    public const string DescriptionKey = "Module.Description";
}

/// <param name="ReasonKey">Key in the module's texts that explains why it is unavailable.</param>
public sealed record ModuleAvailability(bool IsAvailable, string? ReasonKey)
{
    public static ModuleAvailability Available { get; } = new(true, null);

    public static ModuleAvailability Unavailable(string reasonKey) => new(false, reasonKey);
}
