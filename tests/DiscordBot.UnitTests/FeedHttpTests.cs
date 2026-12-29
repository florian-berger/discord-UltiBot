using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DiscordBot.Modules.Rss;
using DiscordBot.Modules.Rss.Fetching;
using NSubstitute;

namespace DiscordBot.UnitTests;

public sealed class FeedHttpTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("64:ff9b:1::1", false)]
    [InlineData("2002:7f00:1::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("ff02::1", false)]
    public void Only_public_addresses_are_allowed(string address, bool expected) =>
        Assert.Equal(expected, FeedHttp.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::1]")]
    [InlineData("2130706433")] // 127.0.0.1 as a number
    public async Task Local_addresses_are_blocked_without_connecting(string host)
    {
        using var server = new LocalServer(_ => Answer("200 OK", "<rss><channel/></rss>"));

        var result = await FetchAsync($"http://{host}:{server.Port}/", allowPrivateNetworks: false);

        Assert.Equal(RssErrors.AddressNotAllowed, result.Error?.Code);
        Assert.Equal(0, server.Connections);
    }

    [Fact]
    public async Task Reads_a_feed_and_follows_redirects()
    {
        using var server = new LocalServer(path => path == "/new"
            ? Answer("200 OK", "<rss><channel><title>Feed</title></channel></rss>", "ETag: weird\r\nLast-Modified: yesterday")
            : Answer("301 Moved Permanently", "", "Location: /new"));

        var result = await FetchAsync($"http://127.0.0.1:{server.Port}/old");

        Assert.Null(result.Error);
        Assert.Equal("Feed", result.Feed?.Title);
        Assert.Equal("weird", result.ETag);
        Assert.Equal("yesterday", result.LastModified);
    }

    [Fact]
    public async Task Endless_redirects_and_errors_are_reported()
    {
        using var server = new LocalServer(path => path == "/loop"
            ? Answer("302 Found", "", "Location: /loop")
            : Answer("429 Too Many Requests", "", "Retry-After: 3600"));

        Assert.Equal(302, (await FetchAsync($"http://127.0.0.1:{server.Port}/loop")).Error!.Args[0]);
        Assert.Equal(FeedHttp.MaxRedirects + 1, server.Connections);
        var busy = await FetchAsync($"http://127.0.0.1:{server.Port}/busy");
        Assert.Equal(429, busy.Error!.Args[0]);
        Assert.Equal(TimeSpan.FromHours(1), busy.RetryAfter);
    }

    [Fact]
    public async Task Small_answers_that_expand_to_huge_feeds_are_stopped()
    {
        using var compressed = new MemoryStream();
        await using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            await gzip.WriteAsync(new byte[FeedFetcher.MaxBytes + 1], TestContext.Current.CancellationToken);
        }

        using var server = new LocalServer(_ => Answer("200 OK", compressed.ToArray(), "Content-Encoding: gzip"));

        Assert.InRange(compressed.Length, 1, 100_000);
        Assert.Equal(RssErrors.TooLarge, (await FetchAsync($"http://127.0.0.1:{server.Port}/")).Error?.Code);
    }

    [Fact]
    public async Task Servers_that_do_not_exist_are_reported()
    {
        int port;
        using (var server = new LocalServer(_ => []))
        {
            port = server.Port;
        }

        Assert.Equal(RssErrors.Unreachable, (await FetchAsync($"http://127.0.0.1:{port}/")).Error?.Code);
    }

    private static async Task<FetchResult> FetchAsync(string url, bool allowPrivateNetworks = true)
    {
        using var handler = FeedHttp.CreateHandler(allowPrivateNetworks);
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(FeedHttp.ClientName).Returns(_ => new HttpClient(handler, disposeHandler: false));
        return await new FeedFetcher(clients, TimeProvider.System)
            .FetchAsync(url, null, null, TestContext.Current.CancellationToken);
    }

    private static byte[] Answer(string status, string content, string? header = null) =>
        Answer(status, Encoding.UTF8.GetBytes(content), header);

    private static byte[] Answer(string status, byte[] content, string? header) =>
    [
        .. Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n{(header is null ? "" : $"{header}\r\n")}\r\n"),
        .. content,
    ];

    /// <summary>A minimal web server, so that the real connection code is tested.</summary>
    private sealed class LocalServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly Func<string, byte[]> _answer;
        private int _connections;

        public LocalServer(Func<string, byte[]> answer)
        {
            _answer = answer;
            _listener = new TcpListener(IPAddress.IPv6Any, 0);
            _listener.Server.DualMode = true;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public int Connections => _connections;

        public void Dispose() => _listener.Dispose();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref _connections);
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream);
                    var path = (await reader.ReadLineAsync())?.Split(' ')[1] ?? "";
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
                    {
                        // Skips the headers.
                    }

                    await stream.WriteAsync(_answer(path));
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or IOException)
            {
                // The test is over.
            }
        }
    }
}
