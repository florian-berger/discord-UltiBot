using Discord;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Gateway;

/// <summary>Writes the messages of Discord.Net to the application log.</summary>
public sealed class DiscordLog(ILoggerFactory loggers)
{
    private readonly ILogger _logger = loggers.CreateLogger("Discord");

    public Task WriteAsync(LogMessage message)
    {
        var level = message.Severity switch
        {
            LogSeverity.Critical => LogLevel.Critical,
            LogSeverity.Error => LogLevel.Error,
            LogSeverity.Warning => LogLevel.Warning,
            LogSeverity.Info => LogLevel.Information,
            LogSeverity.Verbose => LogLevel.Debug,
            _ => LogLevel.Trace,
        };
        _logger.Log(level, message.Exception, "{Source}: {Message}", message.Source, message.Message);
        return Task.CompletedTask;
    }
}
