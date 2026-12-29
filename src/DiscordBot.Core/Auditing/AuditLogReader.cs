using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Auditing;

public sealed record AuditLogFilter(string? Action = null, ulong? UserId = null);

public sealed record AuditLogPage(IReadOnlyList<AuditLogEntry> Entries, int PageCount);

/// <param name="Users">Name last used in this guild, by user ID.</param>
public sealed record AuditLogChoices(IReadOnlyList<string> Actions, IReadOnlyDictionary<ulong, string> Users);

public sealed class AuditLogReader(IDbContextFactory<CoreDbContext> contexts, IModuleAuthorizer authorizer)
{
    public const int PageSize = 25;

    /// <param name="page">Starts at 1.</param>
    public async Task<Result<AuditLogPage>> GetPageAsync(
        Actor actor, AuditLogFilter filter, int page, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var entries = context.AuditLog.AsNoTracking().Where(entry => entry.GuildId == actor.GuildId);
        if (filter.Action is { } action)
        {
            entries = entries.Where(entry => entry.Action == action);
        }

        if (filter.UserId is { } userId)
        {
            entries = entries.Where(entry => entry.UserId == userId);
        }

        var count = await entries.CountAsync(cancellationToken);
        var items = await entries
            .OrderByDescending(entry => entry.CreatedAt).ThenByDescending(entry => entry.Id)
            .Skip((Math.Max(page, 1) - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        return new AuditLogPage(items, (count + PageSize - 1) / PageSize);
    }

    /// <summary>What can be selected in the filters.</summary>
    public async Task<Result<AuditLogChoices>> GetChoicesAsync(
        Actor actor, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var entries = context.AuditLog.Where(entry => entry.GuildId == actor.GuildId);
        var actions = await entries.Select(entry => entry.Action).Distinct().ToListAsync(cancellationToken);
        var users = await entries
            .GroupBy(entry => entry.UserId)
            .Select(group => new
            {
                UserId = group.Key,
                Name = group.OrderByDescending(entry => entry.Id).Select(entry => entry.UserName).First(),
            })
            .ToDictionaryAsync(user => user.UserId, user => user.Name, cancellationToken);
        return new AuditLogChoices(actions, users);
    }
}
