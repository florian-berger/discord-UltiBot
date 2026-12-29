using DiscordBot.Modules.Twitch;
using DiscordBot.Modules.Twitch.Api;
using DiscordBot.Modules.Twitch.Data;

namespace DiscordBot.UnitTests;

public sealed class StreamerTests
{
    private static readonly DateTimeOffset _start = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static LiveStream Stream(string id, double startMinute) =>
        new(id, "1", "name", "Name", "Title", "", null, _start.AddMinutes(startMinute));

    [Theory]
    [InlineData("name")]
    [InlineData(" Name ")]
    [InlineData("@name")]
    [InlineData("twitch.tv/name")]
    [InlineData("www.twitch.tv/NAME")]
    [InlineData("https://www.twitch.tv/name")]
    [InlineData("https://m.twitch.tv/name/")]
    [InlineData("https://www.twitch.tv/name/videos?filter=all")]
    [InlineData("http://twitch.tv/name#about")]
    public void Finds_the_name(string text) => Assert.Equal("name", StreamerName.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("name/videos")]
    [InlineData("名前")]
    [InlineData("name&login=other")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    [InlineData("https://www.twitch.tv/")]
    [InlineData("https://www.twitch.tv/directory/category/chess")]
    [InlineData("https://www.twitch.tv/videos/123")]
    [InlineData("https://example.com/name")]
    [InlineData("https://twitch.tv.example.com/name")]
    public void Refuses_everything_else(string? text) => Assert.Null(StreamerName.Parse(text));

    [Fact]
    public void Short_interruptions_continue_the_session()
    {
        var streamer = new Streamer();
        Assert.True(streamer.SetLive(Stream("a", 0), _start.AddMinutes(1)));
        Assert.False(streamer.SetLive(Stream("a", 0), _start.AddMinutes(60)));
        Assert.False(streamer.SetLive(Stream("b", 70), _start.AddMinutes(71)));
        Assert.False(streamer.SetLive(Stream("c", 81), _start.AddMinutes(82)));
        Assert.Equal(("a", _start, "c"), (streamer.SessionId, streamer.SessionStartedAt, streamer.LastStreamId));

        Assert.True(streamer.SetLive(Stream("d", 92.1), _start.AddMinutes(93)));
        Assert.Equal("d", streamer.SessionId);
    }

    [Fact]
    public void Outdated_answers_are_ignored()
    {
        var streamer = new Streamer();
        streamer.SetLive(Stream("a", 0), _start);
        streamer.SetLive(Stream("b", 60), _start.AddMinutes(61));

        Assert.False(streamer.SetLive(Stream("a", 0), _start.AddMinutes(62)));

        Assert.Equal(("b", "b"), (streamer.LastStreamId, streamer.SessionId));
        Assert.Equal(_start.AddMinutes(61), streamer.LastLiveAt);
    }
}
