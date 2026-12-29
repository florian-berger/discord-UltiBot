using System.Globalization;
using System.Text.RegularExpressions;
using Discord;

namespace DiscordBot.Abstractions.Messaging;

/// <summary>
/// Mentions that notify roles. They have to be in the text of a message, because Discord notifies nobody about
/// mentions in an embed. The ID of @everyone equals the guild ID.
/// </summary>
public static partial class RoleMentions
{
    /// <summary>Keeps the mentions readable and well below Discord's limit for the message text.</summary>
    public const int MaxRoles = 10;

    private const string Everyone = "@everyone";

    /// <summary>
    /// Reads a text parameter of a slash command such as "@Members @Events". Discord's own role parameter only accepts
    /// one role.
    /// </summary>
    /// <returns>Null if the text contains anything other than role mentions.</returns>
    public static IReadOnlyList<ulong>? Parse(string? text, ulong guildId)
    {
        var roles = new List<ulong>();
        var rest = MentionPattern().Replace(text ?? "", match =>
        {
            if (match.Value == Everyone)
            {
                roles.Add(guildId);
                return "";
            }

            if (!ulong.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return match.Value;
            }

            roles.Add(id);
            return "";
        });
        return rest.All(character => char.IsWhiteSpace(character) || character == ',') ? [.. roles.Distinct()] : null;
    }

    /// <summary>Adds the mentions to the message and allows notifications for exactly these roles.</summary>
    public static OutgoingMessage WithRoleMentions(
        this OutgoingMessage message, ulong guildId, IReadOnlyCollection<ulong> roleIds)
    {
        if (roleIds.Count == 0)
        {
            return message;
        }

        var mentions = string.Join(' ', roleIds.Select(id => id == guildId ? Everyone : MentionUtils.MentionRole(id)));
        return message with
        {
            Text = string.IsNullOrEmpty(message.Text) ? mentions : $"{mentions}\n{message.Text}",
            Mentions = new AllowedMentions(
                roleIds.Contains(guildId) ? AllowedMentionTypes.Everyone : AllowedMentionTypes.None)
            {
                RoleIds = [.. roleIds.Where(id => id != guildId)],
            },
        };
    }

    [GeneratedRegex("<@&([0-9]+)>|@everyone")]
    private static partial Regex MentionPattern();
}
