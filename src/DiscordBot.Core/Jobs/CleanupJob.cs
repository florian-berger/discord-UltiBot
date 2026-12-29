using DiscordBot.Abstractions.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Jobs;

public sealed partial class CleanupJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger<CleanupJob> logger)
    : PeriodicJob(scopes, gateway, time, logger)
{
    private readonly ILogger _logger = logger;

    protected override TimeSpan Interval => TimeSpan.FromDays(1);

    protected override async Task RunAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        foreach (var task in services.GetServices<ICleanupTask>())
        {
            try
            {
                await task.RunAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One failing step must not prevent the others.
                LogFailed(exception, task.GetType().Name);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Cleanup step {Step} failed and will run again tomorrow")]
    private partial void LogFailed(Exception exception, string step);
}
