using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.Caching.Memory;

namespace DiscordBot.Abstractions.Commands;

/// <summary>
/// Remembers what a user has entered in a Discord form, so that "Edit again" can reopen it after an error. Only kept
/// in memory and only for a short time.
/// </summary>
public sealed class FormDrafts(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public static Error Expired { get; } = new(ErrorCodes.FormExpired);

    /// <summary>For the custom IDs of a new form and of its "Edit again" button.</summary>
    public static string CreateId() => Guid.NewGuid().ToString("N");

    /// <param name="lifetime">Longer than usual if the draft also holds what is needed while the form is open.</param>
    public void Save<T>(ulong userId, string id, T input, TimeSpan? lifetime = null)
        where T : class => cache.Set(Key<T>(userId, id), input, lifetime ?? Lifetime);

    /// <summary>Null if the draft has expired or belongs to another user.</summary>
    public T? Find<T>(ulong userId, string id)
        where T : class => cache.Get<T>(Key<T>(userId, id));

    public void Remove<T>(ulong userId, string id)
        where T : class => cache.Remove(Key<T>(userId, id));

    private static (Type, ulong, string) Key<T>(ulong userId, string id) => (typeof(T), userId, id);
}
