using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The sequence number of the frame stamps of a plugin effect core: a reader refuses a slot the pump is writing or reuses between the reader's two reads.
/// The writer is put in the gap through <c>StampTestHook</c>, so no test depends on timing.
/// </summary>
public sealed class PluginLiveStampTests
{
    private const int Frames = 2048;
    private const long TakeFrame = 500;   // in block 1 of the ring (frames 256 to 511), which stands for take frames 256 on

    private static PluginLiveEffectCore Made(PluginLiveSession session)
    {
        PluginLiveEffectCore core = new(session, 0, null, null);
        float[] audio = new float[Frames * 2];
        Array.Fill(audio, 0.5f);
        core.Move(audio, default, Frames);
        Assert.True(SpinWait.SpinUntil(() => core.Produced >= Frames, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");
        return core;
    }

    private static PluginLiveSession SessionOf(FakePluginEffectBlocks fake) =>
        new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);

    [Fact]
    public void A_quiet_slot_is_accepted()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(100, gain: 0.5));
        using PluginLiveEffectCore core = Made(session);
        int calls = 0;
        core.StampTestHook = _ => calls++;

        Assert.True(core.TryIndexOf(TakeFrame, out long index));

        Assert.Equal(TakeFrame, index);
        Assert.Equal(1, calls);   // the seam is on the path of the read
    }

    [Fact]
    public void A_slot_the_pump_rewrites_between_the_two_reads_is_refused()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(100, gain: 0.5));
        using PluginLiveEffectCore core = Made(session);
        // the pump reuses block 1 for a later lap of the ring: another index and another take frame in the same slot
        core.StampTestHook = _ =>
        {
            core.StampTestHook = null;
            core.PublishStamp(256 + (1 << 16), 9000);
        };

        bool found = core.TryIndexOf(TakeFrame, out _);

        Assert.False(found);
    }

    [Fact]
    public void A_slot_the_pump_is_writing_is_refused_until_it_is_done()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(100, gain: 0.5));
        using PluginLiveEffectCore core = Made(session);
        core.OpenStamp(1);

        Assert.False(core.TryIndexOf(TakeFrame, out _));

        core.CloseStamp(1);   // the pair is unchanged, so the same read now agrees with it
        Assert.True(core.TryIndexOf(TakeFrame, out long index));
        Assert.Equal(TakeFrame, index);
    }
}
