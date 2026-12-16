using Ample.Audio.Engine;

namespace Ample.Core.Tests;

public sealed class GmChannelCacheTests
{
    [Fact]
    public void A_channel_that_was_rendered_is_found_again_as_a_copy_and_an_unknown_key_is_a_miss()
    {
        GmChannelCache.Clear();
        byte[] take = [1, 2, 3, 4];
        GmChannelCache.Put("channel-a", take);
        take[0] = 99;   // the cache holds its own copy

        Assert.True(GmChannelCache.TryGet("channel-a", out byte[]? found));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, found);
        Assert.False(GmChannelCache.TryGet("channel-b", out _));
        GmChannelCache.Clear();
        Assert.False(GmChannelCache.TryGet("channel-a", out _));
    }
}
