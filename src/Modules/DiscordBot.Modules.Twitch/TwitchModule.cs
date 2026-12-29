using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Twitch.Api;
using DiscordBot.Modules.Twitch.Data;
using DiscordBot.Modules.Twitch.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Modules.Twitch;

/// <summary>Posts a notification when a streamer goes live.</summary>
public sealed class TwitchModule : IBotModule
{
    public const string Id = "twitch";

    public ModuleDescriptor Descriptor { get; } = new(Id, MudBlazor.Icons.Material.Filled.LiveTv, typeof(Texts));

    public ModuleAvailability GetAvailability(IConfiguration configuration)
    {
        var section = configuration.GetSection(TwitchOptions.SectionName);
        return string.IsNullOrWhiteSpace(section[nameof(TwitchOptions.ClientId)])
            || string.IsNullOrWhiteSpace(section[nameof(TwitchOptions.ClientSecret)])
                ? ModuleAvailability.Unavailable("Unavailable")
                : ModuleAvailability.Available;
    }

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TwitchOptions>().Bind(configuration.GetSection(TwitchOptions.SectionName));
        services.AddBotDbContext<TwitchDbContext>(TwitchDbContext.SchemaName);
        services.AddHttpClient(TwitchHttp.ClientName)
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(15))
            // Every check would write several lines.
            .RemoveAllLoggers();
        services.AddSingleton<ITwitchApi, TwitchApi>();
        services.AddSingleton<TwitchStatus>();
        services.AddSingleton<TwitchMessages>();
        services.AddScoped<TwitchService>();
        services.AddScoped<TwitchPoller>();
        services.AddHostedService<TwitchPollJob>();
        services.AddScoped<IModuleLifecycle, TwitchLifecycle>();
        services.AddScoped<IModuleStatistics, TwitchStatistics>();
        services.AddScoped<ICleanupTask, TwitchCleanup>();
    }
}
