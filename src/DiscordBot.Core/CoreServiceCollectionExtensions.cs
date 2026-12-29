using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Data;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Jobs;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Core.Auditing;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Data;
using DiscordBot.Core.Guilds;
using DiscordBot.Core.Health;
using DiscordBot.Core.Jobs;
using DiscordBot.Core.Localization;
using DiscordBot.Core.Modules;
using DiscordBot.Core.Security;
using DiscordBot.Core.Statistics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DiscordBot.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>Health checks with this tag must pass before the app counts as ready.</summary>
    public const string ReadyTag = "ready";

    /// <summary>Must be called before the first module is added, so that its migrations run first.</summary>
    public static IServiceCollection AddBotCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DiscordOptions>().Bind(configuration.GetSection(DiscordOptions.SectionName));
        services.AddOptions<BotOptions>().Bind(configuration.GetSection(BotOptions.SectionName));

        // Without this, Npgsql looks for Kerberos libraries that the container image does not include
        // and prints a misleading error.
        var connectionString = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Default"))
        {
            GssEncryptionMode = GssEncryptionMode.Disable,
        };
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddBotDbContext<CoreDbContext>(CoreDbContext.SchemaName);
        services.AddSingleton<DatabaseMigrator>();
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));

        // Stored in the database, so that logins survive a new container.
        services.AddDataProtection().SetApplicationName("discord-bot").PersistKeysToDbContext<CoreDbContext>();
        services.AddOptions<KeyManagementOptions>().Configure<IOptions<BotOptions>>(
            (keys, bot) => keys.XmlEncryptor = new MasterKeyEncryptor(bot));

        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddSingleton<FormDrafts>();
        services.AddLocalization();
        services.AddSingleton<IErrorLocalizer, ErrorLocalizer>();

        services.AddSingleton<IGuildDirectory, GuildDirectory>();
        services.AddSingleton<IActorProvider, ActorProvider>();
        services.AddSingleton<IGuildMembers, GuildMembers>();
        services.AddSingleton<GuildSettingsService>();
        services.AddSingleton<IGuildSettings>(provider => provider.GetRequiredService<GuildSettingsService>());
        services.AddSingleton<BotProfileService>();
        services.AddSingleton<GuildAccessService>();
        services.AddSingleton<GuildRemovalService>();
        services.AddSingleton<GuildMembershipService>();
        services.AddSingleton<IAuditLog, AuditLog>();
        services.AddSingleton<AuditLogReader>();
        services.AddSingleton<ModuleTexts>();

        services.AddSingleton<ModuleRegistry>();
        services.AddSingleton<ModuleStateService>();
        services.AddSingleton<IModuleStateService>(provider => provider.GetRequiredService<ModuleStateService>());
        services.AddSingleton<IModuleAuthorizer, ModuleAuthorizer>();
        services.AddSingleton<RoleGrantService>();
        services.AddSingleton<ModuleActivityService>();

        services.AddSingleton<SuperUsers>();
        services.AddSingleton<GlobalStatisticsService>();

        services.AddScoped<ICleanupTask, AuditLogCleanup>();
        services.AddScoped<ICleanupTask, WebSessionCleanup>();
        services.AddScoped<ICleanupTask, DepartedGuildCleanup>();
        services.AddScoped<GuildDataEraser>();
        services.AddHostedService<CleanupJob>();

        return services;
    }
}
