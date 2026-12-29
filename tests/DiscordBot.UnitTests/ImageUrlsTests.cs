using DiscordBot.Abstractions.Messaging;

namespace DiscordBot.UnitTests;

public sealed class ImageUrlsTests
{
    [Theory]
    [InlineData("https://e.com/a.png", "https://e.com/a.png?_ts=1798416000")]
    [InlineData("https://e.com/a.png?w=800", "https://e.com/a.png?w=800&_ts=1798416000")]
    [InlineData("https://e.com/a.png?", "https://e.com/a.png?_ts=1798416000")]
    [InlineData("https://e.com/a.png?w=800&", "https://e.com/a.png?w=800&_ts=1798416000")]
    [InlineData("https://e.com/a.png#top", "https://e.com/a.png?_ts=1798416000#top")]
    [InlineData("https://e.com/a.png?w=1#a?b", "https://e.com/a.png?w=1&_ts=1798416000#a?b")]
    [InlineData("https://e.com/%C3%A4%2F.png", "https://e.com/%C3%A4%2F.png?_ts=1798416000")]
    public void Adds_a_timestamp_and_keeps_the_rest(string url, string expected) =>
        Assert.Equal(expected, ImageUrls.WithTimestamp(url, DateTimeOffset.FromUnixTimeSeconds(1798416000)));

    [Theory]
    [InlineData("https://e.com/a.png", true)]
    [InlineData("http://e.com/a.png", false)]
    [InlineData("a.png", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Only_https_addresses_are_valid(string url, bool isValid) => Assert.Equal(isValid, ImageUrls.IsValid(url));

    [Fact]
    public void Too_long_addresses_are_invalid() =>
        Assert.False(ImageUrls.IsValid("https://e.com/" + new string('a', ImageUrls.MaxLength)));
}
