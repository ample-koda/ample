using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The list of the plugin blocks that play live: a twin is in it until it ends, and the list keeps none alive.</summary>
public sealed class PluginLiveCountsTests
{
    private sealed class Twin(long underruns) : IPluginCounts
    {
        public bool Ended { get; set; }

        public PluginLiveCount CountsOf(string block) => new(block, underruns, 1, 2, 3);
    }

    [Fact]
    public void A_twin_is_shown_until_it_ends()
    {
        string a = "a" + Guid.NewGuid().ToString("N"), b = "b" + Guid.NewGuid().ToString("N");
        Twin first = new(5), second = new(6);
        PluginLiveCounts.Add(b, second);
        PluginLiveCounts.Add(a, first);
        Assert.Equal([new PluginLiveCount(a, 5, 1, 2, 3), new PluginLiveCount(b, 6, 1, 2, 3)], PluginLiveCounts.Now.Where(r => r.Block == a || r.Block == b));
        first.Ended = true;
        Assert.Equal([b], PluginLiveCounts.Now.Where(r => r.Block == a || r.Block == b).Select(r => r.Block));
        GC.KeepAlive(second);
    }
}
