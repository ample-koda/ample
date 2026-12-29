using System.Net;
using System.Text;
using Ample.Server.Lite;
using Microsoft.AspNetCore.Http;

namespace Ample.Server.Tests;

/// <summary>The limits of the Remix count a connection, not an address: one IPv6 connection has a whole /64.</summary>
public sealed class LiteNetworkTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-lite-network-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static string Key(string remote, string? forwarded = null)
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (forwarded is not null) context.Request.Headers["X-Forwarded-For"] = forwarded;
        return LiteClient.Keys(context)[1];
    }

    [Fact]
    public void The_addresses_of_one_64_have_one_key_directly_and_through_the_proxy()
    {
        Assert.Equal(Key("127.0.0.1", "2001:db8:1:2::1"), Key("127.0.0.1", "2001:db8:1:2:ffff:1:2:3"));
        Assert.Equal(Key("2001:db8:1:2::1"), Key("2001:db8:1:2:aaaa::9"));
        Assert.NotEqual(Key("127.0.0.1", "2001:db8:1:2::1"), Key("127.0.0.1", "2001:db8:1:3::1"));
        Assert.Equal("ip:192.0.2.7", Key("127.0.0.1", "192.0.2.7"));
        Assert.Equal("ip:192.0.2.7", Key("127.0.0.1", "::ffff:192.0.2.7"));
        Assert.NotEqual(Key("127.0.0.1", "192.0.2.7"), Key("127.0.0.1", "192.0.2.8"));
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:ffff::1", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:2:2::1", false)]
    [InlineData("192.0.2.7", "::ffff:192.0.2.7", true)]
    [InlineData("192.0.2.7", "192.0.2.8", false)]
    [InlineData("unknown", "unknown", true)]
    public void A_network_is_a_48_or_an_IPv4_address(string one, string other, bool same) =>
        Assert.Equal(same, LiteShares.NetworkKey(one) == LiteShares.NetworkKey(other));

    [Fact]
    public void One_network_holds_a_quarter_of_the_store_at_most()
    {
        LiteShares store = new(folder, new ShareLimits(4000, 1L << 20, 1L << 20));
        ShareCreated Share(string ip, char fill, int size)
        {
            byte[] song = Encoding.ASCII.GetBytes(new string(fill, size));
            return store.Create(new ShareRequest("A song", "Koda", string.Empty, "1w", true, "song.amplet"), [("song.amplet", song, false)], ip, "test", "c");
        }

        Share("2001:db8:1:1::1", 'a', 600);
        ShareCreated second = Share("2001:db8:1:2::1", 'b', 400);   // another /64 of the same /48: together a quarter
        LiteRejectedException refused = Assert.Throws<LiteRejectedException>(() => Share("2001:db8:1:3::1", 'c', 1));
        Assert.Equal(("AMPL944", 429), (refused.Code, refused.Status));
        Share("2001:db8:9:1::1", 'd', 600);   // another network
        store.Manage(second.Id, second.Code, "delete", null);
        Share("2001:db8:1:3::1", 'e', 400);   // there is room again
    }

    [Theory]
    [InlineData("192.0.2.7", "198.51.100.7")]
    [InlineData("2001:db8:1:1::1", "2001:db8:2:1::1")]
    public void A_share_of_two_weeks_still_counts_for_its_network(string ip, string other)
    {
        DateTime time = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        LiteShares store = new(folder, new ShareLimits(4000, 1L << 20, 1L << 20), () => time);
        ShareCreated Share(string from, char fill, int size) =>
            store.Create(new ShareRequest("A song", "Koda", string.Empty, "1m", true, "song.amplet"), [("song.amplet", Encoding.ASCII.GetBytes(new string(fill, size)), false)], from, "test", "c");
        Share(ip, 'a', 1000);
        time = time.AddDays(15);
        store.Maintain();   // the address loses its last part
        Assert.Throws<LiteRejectedException>(() => Share(ip, 'b', 100));
        Share(other, 'c', 100);
    }
}
