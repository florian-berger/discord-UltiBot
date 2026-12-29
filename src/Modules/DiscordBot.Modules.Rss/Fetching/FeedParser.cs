using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DiscordBot.Modules.Rss.Fetching;

/// <param name="Entries">Oldest first, without duplicates.</param>
public sealed record ParsedFeed(string? Title, string? SiteUrl, IReadOnlyList<ParsedEntry> Entries);

/// <param name="Key">Recognizes the entry when the feed is read again.</param>
/// <param name="Summary">Plain text.</param>
public sealed record ParsedEntry(
    string Key, string? Title, string? Link, string? Summary, string? ImageUrl, string? Author,
    DateTimeOffset? PublishedAt);

/// <summary>Reads RSS 0.9x, 1.0 and 2.0 and Atom, and tolerates frequent mistakes.</summary>
public static partial class FeedParser
{
    public const int MaxEntries = 1000;
    public const int MaxTitleLength = 256;
    public const int MaxSummaryLength = 500;

    private const int MaxKeyLength = 200;

    // Far more than real feeds need. The effort for deeper ones would grow with the square of their size.
    private const int MaxDepth = 200;

    // Prefixes that some feeds use without declaring them.
    private static readonly string[] _knownPrefixes =
        ["atom", "content", "dc", "feedburner", "georss", "itunes", "media", "slash", "sy", "thr", "wfw"];

