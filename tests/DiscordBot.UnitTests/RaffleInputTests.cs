using DiscordBot.Modules.Raffles;

namespace DiscordBot.UnitTests;

public sealed class RaffleInputTests
{
    // Winter time in Berlin, so UTC+1.
    private static readonly DateTimeOffset _now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo _berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static readonly RaffleInput _valid = new("Name", "Text", "3", "3d 12h", "https://example.com/a.png");

    [Theory]
    [InlineData("30m", 30)]
    [InlineData("1h", 60)]
    [InlineData("3d 12h", (3 * 1440) + 720)]
    [InlineData("3d12h30m", (3 * 1440) + 750)]
    [InlineData("3T 12Std", (3 * 1440) + 720)]
    [InlineData("1 Woche, 2 Tage", 9 * 1440)]
    [InlineData("2 weeks", 14 * 1440)]
    [InlineData(" 90 Minuten ", 90)]
    [InlineData("0m", 0)]
    public void Reads_durations(string text, int minutes) =>
        Assert.Equal(_now.AddMinutes(minutes), RaffleEnd.Parse(text, _now, _berlin));

    [Theory]
    [InlineData("2027-01-31 20:00", "2027-01-31T19:00Z")]
    [InlineData("2027-01-31T20:00", "2027-01-31T19:00Z")]
    [InlineData("2027-01-31T20:00:00", "2027-01-31T19:00Z")]
    [InlineData("31.01.2027 20:00", "2027-01-31T19:00Z")]
    [InlineData("1.7.2027 8:05", "2027-07-01T06:05Z")]
    // Does not exist, because the clocks change from 2:00 to 3:00.
    [InlineData("2027-03-28 02:30", "2027-03-28T01:30Z")]
    public void Reads_dates_in_the_time_zone_of_the_server(string text, string expected)
    {
        var end = RaffleEnd.Parse(text, _now, _berlin)!.Value;

        Assert.Equal(DateTimeOffset.Parse(expected), end);
        // PostgreSQL only accepts UTC.
        Assert.Equal(TimeSpan.Zero, end.Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tomorrow")]
    [InlineData("12")]
    [InlineData("-3d")]
    [InlineData("3d x")]
    [InlineData("2027-13-01 20:00")]
    [InlineData("0001-01-01 00:00")]
    [InlineData("9999-12-31 23:59")]
    [InlineData("999999d")]
    public void Refuses_everything_else(string? text) => Assert.Null(RaffleEnd.Parse(text, _now, _berlin));

    [Fact]
    public void Accepts_and_cleans_valid_input()
    {
        var content = (_valid with { Name = " Name ", Description = "a\r\nb ", Winners = " 3 " }).Validate(_now, _berlin).Value!;

        Assert.Equal(new RaffleContent("Name", "a\nb", 3, _now.AddHours(84), "https://example.com/a.png"), content);
        Assert.Null((_valid with { ImageUrl = " " }).Validate(_now, _berlin).Value!.ImageUrl);
    }

    public static TheoryData<RaffleInput, string> InvalidInputs => new()
    {
        { _valid with { Name = " " }, RaffleErrors.NameMissing },
        { _valid with { Name = new string('a', 257) }, RaffleErrors.NameTooLong },
        { _valid with { Description = null }, RaffleErrors.DescriptionMissing },
        { _valid with { Description = new string('a', 4001) }, RaffleErrors.DescriptionTooLong },
        { _valid with { Winners = "0" }, RaffleErrors.InvalidWinnerCount },
        { _valid with { Winners = "51" }, RaffleErrors.InvalidWinnerCount },
        { _valid with { Winners = "two" }, RaffleErrors.InvalidWinnerCount },
        { _valid with { End = "soon" }, RaffleErrors.InvalidEnd },
        { _valid with { End = "0m" }, RaffleErrors.EndOutOfRange },
        { _valid with { End = "2026-12-31 20:00" }, RaffleErrors.EndOutOfRange },
        { _valid with { End = "367d" }, RaffleErrors.EndOutOfRange },
        { _valid with { End = "99999w" }, RaffleErrors.EndOutOfRange },
        { _valid with { ImageUrl = "http://example.com/a.png" }, RaffleErrors.InvalidImage },
    };

    [Theory]
    [MemberData(nameof(InvalidInputs), DisableDiscoveryEnumeration = true)]
    public void Explains_invalid_input(RaffleInput input, string error) =>
        Assert.Equal(error, input.Validate(_now, _berlin).Error?.Code);

    [Fact]
    public void One_minute_is_the_shortest_duration() =>
        Assert.True((_valid with { End = "1m" }).Validate(_now, _berlin).Succeeded);
}
