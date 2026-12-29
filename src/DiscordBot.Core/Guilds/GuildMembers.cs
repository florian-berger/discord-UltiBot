using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Core.Guilds;

public sealed partial class GuildMembers(IGuildSource source, ILogger<GuildMembers> logger) : IGuildMembers
{
    public async Task<Result<IReadOnlyList<GuildMember>>> TakeMembersAsync(
        ulong guildId, IEnumerable<ulong> userIds, int count, CancellationToken cancellationToken = default)
    {
        var members = new List<GuildMember>();
        try
        {
            foreach (var userId in userIds)
            {
                if (members.Count >= count)
                {
                    break;
                }

                if (await source.FetchMemberAsync(guildId, userId, cancellationToken) is { } member)
                {
                    members.Add(member);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException
                                          || !cancellationToken.IsCancellationRequested)
        {
            LogFetchFailed(exception, guildId);
            return new Error(ErrorCodes.DiscordUnavailable);
        }

        return members;
    }

    [LoggerMessage(LogLevel.Warning, "Members of guild {GuildId} could not be fetched")]
    private partial void LogFetchFailed(Exception exception, ulong guildId);
}
