using Ample.Audio.Streaming;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The live twin of a plugin effect (B4): delay and level of the output, bypass, failure, key, reset, tail and the words of a refusal.
/// Each test fails on main: <c>PluginLiveEffect</c> and <c>PluginEffectLiveRules</c> do not exist there.
/// </summary>
public sealed class PluginLiveEffectTests
{
    private const int Latency = 100;

    private static PluginLiveSession SessionOf(FakePluginEffectBlocks fake) => new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);

    private static float[] Constant(int frames, float value)
    {
        float[] audio = new float[frames * 2];
        Array.Fill(audio, value);
        return audio;
    }

    private static void WaitFor(Func<bool> done)
    {
        Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");
    }

    [Fact]
    public void The_delay_is_the_plugins_latency_plus_the_look_ahead_of_the_live_buffer()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency, tail: 4410));
        using PluginLiveEffect effect = new(session, floats: true);

        Assert.Equal(Latency + (PluginLiveEffect.JitterBlocks * PluginLiveEffect.Block), effect.LatencyFrames);
        Assert.Equal(4410, effect.TailFrames);
        Assert.Equal("plugin-effect", effect.BlockType);
        Assert.True(effect.GivesFloat);
    }

    [Fact]
    public void The_output_is_what_the_plugin_made_of_the_input_in_time_with_the_take()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true);
        float[] first = Constant(2048, 0.8f);
        effect.ProcessFloat(first, 2048, 0);
        WaitFor(() => effect.ProducedFrames >= 1792);

        float[] second = Constant(2048, 0f);
        effect.ProcessFloat(second, 2048, 2048);

        // the take frame t of this block is input frame t - 768 + 768 = t of the first push: the plugin says input[t - latency] * gain
        Assert.Equal(0.4f, second[0], 4);
        Assert.Equal(0.4f, second[(511) * 2 + 1], 4);
        Assert.Equal(0f, first[0]);   // nothing was made yet for the first frames: the block is silent, never late
    }

    [Fact]
    public void Bypass_gives_the_input_back_delayed_by_the_same_frames_so_the_chain_stays_in_time()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency));
        using PluginLiveEffect effect = new(session, floats: true) { Bypass = true };
        effect.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        float[] second = Constant(2048, 0f);

        effect.ProcessFloat(second, 2048, 2048);

        int delay = effect.LatencyFrames;
        Assert.Equal(0.8f, second[0]);
        Assert.Equal(0.8f, second[(delay - 1) * 2], 4);
        Assert.Equal(0f, second[delay * 2]);
    }

    [Fact]
    public void A_plugin_that_fails_leaves_the_input_delayed_and_marks_the_effect_failed()
    {
        FakePluginEffectBlocks fake = new(Latency) { BreakNext = true };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.Failed);
        float[] second = Constant(1024, 0f);

        effect.ProcessFloat(second, 1024, 1024);

        Assert.Equal(PluginSessionState.Failed, session.State);
        // the input of 1024 - 868 frames ago, not silence and not the broken output; the first milliseconds are a crossfade (B7)
        Assert.Equal(0.8f, second[(PluginLiveEffectCore.CrossfadeFrames + 10) * 2]);
    }

    [Fact]
    public void The_key_of_the_block_reaches_the_plugin()
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: false);
        int[] audio = new int[1024];
        int[] key = new int[1024];
        Array.Fill(key, 16384);

        effect.Process(audio, key, 512, 0);
        WaitFor(() => effect.ProducedFrames >= PluginLiveEffect.Block);

        Assert.Equal(0.5f, fake.Keys[0][0]);
        Assert.Equal(0.5f, fake.Keys[0][1]);
    }

    // the chain asks for floats only from a twin that hears its key as floats too (IFloatKeyedStreamingEffect): without that the key of a float block was lost
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_that_ended_is_silent_from_there_in_floats_and_in_steps(bool floats)
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats) { KeyFrames = 300 };

        if (floats)
        {
            IFloatKeyedStreamingEffect keyed = Assert.IsAssignableFrom<IFloatKeyedStreamingEffect>(effect);
            Assert.True(keyed.TakesFloat(true));
            keyed.ProcessFloat(new float[512], Constant(256, 0.5f), 256, 0);
            keyed.ProcessFloat(new float[512], Constant(256, 0.5f), 256, 256);
        }
        else
        {
            int[] key = new int[512];
            Array.Fill(key, 16384);
            effect.Process(new int[512], key, 256, 0);
            effect.Process(new int[512], key, 256, 256);
        }

        WaitFor(() => effect.ProducedFrames >= 512);
        float[] heard = [.. fake.Keys[0], .. fake.Keys[1]];
        Assert.All(heard[..600], v => Assert.Equal(0.5f, v));
        Assert.All(heard[600..1024], v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Sixteen_bit_steps_go_through_the_plugin_and_come_back_rounded_to_a_step()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency, gain: 0.5));
        using PluginLiveEffect effect = new(session, floats: false);
        int[] first = new int[4096];
        Array.Fill(first, 20000);
        effect.Process(first, 2048);
        WaitFor(() => effect.ProducedFrames >= 1792);
        int[] second = new int[4096];

        effect.Process(second, 2048);

        Assert.Equal(10000, second[0]);
        Assert.Equal(10000, second[(511 * 2) + 1]);
        Assert.False(effect.GivesFloat);
    }

    [Fact]
    public void A_seek_makes_the_plugin_forget_and_starts_the_stream_again_from_the_new_place()
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true);
        effect.ProcessFloat(Constant(1024, 0.8f), 1024, 0);
        WaitFor(() => effect.ProducedFrames >= 512);

        effect.Reset();

        WaitFor(() => fake.Resets >= 1);
        float[] after = Constant(1024, 0f);
        effect.ProcessFloat(after, 1024, 50000);
        Assert.All(after, v => Assert.Equal(0f, v));   // nothing of the old place comes out at the new one
    }

    [Fact]
    public void The_effect_never_ends_the_session_it_borrows()
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        PluginLiveEffect effect = new(session, floats: true);

        effect.Dispose();

        Assert.False(fake.Disposed);
        Assert.NotEqual(PluginSessionState.Disposed, session.State);
    }

    [Fact]
    public void A_plugin_that_is_missing_or_too_late_for_the_chain_is_refused_with_a_reason_and_the_take_plays()
    {
        Assert.Equal("the plugin vendor.reverb is not installed, its take plays", PluginEffectLiveRules.Refusal(false, "vendor.reverb", 0, 100000, 44100));
        Assert.Null(PluginEffectLiveRules.Refusal(true, "vendor.reverb", 4410, 4410, 44100));
        Assert.Equal("latency 100 ms over the budget, its take plays", PluginEffectLiveRules.Refusal(true, "vendor.reverb", 8820, 4410, 44100));
    }
}
