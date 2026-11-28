using System.Net;
using System.Net.Sockets;

namespace Ample.Audio.IO;

/// <summary>The one rule for what is on the public internet, for the downloads and the browser of the assistants.</summary>
public static class PublicWeb
{
    /// <summary>Whether an address is a public one: not this machine, not a home or company network.</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal || address.IsIPv6Multicast) return false;
        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            bool documentation = bytes[0] == 192 && bytes[1] == 0 && bytes[2] is 0 or 2 || bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100 || bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113;
            bool benchmarking = bytes[0] == 198 && bytes[1] is 18 or 19;
            return bytes[0] is not (0 or 10 or 127) && !(bytes[0] == 169 && bytes[1] == 254) && !(bytes[0] == 172
                && bytes[1] is >= 16 and <= 31) && !(bytes[0] == 192 && bytes[1] == 168) && !(bytes[0] == 100
                && bytes[1] is >= 64 and <= 127) && !documentation && !benchmarking && bytes[0] < 224;
        }
        // global unicast only (2000::/3), without the documentation range, and without 6to4 (2002::/16) and Teredo (2001::/32): they carry an IPv4 address inside, so a
        // name could lead to 127.0.0.1 or a private address through a gateway; NAT64 (64:ff9b::/96) is outside 2000::/3 already
        bool documentation6 = bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8;
        bool sixToFour = bytes[0] == 0x20 && bytes[1] == 0x02;
        bool teredo = bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00;
        return (bytes[0] & 0xe0) == 0x20 && !documentation6 && !sixToFour && !teredo;
    }

    /// <summary>Connects only to a public address (for <see cref="SocketsHttpHandler.ConnectCallback"/>): a name that resolves to this machine or the home network is refused.</summary>
    public static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        System.Net.IPAddress[] addresses = await System.Net.Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct).ConfigureAwait(false);
        System.Net.IPAddress? chosen = addresses.FirstOrDefault(IsPublicAddress) ?? throw new HttpRequestException("That address is not on the public internet, so it is not fetched.");
        System.Net.Sockets.Socket socket = new(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new System.Net.IPEndPoint(chosen, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
            return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
