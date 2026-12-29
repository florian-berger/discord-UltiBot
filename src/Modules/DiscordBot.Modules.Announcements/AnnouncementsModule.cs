using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Announcements.Data;
using DiscordBot.Modules.Announcements.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Modules.Announcements;

/// <summary>Lets users post embeds with a form, in their own name.</summary>
public sealed class AnnouncementsModule : IBotModule
{
    public const string Id = "announcements";

    public ModuleDescriptor Descriptor { get; } = new(Id, MudBlazor.Icons.Material.Filled.Campaign, typeof(Texts));

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AnnouncementsOptions>().Bind(configuration.GetSection(AnnouncementsOptions.SectionName));
        services.AddBotDbContext<AnnouncementsDbContext>(AnnouncementsDbContext.SchemaName);
        services.AddScoped<AnnouncementService>();
        services.AddScoped<IModuleLifecycle, AnnouncementsLifecycle>();
        services.AddScoped<IModuleStatistics, AnnouncementsStatistics>();
        services.AddScoped<ICleanupTask, AnnouncementsCleanup>();
    }
}

public sealed class AnnouncementsOptions
{
    public const string SectionName = "Announcements";

    /// <summary>Days until entries of the history are deleted. Messages in Discord stay.</summary>
    public int RetentionDays { get; set; } = 365;
}
