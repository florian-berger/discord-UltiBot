namespace DiscordBot.Abstractions.Modules;

/// <summary>Optional hooks for modules that store data. Register as scoped service.</summary>
public interface IModuleLifecycle
{
    string ModuleId { get; }

    /// <summary>Called before the module becomes active in the guild.</summary>
    Task OnEnabledAsync(ulong guildId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Called after the module has been turned off.</summary>
    Task OnDisabledAsync(ulong guildId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// What stops when the module is turned off, as a short text in the current UI language such as "3 feeds". Null if
    /// nothing is active.
    /// </summary>
    Task<string?> DescribeActivityAsync(ulong guildId, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    /// <summary>Deletes everything stored for the guild. Must be repeatable.</summary>
    Task DeleteGuildDataAsync(ulong guildId, CancellationToken cancellationToken);
}
