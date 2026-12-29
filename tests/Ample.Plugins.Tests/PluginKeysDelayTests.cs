using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The setting "Plugin delay on the keys" (PLA-18): it counts at once, for the keys only, and Safe mode goes before it.</summary>
[Collection("ProcessWide")]
public sealed class PluginKeysDelayTests : IDisposable
{
    private const int Rate = 44100;

    public void Dispose() => PluginSharedKeys.ShortDelay = false;

    private static bool Until(Func<bool> done) => SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20));

    [Fact]
    public void The_keys_that_share_the_plugin_take_it_at_once_and_go_back()
    {
        using PluginLiveSession session = new(new PluginSessionKey("delay", "lead", "fake", "1", "1"), new FakePluginInstrumentBlocks(auxCount: 0));
        using PluginSharedKeys keys = new("delay", "lead", _ => session, Rate, 256), safe = new("delay", "lead", _ => session, Rate, 0);
        Assert.True(Until(() => keys.IsReady && safe.IsReady));
        Assert.Equal((384, 8192), (keys.DelayFrames, safe.DelayFrames));
        PluginSharedKeys.ShortDelay = true;
        Assert.True(Until(() => keys.DelayFrames <= 192), "the short delay did not come");
        PluginSharedKeys.ShortDelay = false;
        Assert.True(Until(() => keys.DelayFrames >= 256), "the normal delay did not come back");
        Assert.Equal(8192, safe.DelayFrames);
    }

    [Theory]
    [InlineData(256, 64)]   // the copy of the keys
    [InlineData(0, 128)]    // a twin of the song
    public void The_copy_of_the_keys_takes_it_and_the_song_does_not(int keysDevice, int block)
    {
        PluginSharedKeys.ShortDelay = true;
        using FakePluginBlocks fake = new(gated: false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], 1 << 22, deviceBufferFrames: 256);
        twin.PlaysKeys(keysDevice);
        float[] sound = new float[256];
        int rounds = 0;
        Assert.True(Until(() =>
        {
            twin.RenderFloat(sound, 128, 2);
            return ++rounds > 50 && fake.Calls[^1].Frames == block;
        }));
    }
}
