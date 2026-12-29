using System.Text;
using DiscordBot.Modules.Rss.Fetching;

namespace DiscordBot.UnitTests;

public sealed class FeedParserTests
{
    private static readonly Uri _address = new("https://blog.example.com/feed");

    private static ParsedFeed ParseFile(string name) =>
        FeedParser.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Feeds", name)), null, _address)!;

    private static ParsedFeed? ParseText(string xml, string? charset = null) =>
        FeedParser.Parse(Encoding.UTF8.GetBytes(xml), charset, _address);

    [Fact]
    public void Reads_rss()
    {
        var feed = ParseFile("rss.xml");

        Assert.Equal("Tom & Jerry's Blog", feed.Title);
        Assert.Equal("https://blog.example.com/", feed.SiteUrl);
        Assert.Equal(["https://blog.example.com/1", "https://blog.example.com/2", "blog-3"], feed.Entries.Select(entry => entry.Key));
        Assert.Equal(
            new ParsedEntry(
                "blog-3", "Newest – with HTML", "https://blog.example.com/3",
                "First paragraph.\nSecond one\nwith 1 < 2.", "https://blog.example.com/images/3.png?a=1&b=2", "Ada",
                new DateTimeOffset(2027, 3, 3, 15, 0, 0, TimeSpan.Zero)),
            feed.Entries[2]);
        Assert.Equal("https://cdn.example.com/2.jpg", feed.Entries[1].ImageUrl);
        Assert.Equal("Only the content", feed.Entries[1].Summary);
        // PostgreSQL only accepts UTC.
        Assert.Equal(new DateTimeOffset(2027, 3, 2, 8, 0, 0, TimeSpan.Zero), feed.Entries[1].PublishedAt);
        Assert.Equal(TimeSpan.Zero, feed.Entries[1].PublishedAt!.Value.Offset);
        Assert.Equal("https://blog.example.com/1", feed.Entries[0].Link);
        Assert.Equal("https://cdn.example.com/1.png", feed.Entries[0].ImageUrl);
    }

