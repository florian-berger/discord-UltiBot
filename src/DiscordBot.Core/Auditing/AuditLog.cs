using System.Text.Json;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Auditing;

public sealed class AuditLog(IDbContextFactory<CoreDbContext> contexts, TimeProvider time) : IAuditLog
{
    public async Task RecordAsync(
        Actor actor, string action, object? details = null, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.AuditLog.Add(new AuditLogEntry
        {
            GuildId = actor.GuildId,
            UserId = actor.UserId,
            UserName = actor.DisplayName,
            Source = actor.Source,
            Action = action,
            Details = details is null ? null : JsonSerializer.Serialize(details, JsonSerializerOptions.Web),
            CreatedAt = time.GetUtcNow(),
        });
        await context.SaveChangesAsync(cancellationToken);
    }
}
