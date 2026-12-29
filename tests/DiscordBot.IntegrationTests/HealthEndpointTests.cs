using System.Net;
using DiscordBot.Core.Health;
using DiscordBot.Host;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace DiscordBot.IntegrationTests;

public sealed class HealthEndpointTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task Is_live_but_not_ready_without_a_connection_to_Discord()
    {
        await using var bot = await TestBot.StartAsync(database);
        using var client = bot.CreateClient();
        var token = TestContext.Current.CancellationToken;

        using var live = await client.GetAsync(HealthProbe.LivePath, token);
        using var ready = await client.GetAsync(HealthProbe.ReadyPath, token);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }

    [Fact]
    public async Task The_database_check_notices_an_unreachable_database()
    {
        Assert.Equal(HealthStatus.Healthy, await CheckAsync(await database.CreateDatabaseAsync()));
        Assert.Equal(HealthStatus.Unhealthy, await CheckAsync("Host=127.0.0.1;Port=1;Username=bot;Password=pw;Timeout=2"));
    }

    private static async Task<HealthStatus> CheckAsync(string connectionString)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        var check = new DatabaseHealthCheck(source);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration("database", check, HealthStatus.Unhealthy, null),
        };
        return (await check.CheckHealthAsync(context, TestContext.Current.CancellationToken)).Status;
    }
}
