namespace DiscordBot.Host;

/// <summary>
/// Lets the container check itself (<c>--healthcheck</c>), because its image contains neither a shell nor curl.
/// </summary>
public static class HealthProbe
{
    public const string Argument = "--healthcheck";
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    public static async Task<int> RunAsync()
    {
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0];
        if (string.IsNullOrWhiteSpace(port))
        {
            port = "8080";
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var response = await client.GetAsync($"http://127.0.0.1:{port}{LivePath}");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            await Console.Error.WriteLineAsync($"Health check failed: {exception.Message}");
            return 1;
        }
    }
}
