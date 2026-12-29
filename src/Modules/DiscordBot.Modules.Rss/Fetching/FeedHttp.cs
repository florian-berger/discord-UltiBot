using System.Net;
using System.Net.Sockets;

namespace DiscordBot.Modules.Rss.Fetching;

public sealed class AddressNotAllowedException() : IOException("The address belongs to a local or reserved network");

/// <summary>
/// Connections for feeds. Users choose the addresses, so they must not reach services inside the operator's network.
/// The check happens when connecting, with the address that is really used. This also covers redirects and names that
/// change their address.
/// </summary>
public static class FeedHttp
{
    public const string ClientName = "rss";
    public const int MaxRedirects = 5;

    private static readonly IPNetwork[] _blockedV4 =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/3"),
    ];

    // Only this range is public. Within it, some parts are special or contain an IPv4 address.
    private static readonly IPNetwork _publicV6 = IPNetwork.Parse("2000::/3");

    private static readonly IPNetwork[] _blockedV6 =
        [IPNetwork.Parse("2001::/23"), IPNetwork.Parse("2001:db8::/32"), IPNetwork.Parse("2002::/16"), IPNetwork.Parse("3fff::/20")];

    // Networks without IPv4 reach IPv4 servers through these addresses.
    private static readonly IPNetwork _nat64 = IPNetwork.Parse("64:ff9b::/96");

    public static SocketsHttpHandler CreateHandler(bool allowPrivateNetworks) => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        MaxAutomaticRedirections = MaxRedirects,
        UseCookies = false,
        // A proxy would connect without the check.
        UseProxy = false,
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            if (!allowPrivateNetworks)
            {
                addresses = [.. addresses.Where(IsPublic)];
                if (addresses.Length == 0)
                {
                    throw new AddressNotAllowedException();
                }
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        else if (_nat64.Contains(address))
        {
            address = new IPAddress(address.GetAddressBytes().AsSpan(12));
        }

        return address.AddressFamily == AddressFamily.InterNetwork
            ? !_blockedV4.Any(network => network.Contains(address))
            : _publicV6.Contains(address) && !_blockedV6.Any(network => network.Contains(address));
    }
}
