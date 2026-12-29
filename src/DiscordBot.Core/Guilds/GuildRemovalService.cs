using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Guilds;

/// <summary>Removes the bot from a guild on request of an admin.</summary>
public sealed partial class GuildRemovalService(
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IGuildActions actions,
    GuildMembershipService membership,
    IAuditLog auditLog,
    IServiceScopeFactory scopes,
    ILogger<GuildRemovalService> logger)
{
    /// <param name="typedName">Must equal the name of the guild, as protection against mistakes.</param>
    public async Task<Result> RemoveAsync(
        Actor actor, string typedName, bool deleteImmediately, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        if (guilds.FindGuild(actor.GuildId) is not { } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        if (!IsNameCorrect(guild.Name, typedName))
        {
            return new Error(ErrorCodes.GuildNameMismatch);
        }

        var left = await actions.LeaveAsync(actor.GuildId, cancellationToken);
        if (!left.Succeeded)
        {
            return left;
        }

        // The bot is gone now, so the rest must be completed even if the user closes the page.
        await membership.MarkAsRemovedAsync(actor.GuildId, deleteImmediately, CancellationToken.None);
        await auditLog.RecordAsync(actor, "bot.removed", cancellationToken: CancellationToken.None);

        if (deleteImmediately)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GuildDataEraser>()
                    .DeleteAsync(actor.GuildId, CancellationToken.None);
            }
            catch (Exception exception)
            {
                LogDeletionFailed(exception, actor.GuildId);
            }
        }

        return Result.Success;
    }

    public static bool IsNameCorrect(string guildName, string? typedName) =>
        string.Equals(guildName.Trim(), typedName?.Trim(), StringComparison.Ordinal);

    [LoggerMessage(LogLevel.Error, "Data of guild {GuildId} could not be deleted, the daily cleanup will repeat it")]
    private partial void LogDeletionFailed(Exception exception, ulong guildId);
}
