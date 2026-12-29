namespace DiscordBot.Abstractions.Modules;

/// <param name="Label">In the current UI language.</param>
/// <param name="Value">Only a number, so that nothing about a single server can be revealed.</param>
public sealed record ModuleStatistic(string Label, long Value);

/// <summary>
/// Optional numbers of a module for the admin dashboard, across all servers. Register as scoped service.
/// </summary>
public interface IModuleStatistics
{
    string ModuleId { get; }

    Task<IReadOnlyList<ModuleStatistic>> GetStatisticsAsync(CancellationToken cancellationToken);
}