    private static readonly Dictionary<string, string> _timeZones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UT"] = "+0000",
        ["UTC"] = "+0000",
        ["GMT"] = "+0000",
        ["Z"] = "+0000",
        ["EST"] = "-0500",
        ["EDT"] = "-0400",
        ["CST"] = "-0600",
        ["CDT"] = "-0500",
        ["MST"] = "-0700",
        ["MDT"] = "-0600",
        ["PST"] = "-0800",
        ["PDT"] = "-0700",
        ["CET"] = "+0100",
        ["CEST"] = "+0200",
        ["BST"] = "+0100",
    };

    /// <summary>Null if the content is not a feed.</summary>
    /// <param name="charset">Encoding according to the server.</param>
    /// <param name="address">Completes relative links.</param>
    public static ParsedFeed? Parse(byte[] content, string? charset, Uri address)
    {
        var text = Decode(content, charset).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        var root = Read(text) ?? Read(Repair(text));
        return root?.Name.LocalName.ToUpperInvariant() switch
        {
            "RSS" or "RDF" => ParseRss(root, address),
            "FEED" => ParseAtom(root, address),
            _ => null,
        };
    }

    private static ParsedFeed ParseRss(XElement root, Uri address)
    {
        var channel = root.Elements().FirstOrDefault(element => Is(element, "channel")) ?? root;
        return new ParsedFeed(
            PlainText.FromHtml(Text(channel, "title"), MaxTitleLength),
            FeedUrl.Resolve(Text(channel, "link"), address),
            // In RSS 1.0, the entries are next to the channel instead of inside.
            Order(root.Descendants().Where(IsRssItem).Select(item => ParseRssItem(item, address))));
    }

    /// <summary>Items inside of other items are ignored. Reading them again for every level would take very long.</summary>
    private static bool IsRssItem(XElement element) =>
        Is(element, "item") && !element.Ancestors().Any(ancestor => Is(ancestor, "item"));

    private static ParsedEntry? ParseRssItem(XElement item, Uri address)
    {
        var id = Text(item, "guid");
        var link = FeedUrl.Resolve(Text(item, "link"), address);
        // The ID is often the only link. "Resolve" would also accept any other text as a relative address.
        if (link is null && id is not null && id.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            link = FeedUrl.Resolve(id, address);
        }

        var description = Text(item, "description");
        var content = Text(item, "encoded");
        return CreateEntry(
            id,
            PlainText.FromHtml(Text(item, "title"), MaxTitleLength),
            link,
            PlainText.FromHtml(description, MaxSummaryLength) ?? PlainText.FromHtml(content, MaxSummaryLength),
            FindImage(item, address, description, content),
            Text(item, "creator") ?? Text(item, "author"),
            ParseDate(Text(item, "pubDate") ?? Text(item, "date") ?? Text(item, "published")));
    }

    private static ParsedFeed ParseAtom(XElement root, Uri address) => new(
        AtomText(Child(root, "title"), MaxTitleLength),
        FeedUrl.Resolve(AtomLink(root), address),
        Order(root.Elements().Where(element => Is(element, "entry")).Select(entry =>
        {
            var summary = Child(entry, "summary");
            var content = Child(entry, "content");
            return CreateEntry(
                Text(entry, "id"),
                AtomText(Child(entry, "title"), MaxTitleLength),
                FeedUrl.Resolve(AtomLink(entry), address),
                AtomText(summary, MaxSummaryLength) ?? AtomText(content, MaxSummaryLength)
                    ?? MediaText(FindAny(entry, "description"), MaxSummaryLength),
                FindImage(entry, address, Markup(summary), Markup(content)),
                Child(entry, "author") is { } author ? Text(author, "name") : null,
                ParseDate(Text(entry, "published") ?? Text(entry, "issued") ?? Text(entry, "updated") ?? Text(entry, "modified")));
        })));

    private static ParsedEntry? CreateEntry(
        string? id, string? title, string? link, string? summary, string? image, string? author, DateTimeOffset? date) =>
        title is null && link is null && summary is null
            ? null
            : new ParsedEntry(
                CreateKey(id ?? link, title, date, summary), title, link, summary, image,
                PlainText.FromHtml(author, MaxTitleLength), date);

    private static string CreateKey(string? id, string? title, DateTimeOffset? date, string? summary)
    {
        var key = PlainText.Clean(id ?? "").Trim();
        if (key.Length is > 0 and <= MaxKeyLength)
        {
            return key;
        }

        var source = key.Length > 0 ? key : $"{title}\n{date:O}\n{(title is null ? summary : "")}";
        return $"sha256:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)))}";
    }

    private static List<ParsedEntry> Order(IEnumerable<ParsedEntry?> entries)
    {
        // Almost all feeds list the newest entry first.
        var unique = entries.OfType<ParsedEntry>().DistinctBy(entry => entry.Key).Reverse().ToList();
        var ordered = unique.TrueForAll(entry => entry.PublishedAt is not null)
            ? [.. unique.OrderBy(entry => entry.PublishedAt)]
            : unique;
        return ordered.Count <= MaxEntries ? ordered : ordered[^MaxEntries..];
    }

    private static string? AtomLink(XElement parent)
    {
        var links = parent.Elements().Where(element => Is(element, "link") && element.Attribute("href") is not null).ToList();
        return (links.Find(link => (string?)link.Attribute("rel") is null or "alternate") ?? links.FirstOrDefault())
            ?.Attribute("href")!.Value;
    }

    private static string? AtomText(XElement? element, int maxLength) =>
        (string?)element?.Attribute("type") is null or "text"
            ? PlainText.FromText(element?.Value, maxLength)
            : PlainText.FromHtml(Markup(element), maxLength);

    /// <summary>Media RSS, e.g. on YouTube. Unlike in RSS itself, texts are plain unless marked otherwise.</summary>
    private static string? MediaText(XElement? element, int maxLength) =>
        (string?)element?.Attribute("type") == "html"
            ? PlainText.FromHtml(element!.Value, maxLength)
            : PlainText.FromText(element?.Value, maxLength);

    /// <summary>With type "xhtml", the HTML is not escaped but part of the XML.</summary>
    private static string? Markup(XElement? element) =>
        element is { HasElements: true } ? InnerXml(element) : element?.Value;

    private static string InnerXml(XElement element)
    {
        // Unlike "ToString", this accepts control characters. They are removed later.
        var xml = new StringBuilder();
        try
        {
            using var writer = XmlWriter.Create(
                xml, new XmlWriterSettings { CheckCharacters = false, ConformanceLevel = ConformanceLevel.Fragment });
            foreach (var node in element.Nodes())
            {
                node.WriteTo(writer);
            }

            writer.Flush();
            return xml.ToString();
        }
        catch (ArgumentException)
        {
            // Half an emoji. The text without its formatting is still usable.
            return element.Value;
        }
    }

    private static string? FindImage(XElement entry, Uri address, params string?[] texts)
    {
        var candidates = entry.Descendants()
            .Where(element => Is(element, "content") || Is(element, "enclosure") || Is(element, "link"))
            .Where(element => IsImage(element) && (!Is(element, "link") || (string?)element.Attribute("rel") == "enclosure"))
            .Concat(entry.Descendants().Where(element => Is(element, "thumbnail")))
            .Concat(entry.Descendants().Where(element => Is(element, "image")))
            .Select(element => (string?)element.Attribute("url") ?? (string?)element.Attribute("href"))
            .Concat(texts.Select(PlainText.FindImage));
        return candidates.Select(candidate => FeedUrl.Resolve(candidate, address)).FirstOrDefault(url => url is not null);
    }

    private static bool IsImage(XElement element) =>
        (string?)element.Attribute("medium") == "image"
        || ((string?)element.Attribute("type"))?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    private static bool Is(XElement element, string name) =>
        element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Prefers elements of the feed itself, e.g. "title" before "media:title".</summary>
    private static XElement? Child(XElement parent, string name)
    {
        var found = parent.Elements().Where(element => Is(element, name)).ToList();
        return found.Find(element => element.Name.Namespace == parent.Name.Namespace) ?? found.FirstOrDefault();
    }

    private static XElement? FindAny(XElement parent, string name) =>
        parent.Descendants().FirstOrDefault(element => Is(element, name));

    private static string? Text(XElement parent, string name) =>
        Child(parent, name)?.Value is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private static DateTimeOffset? ParseDate(string? text)
    {
        if (text is null)
        {
            return null;
        }

        // The day of the week is unnecessary and sometimes wrong or translated.
        var date = Weekday().Replace(text, "");
        var zone = TimeZoneName().Match(date);
        if (zone.Success && _timeZones.TryGetValue(zone.Groups[1].Value, out var offset))
        {
            date = $"{date[..zone.Index]} {offset}";
        }

        return DateTimeOffset.TryParse(
            date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            && parsed.Year is > 1970 and < 3000
                ? parsed
                : null;
    }

    private static XElement? Read(string xml)
    {
        try
        {
            var namespaces = new XmlNamespaceManager(new NameTable());
            foreach (var prefix in _knownPrefixes)
            {
                namespaces.AddNamespace(prefix, $"urn:undeclared:{prefix}");
            }

            // Definitions are ignored and nothing is loaded, so a feed can neither read files nor expand entities.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                CheckCharacters = false,
            };
            var context = new XmlParserContext(null, namespaces, null, XmlSpace.None);
            using (var depth = XmlReader.Create(new StringReader(xml), settings, context))
            {
                while (depth.Read())
                {
                    if (depth.Depth > MaxDepth)
                    {
                        return null;
                    }
                }
            }

            using var reader = XmlReader.Create(new StringReader(xml), settings, context);
            return XDocument.Load(reader).Root;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>Fixes "&amp;" without escaping, HTML entities such as "&amp;nbsp;" and forbidden characters.</summary>
    private static string Repair(string xml)
    {
        try
        {
            return Repairable().Replace(xml, match =>
            {
                if (match.Value[0] == '<')
                {
                    return match.Value;
                }

                if (match.Value[0] != '&')
                {
                    return "";
                }

                if (match.Value is "&amp;" or "&lt;" or "&gt;" or "&quot;" or "&apos;")
                {
                    return match.Value;
                }

                var decoded = WebUtility.HtmlDecode(match.Value);
                return WebUtility.HtmlEncode(PlainText.Clean(decoded));
            });
        }
        catch (RegexMatchTimeoutException)
        {
            return "";
        }
    }

    /// <summary>In this order: byte order mark, information from the server, XML declaration, UTF-8.</summary>
    private static string Decode(byte[] content, string? charset)
    {
        var start = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 200));
        var encoding = content switch
        {
            [0xEF, 0xBB, 0xBF, ..] => Encoding.UTF8,
            [0xFF, 0xFE, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
            _ => FindEncoding(charset) ?? FindEncoding(Declaration().Match(start).Groups[1].Value) ?? Encoding.UTF8,
        };
        return encoding.GetString(content);
    }

    private static Encoding? FindEncoding(string? name)
    {
        name = name?.Trim('"', '\'', ' ').ToLowerInvariant();
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        // As in browsers: feeds that claim to be Latin 1 often contain characters of the Windows variant.
        name = name is "iso-8859-1" or "latin1" or "us-ascii" ? "windows-1252" : name;
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        }
        // UTF-7 is known, but not supported.
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"<!\[CDATA\[.*?\]\]>|&#?\w*;?|[\x00-\x08\x0B\x0C\x0E-\x1F]", RegexOptions.Singleline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Repairable();

    [GeneratedRegex("""^\s*<\?xml[^>]*encoding\s*=\s*["']([\w.:-]+)["']""")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^\s*\p{L}+\.?,\s*")]
    private static partial Regex Weekday();

    [GeneratedRegex(@"(?<=\d)\s*\(?([A-Za-z]{1,4})\)?\s*$")]
    private static partial Regex TimeZoneName();
}
