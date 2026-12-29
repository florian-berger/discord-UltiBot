using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Core;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Modules;
using DiscordBot.Gateway.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Gateway;

public static class GatewayServiceCollectionExtensions
{
    public static IServiceCollection AddDiscordGateway(this IServiceCollection services)
    {
        services.AddSingleton(new DiscordSocketConfig
        {
            // No privileged intents, so nothing has to be turned on in the Discord Developer Portal.
            GatewayIntents = GatewayIntents.Guilds,
            LogLevel = LogSeverity.Info,
        });
        services.AddSingleton<DiscordSocketClient>();
        services.AddSingleton<CommandLocalizationManager>();
        services.AddSingleton(provider => new InteractionService(
            provider.GetRequiredService<DiscordSocketClient>(),
            new InteractionServiceConfig
            {
                LocalizationManager = provider.GetRequiredService<CommandLocalizationManager>(),
                // InteractionHandler creates the scope and already runs in the background.
                AutoServiceScopes = false,
                DefaultRunMode = RunMode.Sync,
                ThrowOnError = false,
            }));

        services.AddSingleton<DiscordLog>();
        services.AddSingleton<GatewayStatus>();
        services.AddSingleton<IGatewayStatus>(provider => provider.GetRequiredService<GatewayStatus>());
        services.AddSingleton<IGuildSource, DiscordGuildSource>();
        services.AddSingleton<IDiscordPublisher, DiscordPublisher>();
        services.AddSingleton<IGuildActions, GuildActions>();
        services.AddSingleton<IBotIdentity, BotIdentity>();
        services.AddSingleton<CommandOverview>();
        services.AddSingleton<CommandCatalog>();
        services.AddSingleton<ICommandModuleMap>(provider => provider.GetRequiredService<CommandCatalog>());
        services.AddSingleton<ICommandSender, CommandSender>();
        services.AddSingleton<ICommandRegistrar, CommandRegistrar>();
        services.AddSingleton<InteractionHandler>();
        services.AddHostedService<DiscordConnectionService>();
        services.AddHealthChecks()
            .AddCheck<DiscordHealthCheck>("discord", tags: [CoreServiceCollectionExtensions.ReadyTag]);
        return services;
    }
}