    [Fact]
    public void Reads_atom()
    {
        var feed = ParseFile("atom.xml");

        Assert.Equal("Releases", feed.Title);
        Assert.Equal("https://code.example.com/releases", feed.SiteUrl);
        Assert.Equal(
            [
                new ParsedEntry("tag:example.com,2027:1", "List<T> is faster", "https://code.example.com/releases/1",
                    "Plain <text>", null, null, new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.Zero)),
                new ParsedEntry("tag:example.com,2027:2", "v2 final", "https://blog.example.com/releases/2",
                    "One\nTwo", "https://cdn.example.com/a.png", "Grace", new DateTimeOffset(2027, 3, 2, 10, 0, 0, TimeSpan.Zero)),
            ],
            feed.Entries);
    }

    /// <summary>The file is the real answer of this address on 2026-12-28, only without the older videos.</summary>
    [Fact]
    public void Reads_videos_of_a_youtube_channel()
    {
        const string address = "https://www.youtube.com/feeds/videos.xml?channel_id=UCYJ61XIK64sp6ZFFS8sctxw";
        Assert.Equal(address, FeedUrl.Normalize(address));
        var content = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Feeds", "youtube.xml"));

        var feed = FeedParser.Parse(content, "UTF-8", new Uri(address))!;

        Assert.Equal("Gronkh", feed.Title);
        Assert.Equal("https://www.youtube.com/channel/UCYJ61XIK64sp6ZFFS8sctxw", feed.SiteUrl);
        Assert.Equal(
            ["yt:video:TVmjKwZjA5Q", "yt:video:2ahdIYF_ZH0", "yt:video:FbcEvt6sAuI"], feed.Entries.Select(entry => entry.Key));
        var video = feed.Entries[2];
        Assert.Equal("GRAND THEFT AUTO VI #40 🌴 Alles Außer Irdisch // Kegelbahn Karambolage", video.Title);
        Assert.Equal("https://www.youtube.com/watch?v=FbcEvt6sAuI", video.Link);
        Assert.Equal("https://i3.ytimg.com/vi/FbcEvt6sAuI/hqdefault.jpg", video.ImageUrl);
        Assert.Equal("Gronkh", video.Author);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 18, 0, 27, TimeSpan.Zero), video.PublishedAt);
        // The description is plain text, whose lines are kept.
        Assert.StartsWith("📺 ALLE FOLGEN SCHAUEN: https://grnk.link/gta-vi \n🤩 BESSER ALS METTFLIX: https://gronkh.tv\n", video.Summary);
        Assert.Contains("https://gronkh.shop\n\n🌴 GRAND THEFT AUTO VI\n\nEndlich ist es so weit", video.Summary);
        Assert.EndsWith("…", video.Summary);
        Assert.All(feed.Entries, entry =>
        {
            Assert.All([entry.Title, entry.Link, entry.Summary, entry.ImageUrl, entry.Author], Assert.NotNull);
            Assert.NotNull(entry.PublishedAt);
        });
    }

    [Theory]
    [InlineData("", "I <b>like</b> it <3")]
    [InlineData(" type=\"html\"", "I like it <3")]
    public void Media_descriptions_are_plain_text_unless_marked_as_html(string type, string expected)
    {
        var feed = ParseText($"""
            <feed xmlns="http://www.w3.org/2005/Atom" xmlns:media="http://search.yahoo.com/mrss/"><entry><id>1</id>
              <media:group><media:description{type}>I &lt;b&gt;like&lt;/b&gt; it &lt;3</media:description></media:group>
            </entry></feed>
            """)!;

        Assert.Equal(expected, Assert.Single(feed.Entries).Summary);
    }

    [Fact]
    public void Tolerates_malformed_feeds()
    {
        var feed = ParseFile("malformed.xml");

        Assert.Equal("Q&A Corner", feed.Title);
        Assert.Equal(2, feed.Entries.Count);
        var entry = feed.Entries[1];
        Assert.Equal("Café & more &unknown;", entry.Title);
        Assert.Equal("https://example.com/?a=1&b=2", entry.Link);
        Assert.Equal(entry.Link, entry.Key);
        Assert.Equal("Stays & fine", entry.Summary);
        Assert.Equal("Undeclared", entry.Author);
        Assert.Null(entry.PublishedAt);
        Assert.Equal("Only a text", feed.Entries[0].Summary);
        Assert.Null(feed.Entries[0].Link);
        Assert.StartsWith("sha256:", feed.Entries[0].Key);
    }

    [Fact]
    public void Reads_rss_1_0_with_entries_next_to_the_channel()
    {
        var feed = ParseText("""
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns="http://purl.org/rss/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/">
              <channel><title>Old</title></channel>
              <item><title>Entry</title><link>https://example.com/1</link><dc:date>2027-03-01T10:00:00Z</dc:date></item>
            </rdf:RDF>
            """)!;

        Assert.Equal("Old", feed.Title);
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.Zero), Assert.Single(feed.Entries).PublishedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Not a feed</body></html>")]
    [InlineData("<!DOCTYPE html><p>Unclosed")]
    [InlineData("""{"version":"https://jsonfeed.org/version/1"}""")]
    [InlineData("<rss><channel><title>Cut off")]
    public void Rejects_everything_else(string content) => Assert.Null(ParseText(content));

    [Fact]
    public void Uses_the_right_encoding()
    {
        var latin = Encoding.Latin1.GetBytes("""<?xml version="1.0" encoding="ISO-8859-1"?><rss><channel><title>Käse</title></channel></rss>""");
        var plain = Encoding.Latin1.GetBytes("<rss><channel><title>Käse</title></channel></rss>");
        var utf16 = Encoding.Unicode.GetPreamble()
            .Concat(Encoding.Unicode.GetBytes("""<?xml version="1.0" encoding="utf-16"?><rss><channel><title>Käse</title></channel></rss>""")).ToArray();

        Assert.Equal("Käse", FeedParser.Parse(latin, null, _address)!.Title);
        Assert.Equal("Käse", FeedParser.Parse(plain, "\"iso-8859-1\"", _address)!.Title);
        Assert.Equal("Käse", FeedParser.Parse(utf16, null, _address)!.Title);
        Assert.Equal("Käse", ParseText("<rss><channel><title>Käse</title></channel></rss>", "unknown-charset")!.Title);
    }

    [Fact]
    public void Limits_the_number_and_the_length_of_entries()
    {
        var items = string.Concat(Enumerable.Range(1, FeedParser.MaxEntries + 5).Reverse()
            .Select(number => $"<item><guid>{number}</guid><title>{new string('x', 300)}</title><description>{string.Concat(Enumerable.Repeat("😀", 400))}</description></item>"));

        var entries = ParseText($"<rss><channel>{items}</channel></rss>")!.Entries;

        Assert.Equal(FeedParser.MaxEntries, entries.Count);
        Assert.Equal($"{FeedParser.MaxEntries + 5}", entries[^1].Key);
        Assert.Equal(FeedParser.MaxTitleLength, entries[0].Title!.Length);
        Assert.InRange(entries[0].Summary!.Length, FeedParser.MaxSummaryLength - 1, FeedParser.MaxSummaryLength);
        Assert.False(char.IsHighSurrogate(entries[0].Summary![^2]));
    }

    [Fact]
    public void Characters_that_the_database_rejects_are_removed()
    {
        var entry = Assert.Single(ParseText("<rss><channel><item><title>a&amp;#0;b&amp;#xD800;c</title></item></channel></rss>")!.Entries);

        Assert.DoesNotContain('\0', entry.Title!);
        Assert.DoesNotContain(entry.Title!, char.IsSurrogate);
    }

    [Fact]
    public async Task Nested_feeds_do_not_take_long()
    {
        const int Count = 200_000;
        string[] feeds =
        [
            $"<rss><channel>{Nest("<item>", "</item>")}</channel></rss>",
            $"<rss><channel><item><title>a</title>{Nest("<a>", "</a>")}</item></channel></rss>",
            $"<feed><entry><title>a</title><content type='xhtml'>{Nest("<a>", "</a>")}</content></entry></feed>",
        ];

        // In the background, because an endless calculation cannot be cancelled.
        var parsing = Task.Run(() => Assert.All(feeds, feed => Assert.Null(ParseText(feed))));

        await parsing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        static string Nest(string start, string end) =>
            string.Concat(Enumerable.Repeat(start, Count)) + string.Concat(Enumerable.Repeat(end, Count));
    }

    [Fact]
    public void Items_inside_of_other_items_are_ignored()
    {
        var entries = ParseText("<rss><channel><item><title>a</title><item><title>b</title></item></item><item><title>c</title></item></channel></rss>")!.Entries;

        Assert.Equal(["c", "a"], entries.Select(entry => entry.Title));
    }

    [Fact]
    public void Unusual_characters_and_encodings_are_tolerated()
    {
        var entry = Assert.Single(ParseText(
            "<feed><entry><title>a</title><content type='xhtml'><b>x&#1;y</b> &lt;z</content></entry></feed>")!.Entries);

        Assert.Equal("xy <z", entry.Summary);
        Assert.NotNull(ParseText(
            "<feed><entry><title>a</title><content type='xhtml'><b>x&#xD800;y</b></content></entry></feed>"));
        Assert.Equal("Käse", ParseText("<rss><channel><title>Käse</title></channel></rss>", "utf-7")!.Title);
    }

    [Theory]
    [InlineData("example.com/feed", "https://example.com/feed")]
    [InlineData("  HTTP://Example.COM:80/Feed?a=b#top ", "http://example.com/Feed?a=b")]
    [InlineData("feed://example.com/rss", "https://example.com/rss")]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://user:password@example.com/feed", null)]
    [InlineData("ftp://example.com/feed", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("not an address", null)]
    [InlineData("", null)]
    public void Normalizes_addresses(string text, string? expected) => Assert.Equal(expected, FeedUrl.Normalize(text));
}
