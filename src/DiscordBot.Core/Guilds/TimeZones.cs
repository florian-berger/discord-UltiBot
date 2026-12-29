namespace DiscordBot.Core.Guilds;

/// <summary>Time zones by their IANA IDs, also on Windows.</summary>
public static class TimeZones
{
    public static IReadOnlyList<string> All { get; } =
        [.. TimeZoneInfo.GetSystemTimeZones()
            .Select(ToIanaId)
            .OfType<string>()
            .Append("UTC")
            .Distinct()
            .Order(StringComparer.Ordinal)];

    public static bool IsValid(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var timeZone) && timeZone.HasIanaId;

    public static string? ToIanaId(TimeZoneInfo timeZone) =>
        timeZone.HasIanaId ? timeZone.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(timeZone.Id, out var id) ? id
        : null;
}
