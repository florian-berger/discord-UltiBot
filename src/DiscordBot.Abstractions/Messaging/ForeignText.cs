using System.Text.RegularExpressions;

namespace DiscordBot.Abstractions.Messaging;

/// <summary>For texts from outside, such as titles of feed entries and streams.</summary>
public static partial class ForeignText
{
    /// <summary>Shows the text literally, so that it cannot contain formatting, disguised links or mentions.</summary>
    public static string Escape(string text, int maxLength)
    {
        for (var length = maxLength; ;)
        {
            var escaped = Special().Replace(
                Truncate(text, length), match => match.Length == 1 ? $"\\{match.Value}" : match.Value);
            if (escaped.Length <= maxLength)
            {
                return escaped;
            }

            // Every removed character shortens the result by at most two.
            length -= (escaped.Length - maxLength + 1) / 2;
            if (length < 2)
            {
                return "…";
            }
        }
    }

    public static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Never cut an emoji into halves.
        var end = maxLength - 1;
        if (char.IsHighSurrogate(text[end - 1]))
        {
            end--;
        }

        return $"{text[..end].TrimEnd()}…";
    }

    // Addresses stay as they are, otherwise Discord would not recognize them as links.
    [GeneratedRegex(@"https?://[^\s<>\[\]()*|`\\]+|[\\*_~`|<>\[\]#]")]
    private static partial Regex Special();
}
