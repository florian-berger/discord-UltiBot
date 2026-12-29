using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Fetching;
using DiscordBot.Modules.Rss.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DiscordBot.Modules.Rss;

/// <summary>Posts new entries of RSS and Atom feeds.</summary>
public sealed class RssModule : IBotModule
{
    public const string Id = "rss";

    public ModuleDescriptor Descriptor { get; } = new(Id, MudBlazor.Icons.Material.Filled.RssFeed, typeof(Texts));

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RssOptions>().Bind(configuration.GetSection(RssOptions.SectionName));
        services.AddBotDbContext<RssDbContext>(RssDbContext.SchemaName);
        services.AddHttpClient(FeedHttp.ClientName)
            // The fetcher limits the time itself, including the content.
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(provider =>
                FeedHttp.CreateHandler(provider.GetRequiredService<IOptions<RssOptions>>().Value.AllowPrivateNetworks))
            // Addresses can contain private keys and must not appear in the log.
            .RemoveAllLoggers();
        services.AddSingleton<FeedFetcher>();
        services.AddSingleton<FeedStore>();
        services.AddScoped<FeedService>();
        services.AddScoped<FeedPoller>();
        services.AddHostedService<FeedPollJob>();
        services.AddScoped<IModuleLifecycle, RssLifecycle>();
        services.AddScoped<IModuleStatistics, RssStatistics>();
        services.AddScoped<ICleanupTask, RssCleanup>();
    }
}
