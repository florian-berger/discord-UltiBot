using Discord;
using Discord.WebSocket;
using DiscordBot.Abstractions.Jobs;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace DiscordBot.Gateway;

public sealed class GatewayStatus(DiscordSocketClient client) : IGatewayStatus
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsConnected => _ready.Task.IsCompleted && client.ConnectionState == ConnectionState.Connected;

    public Task WaitUntilReadyAsync(CancellationToken cancellationToken) => _ready.Task.WaitAsync(cancellationToken);

    internal void SetReady() => _ready.TrySetResult();
}

public sealed class DiscordHealthCheck(IGatewayStatus status) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.IsConnected
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, "Not connected to Discord"));
}
