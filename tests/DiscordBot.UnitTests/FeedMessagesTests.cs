using DiscordBot.Modules.Rss;
using DiscordBot.Modules.Rss.Data;

namespace DiscordBot.UnitTests;

public sealed class FeedMessagesTests
{
    private static readonly DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Shows_the_entry_with_its_source()
    {
        var embed = FeedMessages.Create(
            new Feed { Url = "https://example.com/feed", Title = "Blog" },
            new FeedItem
            {
                Title = "Title",
                Link = "https://example.com/1",
                Summary = "Text",
                ImageUrl = "https://example.com/1.png",
                PublishedAt = _now.AddDays(-1),
            },
            _now).Embed!;

        Assert.Equal("Title", embed.Title);
        Assert.Equal("https://example.com/1", embed.Url);
        Assert.Equal("Text", embed.Description);
        Assert.Equal($"https://example.com/1.png?_ts={_now.ToUnixTimeSeconds()}", embed.Image!.Value.Url);
        Assert.Equal("Blog", embed.Footer!.Value.Text);
        Assert.Equal(_now.AddDays(-1), embed.Timestamp);
    }

    [Fact]
    public void Entries_without_a_title_show_the_feed_instead()
    {
        var embed = FeedMessages.Create(new Feed { Url = "https://example.com/feed" }, new FeedItem { Summary = "Text" }, _now).Embed!;

        Assert.Equal("https://example.com/feed", embed.Title);
    }
}
