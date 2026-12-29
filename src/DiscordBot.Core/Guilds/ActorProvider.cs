using Discord;
using DiscordBot.Abstractions.Guilds;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Guilds;

public sealed partial class ActorProvider(
    IGuildSource source, IMemoryCache cache, TimeProvider time, ILogger<ActorProvider> logger) : IActorProvider
{
    public static readonly TimeSpan MemberCacheDuration = TimeSpan.FromSeconds(60);

    public async Task<Actor?> GetForWebAsync(
        ulong guildId, ulong userId, CancellationToken cancellationToken = default)
    {
        if (source.Find(guildId) is not { } guild)
        {
            return null;
        }

        var key = (typeof(ActorProvider), guildId, userId);
        if (!cache.TryGetValue(key, out CachedMember? cached) || cached!.ExpiresAt <= time.GetUtcNow())
        {
            try
            {
                var fetched = await source.FetchMemberAsync(guildId, userId, cancellationToken);
                cached = new CachedMember(fetched, time.GetUtcNow() + MemberCacheDuration);
            }
            catch (Exception exception) when (exception is not OperationCanceledException
                                              || !cancellationToken.IsCancellationRequested)
            {
                // Without a current answer from Discord, access is denied.
                LogFetchFailed(exception, guildId);
                return null;
            }

            cache.Set(key, cached, MemberCacheDuration);
        }

        return cached.Member is { } member ? Create(guild, member, ActorSource.Web) : null;
    }

    public Actor? FromInteraction(GuildMember member) =>
        source.Find(member.GuildId) is { } guild ? Create(guild, member, ActorSource.SlashCommand) : null;

    private Actor Create(GuildSnapshot guild, GuildMember member, ActorSource actorSource)
    {
        var permissions = PermissionCalculator.ForGuild(guild, member.UserId, member.RoleIds);
        return new Actor(
            member.UserId,
            guild.Id,
            member.DisplayName,
            member.AvatarUrl,
            permissions.HasFlag(GuildPermission.Administrator) || permissions.HasFlag(GuildPermission.ManageGuild),
            member.RoleIds,
            actorSource,
            member.TimedOutUntil > time.GetUtcNow());
    }

    private sealed record CachedMember(GuildMember? Member, DateTimeOffset ExpiresAt);

    [LoggerMessage(LogLevel.Warning, "A member of guild {GuildId} could not be fetched, access is denied")]
    private partial void LogFetchFailed(Exception exception, ulong guildId);
}
