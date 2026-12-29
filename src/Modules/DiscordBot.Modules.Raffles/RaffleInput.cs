using System.Globalization;
using System.Text.RegularExpressions;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Modules.Raffles;

/// <summary>What a user has entered, on the website or in Discord. Not checked yet.</summary>
/// <param name="End">A duration such as "3d 12h" or a date such as "2027-01-31 20:00".</param>
public sealed record RaffleInput(
    string? Name = null, string? Description = null, string? Winners = null, string? End = null, string? ImageUrl = null)
{
    public const int MaxNameLength = 256;

    /// <summary>The most a form in Discord accepts.</summary>
    public const int MaxDescriptionLength = 4000;

    public const int MaxWinners = 50;

    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(366);

    /// <param name="zone">Time zone of a date in <see cref="End"/>.</param>
    public Result<RaffleContent> Validate(DateTimeOffset now, TimeZoneInfo zone)
    {
        var name = Name?.Trim() ?? "";
        // Browsers send Windows line breaks.
        var description = Description?.ReplaceLineEndings("\n").Trim() ?? "";
        var image = string.IsNullOrWhiteSpace(ImageUrl) ? null : ImageUrl.Trim();

        if (name.Length == 0)
        {
            return new Error(RaffleErrors.NameMissing);
        }

        if (name.Length > MaxNameLength)
        {
            return new Error(RaffleErrors.NameTooLong, MaxNameLength);
        }

        if (description.Length == 0)
        {
            return new Error(RaffleErrors.DescriptionMissing);
        }

        if (description.Length > MaxDescriptionLength)
        {
            return new Error(RaffleErrors.DescriptionTooLong, MaxDescriptionLength);
        }

        if (!int.TryParse(Winners?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var winners)
            || winners is < 1 or > MaxWinners)
        {
            return new Error(RaffleErrors.InvalidWinnerCount, MaxWinners);
        }

        if (RaffleEnd.Parse(End, now, zone) is not { } end)
        {
            return new Error(RaffleErrors.InvalidEnd);
        }

        if (end < now + MinDuration || end > now + MaxDuration)
        {
            return new Error(RaffleErrors.EndOutOfRange);
        }

        if (image is not null && !ImageUrls.IsValid(image))
        {
            return new Error(RaffleErrors.InvalidImage);
        }

        return new RaffleContent(name, description, winners, end, image);
    }
}

/// <summary>A checked raffle.</summary>
public sealed record RaffleContent(
    string Name, string Description, int WinnerCount, DateTimeOffset EndsAt, string? ImageUrl);

/// <summary>Reads the end of a raffle. Understands English and German, independent of the user's language.</summary>
public static partial class RaffleEnd
{
    // Blazor adds the seconds to the value of a date and time field.
    private static readonly string[] _dateFormats =
        ["yyyy-M-d H:mm", "yyyy-M-d'T'H:mm", "yyyy-M-d'T'H:mm:ss", "d.M.yyyy H:mm"];

    /// <returns>In UTC. Null if the text cannot be understood.</returns>
    public static DateTimeOffset? Parse(string? text, DateTimeOffset now, TimeZoneInfo zone)
    {
        text = text?.Trim() ?? "";
        if (DateTime.TryParseExact(
                text, _dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var local))
        {
            // Never throws, also for times that are skipped or repeated when the clocks change.
            return local.Year is > 2000 and < 3000
                ? new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime()
                : null;
        }

        if (!Duration().IsMatch(text))
        {
            return null;
        }

        // The numbers have at most five digits, so nothing can overflow.
        var minutes = Part().Matches(text).Sum(part =>
            long.Parse(part.Groups[1].Value, CultureInfo.InvariantCulture) * GetMinutes(part.Groups[2].Value));
        return now.ToUniversalTime() + TimeSpan.FromMinutes(Math.Min(minutes, 10_000_000));
    }

    private static long GetMinutes(string unit) => char.ToLowerInvariant(unit[0]) switch
    {
        'w' => 7 * 24 * 60,
        'd' or 't' => 24 * 60,
        'h' or 's' => 60,
        _ => 1,
    };

    private const string PartPattern =
        "([0-9]{1,5}) ?(weeks?|wochen?|w|days?|d|tagen?|tage?|t|hours?|hrs?|h|stunden?|std|minuten?|minutes?|mins?|m)";

    [GeneratedRegex($@"^({PartPattern}[ ,]*){{1,6}}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Duration();

    [GeneratedRegex(PartPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Part();
}
