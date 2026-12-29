namespace DiscordBot.Abstractions.Guilds;

public enum ActorSource
{
    Web,
    SlashCommand,
}

/// <summary>Who is acting in which guild. Built for every action, never stored.</summary>
/// <param name="IsTimedOut">Members in timeout cannot write in Discord, so they cannot post through the bot either.</param>
public sealed record Actor(
    ulong UserId,
    ulong GuildId,
    string DisplayName,
    string AvatarUrl,
    bool IsGuildAdmin,
    IReadOnlySet<ulong> RoleIds,
    ActorSource Source,
    bool IsTimedOut = false);
