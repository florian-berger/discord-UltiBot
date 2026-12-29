using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Abstractions.Jobs;

/// <summary>Tells background jobs when the bot is connected and knows its guilds.</summary>
public interface IGatewayStatus
{
    bool IsConnected { get; }

    Task WaitUntilReadyAsync(CancellationToken cancellationToken);
}

/// <summary>A step of the daily cleanup. Register as scoped service.</summary>
public interface ICleanupTask
{
    Task RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Runs once after the bot is ready and then in fixed intervals, never twice at the same time. Each run gets its own
/// service scope. Errors are logged and do not end the job.
/// </summary>
public abstract class PeriodicJob(
    IServiceScopeFactory scopes, IGatewayStatus gateway, TimeProvider time, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }

    protected abstract Task RunAsync(IServiceProvider services, CancellationToken cancellationToken);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gateway.WaitUntilReadyAsync(stoppingToken);

        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException
                                              || !stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Job {Job} failed and will run again in {Interval}", GetType().Name, Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
