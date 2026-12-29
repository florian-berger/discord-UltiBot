using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiscordBot.Core.Guilds;

public sealed class GuildSettingsService(
    IDbContextFactory<CoreDbContext> contexts,
    IModuleAuthorizer authorizer,
    IAuditLog auditLog,
    IOptions<BotOptions> options) : IGuildSettings
{
    public async Task<GuildSettings> GetAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.Guilds
            .Where(guild => guild.GuildId == guildId)
            .Select(guild => new { guild.Language, guild.TimeZone })
            .SingleOrDefaultAsync(cancellationToken);

        // The stored values may be outdated, e.g. if a language was removed.
        return new GuildSettings(
            SupportedLanguages.Find(stored?.Language)
                ?? SupportedLanguages.Find(options.Value.DefaultLanguage)
                ?? SupportedLanguages.Fallback,
            stored is not null && TimeZoneInfo.TryFindSystemTimeZoneById(stored.TimeZone, out var timeZone)
                ? timeZone
                : TimeZoneInfo.FindSystemTimeZoneById(options.Value.DefaultTimeZone));
    }

    /// <param name="timeZone">IANA ID, such as Europe/Berlin.</param>
    public async Task<Result> UpdateAsync(
        Actor actor, string language, string timeZone, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        if (SupportedLanguages.Find(language) is null)
        {
            return new Error(ErrorCodes.InvalidLanguage);
        }

        if (!TimeZones.IsValid(timeZone))
        {
            return new Error(ErrorCodes.InvalidTimeZone);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.Guilds.FindAsync([actor.GuildId], cancellationToken) is not { LeftAt: null } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        if (guild.Language == language && guild.TimeZone == timeZone)
        {
            return Result.Success;
        }

        guild.Language = language;
        guild.TimeZone = timeZone;
        await context.SaveChangesAsync(cancellationToken);
        await auditLog.RecordAsync(actor, "settings.changed", new { language, timeZone }, cancellationToken);
        return Result.Success;
    }
}
