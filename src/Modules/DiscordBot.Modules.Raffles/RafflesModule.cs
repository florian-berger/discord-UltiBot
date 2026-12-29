using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Raffles.Data;
using DiscordBot.Modules.Raffles.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Modules.Raffles;

/// <summary>Members enter with a button, and the winners are drawn automatically.</summary>
public sealed class RafflesModule : IBotModule
{
    public const string Id = "raffles";

    public ModuleDescriptor Descriptor { get; } =
        new(Id, MudBlazor.Icons.Material.Filled.ConfirmationNumber, typeof(Texts));

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RafflesOptions>().Bind(configuration.GetSection(RafflesOptions.SectionName));
        services.AddBotDbContext<RafflesDbContext>(RafflesDbContext.SchemaName);
        services.AddSingleton<RaffleMessages>();
        services.AddSingleton<RafflePoster>();
        services.AddScoped<RaffleDrawer>();
        services.AddScoped<RaffleService>();
        services.AddScoped<RaffleEntryService>();
        services.AddScoped<RaffleScheduler>();
        services.AddHostedService<RaffleSchedulerJob>();
        services.AddHostedService<RaffleCounterJob>();
        services.AddScoped<IModuleLifecycle, RafflesLifecycle>();
        services.AddScoped<IModuleStatistics, RafflesStatistics>();
        services.AddScoped<ICleanupTask, RafflesCleanup>();
    }
}

public sealed class RafflesOptions
{
    public const string SectionName = "Raffles";

    public int MaxActivePerGuild { get; set; } = 25;

    /// <summary>Days until finished raffles are deleted. Messages in Discord stay.</summary>
    public int RetentionDays { get; set; } = 90;
}
