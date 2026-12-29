using DiscordBot.Core;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Data;
using DiscordBot.Core.Modules;
using DiscordBot.Gateway;
using DiscordBot.Host;
using DiscordBot.Modules.Announcements;
using DiscordBot.Modules.Raffles;
using DiscordBot.Modules.Rss;
using DiscordBot.Modules.Twitch;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;

if (args.Contains(HealthProbe.Argument))
{
    return await HealthProbe.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

var configurationErrors = ConfigurationValidator.Validate(builder.Configuration);
if (configurationErrors.Count > 0)
{
    await Console.Error.WriteLineAsync(
        "The bot cannot start because of invalid configuration:" + Environment.NewLine
        + string.Join(Environment.NewLine, configurationErrors.Select(error => $"  - {error}")));
    return 1;
}

builder.Services.AddSerilog(logger => logger.ReadFrom.Configuration(builder.Configuration));
builder.Services.AddBotCore(builder.Configuration);
builder.Services.AddDiscordGateway();
builder.Services.AddWebsite();

builder.AddBotModule<RafflesModule>();
builder.AddBotModule<AnnouncementsModule>();
builder.AddBotModule<RssModule>();
builder.AddBotModule<TwitchModule>();

var app = builder.Build();

try
{
    await app.Services.GetRequiredService<DatabaseMigrator>().MigrateAsync();
}
catch (Exception exception)
{
    app.Logger.LogCritical(exception, "The database could not be prepared");
    await app.DisposeAsync();
    return 1;
}

app.UseWebsite();

// "Live" only means that the process responds. "Ready" also checks everything the app depends on.
app.MapHealthChecks(HealthProbe.LivePath, new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks(HealthProbe.ReadyPath, new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(CoreServiceCollectionExtensions.ReadyTag),
});

await app.RunAsync();
return Environment.ExitCode;
