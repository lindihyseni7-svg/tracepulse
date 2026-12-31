using System.Net;
using System.Net.Sockets;

namespace TracePulse.Api.Monitoring;

/// <summary>
/// People choose the addresses that this server calls. Without this check, somebody could use it to look into the
/// private network of the server. The check looks at the address that is really used, also after a redirect.
/// </summary>
public sealed class AddressGuard(IConfiguration configuration)
{
    public const string Refused = "Private and local addresses can't be monitored";
    private readonly bool allowPrivate = configuration.GetValue<bool>("Monitoring:AllowPrivateAddresses");

    private static readonly IPNetwork[] Blocked =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
            "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
            // The first range holds ::, ::1 and IPv4 addresses in an old notation. The others can carry an IPv4 address or are not public.
            "::/96", "64:ff9b::/96", "64:ff9b:1::/48", "100::/64", "2001::/32", "2001:db8::/32", "2002::/16", "fc00::/7", "fe80::/10", "fec0::/10", "ff00::/8",
        }.Select(network => IPNetwork.Parse(network)),
    ];

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return !Blocked.Any(network => network.Contains(address));
    }

    /// <summary>A quick answer for the form. The real check happens when the connection is made.</summary>
    public bool LooksAllowed(Uri url) =>
        allowPrivate || !(url.IsLoopback || url.Host.EndsWith(".local") || url.Host.EndsWith(".internal") || (IPAddress.TryParse(url.Host.Trim('[', ']'), out var address) && !IsPublic(address)));

    public ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancel) => ConnectAsync(context.DnsEndPoint, null, cancel);

    public async ValueTask<Stream> ConnectAsync(DnsEndPoint target, Action? nameFound, CancellationToken cancel)
    {
        var addresses = await Dns.GetHostAddressesAsync(target.Host, cancel);
        nameFound?.Invoke();
        var allowed = allowPrivate ? addresses : [.. addresses.Where(IsPublic)];
        if (allowed.Length == 0) throw new AddressRefusedException();

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, target.Port, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

public sealed class AddressRefusedException() : IOException(AddressGuard.Refused);
