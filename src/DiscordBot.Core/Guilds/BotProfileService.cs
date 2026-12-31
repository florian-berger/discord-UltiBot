using Discord;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Core.Guilds;

public sealed record BotProfile(string? Nickname, bool CanChangeNickname, string? AboutMe);

/// <summary>Display name and "About me" text of the bot in one guild.</summary>
public sealed class BotProfileService(
    IDbContextFactory<CoreDbContext> contexts,
    IGuildSource source,
    IGuildActions actions,
    IModuleAuthorizer authorizer,
    IAuditLog auditLog)
{
    public const int MaxNicknameLength = 32;

    /// <summary>Discord does not document a limit for this field. This is the limit of user profiles.</summary>
    public const int MaxAboutMeLength = 190;

    public async Task<Result<BotProfile>> GetAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        if (source.Find(actor.GuildId) is not { } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var aboutMe = await context.Guilds
            .Where(known => known.GuildId == actor.GuildId)
            .Select(known => known.BotAboutMe)
            .SingleOrDefaultAsync(cancellationToken);
        return new BotProfile(guild.BotNickname, CanChangeNickname(guild), aboutMe);
    }

    /// <summary>The name is not stored, because Discord is the only source.</summary>
    public async Task<Result> SetNicknameAsync(
        Actor actor, string? nickname, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        if (source.Find(actor.GuildId) is not { } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        nickname = Normalize(nickname);
        if (nickname == guild.BotNickname)
        {
            return Result.Success;
        }

        if (nickname?.Length > MaxNicknameLength)
        {
            return new Error(ErrorCodes.TextTooLong, MaxNicknameLength);
        }

        if (!CanChangeNickname(guild))
        {
            return new Error(ErrorCodes.BotCannotChangeNickname);
        }

        var result = await actions.SetNicknameAsync(actor.GuildId, nickname, cancellationToken);
        if (result.Succeeded)
        {
            await auditLog.RecordAsync(actor, "bot.name_changed", new { name = nickname }, cancellationToken);
        }

        return ForProfile(result);
    }

    public async Task<Result> SetAboutMeAsync(
        Actor actor, string? aboutMe, CancellationToken cancellationToken = default)
    {
        var authorization = authorizer.AuthorizeAdmin(actor);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        aboutMe = Normalize(aboutMe?.ReplaceLineEndings("\n"));
        if (aboutMe?.Length > MaxAboutMeLength)
        {
            return new Error(ErrorCodes.TextTooLong, MaxAboutMeLength);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.Guilds.FindAsync([actor.GuildId], cancellationToken) is not { LeftAt: null } guild)
        {
            return new Error(ErrorCodes.GuildNotFound);
        }

        if (guild.BotAboutMe == aboutMe)
        {
            return Result.Success;
        }

        // Discord offers no way to read this text, so it is only saved if Discord has accepted it.
        var result = await actions.SetAboutMeAsync(actor.GuildId, aboutMe, cancellationToken);
        if (!result.Succeeded)
        {
            return ForProfile(result);
        }

        guild.BotAboutMe = aboutMe;
        await context.SaveChangesAsync(cancellationToken);
        await auditLog.RecordAsync(actor, "bot.about_me_changed", new { text = aboutMe }, cancellationToken);
        return Result.Success;
    }

    /// <summary>Discord forgets the text when the bot is removed, so it is sent again after the bot has returned.</summary>
    public async Task RestoreAsync(ulong guildId, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var aboutMe = await context.Guilds
            .Where(guild => guild.GuildId == guildId)
            .Select(guild => guild.BotAboutMe)
            .SingleOrDefaultAsync(cancellationToken);
        if (aboutMe is not null)
        {
            await actions.SetAboutMeAsync(guildId, aboutMe, cancellationToken);
        }
    }

    private static bool CanChangeNickname(GuildSnapshot guild) =>
        PermissionCalculator.ForGuild(guild, guild.BotUserId, guild.BotRoleIds).HasFlag(GuildPermission.ChangeNickname);

    private static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // The general text for rejected content talks about messages.
    private static Result ForProfile(Result result) =>
        result.Error?.Code == ErrorCodes.DiscordRejected ? new Error(ErrorCodes.ProfileRejected) : result;
}
