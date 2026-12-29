using DiscordBot.Abstractions.Guilds;
using DiscordBot.Modules.Announcements;

namespace DiscordBot.UnitTests;

public sealed class AnnouncementInputTests
{
    private static readonly AnnouncementInput _valid = new("Title", "Text");

    private static string? Check(AnnouncementInput input) => input.Validate().Error?.Code;

    [Fact]
    public void Limits_are_inclusive_and_spaces_do_not_count()
    {
        Assert.Null(Check(new AnnouncementInput(new string('x', 256), new string('x', 4000))));
        Assert.Equal(AnnouncementErrors.TitleTooLong, Check(_valid with { Title = new string('x', 257) }));
        Assert.Equal(AnnouncementErrors.DescriptionTooLong, Check(_valid with { Description = new string('x', 4001) }));
        Assert.Equal(AnnouncementErrors.TitleMissing, Check(_valid with { Title = "  " }));
        Assert.Equal(AnnouncementErrors.DescriptionMissing, Check(_valid with { Description = "\n" }));
    }

    [Theory]
    [InlineData("https://example.com/a?b=c#d", null)]
    [InlineData("HTTP://EXAMPLE.COM", null)]
    [InlineData(" ", null)]
    [InlineData("example.com", AnnouncementErrors.InvalidLink)]
    [InlineData("javascript:alert(1)", AnnouncementErrors.InvalidLink)]
    [InlineData("ftp://example.com", AnnouncementErrors.InvalidLink)]
    public void Links_need_http_or_https(string link, string? error)
    {
        var result = (_valid with { Link = link }).Validate();

        Assert.Equal(error, result.Error?.Code);
        // Everything we accept must also be accepted by Discord.Net.
        result.Value?.ToEmbed(CreateAuthor(), DateTimeOffset.UnixEpoch);
    }

    [Theory]
    [InlineData("https://example.com/a.png", null)]
    [InlineData("http://example.com/a.png", AnnouncementErrors.InvalidThumbnail)]
    [InlineData("a.png", AnnouncementErrors.InvalidThumbnail)]
    public void Thumbnails_need_https(string url, string? error) =>
        Assert.Equal(error, Check(_valid with { ThumbnailUrl = url }));

    [Theory]
    [InlineData("#5865F2", 0x5865F2u)]
    [InlineData("ff0000", 0xFF0000u)]
    [InlineData("#fff", null)]
    [InlineData("#GG0000", null)]
    [InlineData("##12345", null)]
    [InlineData("red", null)]
    public void Colors_have_six_digits(string color, uint? expected)
    {
        var result = (_valid with { Color = color }).Validate();

        Assert.Equal(expected, result.Value?.Color);
        Assert.Equal(expected is null ? AnnouncementErrors.InvalidColor : null, result.Error?.Code);
    }

    [Fact]
    public void The_embed_contains_author_time_and_a_fresh_image()
    {
        var time = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var content = new AnnouncementInput(
            " Title ", "Line 1\r\nLine 2", "https://example.com", "https://example.com/a.png?w=1", "#010203").Validate().Value!;

        var embed = content.ToEmbed(CreateAuthor(), time);

        Assert.Equal("Title", embed.Title);
        Assert.Equal("Line 1\nLine 2", embed.Description);
        Assert.Equal("https://example.com", embed.Url);
        Assert.Equal($"https://example.com/a.png?w=1&_ts={time.ToUnixTimeSeconds()}", embed.Thumbnail!.Value.Url);
        Assert.Equal(0x010203u, embed.Color!.Value.RawValue);
        Assert.Equal(time, embed.Timestamp);
        Assert.Equal("Display name", embed.Author!.Value.Name);
        Assert.Equal("https://cdn.example.com/avatar.png", embed.Author.Value.IconUrl);
    }

    private static Actor CreateAuthor() => new(
        1, 2, "Display name", "https://cdn.example.com/avatar.png", false, new HashSet<ulong>(), ActorSource.Web);
}
