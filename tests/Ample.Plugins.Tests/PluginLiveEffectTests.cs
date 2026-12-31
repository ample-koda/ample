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

    private static double[] Sent(FakePluginEffectBlocks fake, string key) =>
        [.. fake.Events.SelectMany(e => e).Where(e => (string?)e!["type"] == "param" && (string?)e["id"] == key).Select(e => (double)e!["value"]!)];

    // Pins: an effect takes its new values where the song is played, and waited there for a lock that the window's thread holds
    [Fact]
    public void New_values_do_not_wait_for_a_turn_in_the_window()
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.1, ["size"] = 0.5 });
        using PluginLiveEffect fresh = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.3, ["size"] = 0.5 });
        using ManualResetEventSlim held = new(), go = new();
        session.BeforeSend = () =>
        {
            session.BeforeSend = null;
            held.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        Thread window = new(() => session.WindowEdited("other", 0.9, "change"));
        window.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(20)));
        bool taken = false;
        Thread audio = new(() => taken = effect.TryRetune(fresh));
        audio.Start();
        bool through = audio.Join(TimeSpan.FromSeconds(5));
        go.Set();
        audio.Join();
        window.Join();
        Assert.True(through, "the thread that plays waited for the window");
        Assert.True(taken);

        effect.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        WaitFor(() => effect.ProducedFrames >= 1792);
        Assert.Equal([0.3], Sent(fake, "mix"));
        Assert.Empty(Sent(fake, "size"));   // it did not change
    }

    // what the window or a state brought after the new values stays
    [Theory]
    [InlineData("nothing", 0.3)]
    [InlineData("window", 0.7)]
    [InlineData("again", 0.4)]
    public void The_newest_value_is_the_one_the_plugin_ends_on(string after, double last)
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.1 });
        using PluginLiveEffect fresh = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.3 });
        using PluginLiveEffect newer = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.4 });
        Assert.True(effect.TryRetune(fresh));
        if (after == "window") session.WindowEdited("mix", 0.7, "change");
        if (after == "again") Assert.True(effect.TryRetune(newer));
        effect.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        WaitFor(() => effect.ProducedFrames >= 1792);
        Assert.Equal(last, Sent(fake, "mix")[^1]);
    }

    // the text of the song is older than a turn in the window until that turn is written: an edit of something else does not put the old value back
    [Fact]
    public void An_older_value_that_a_turn_in_the_window_went_over_is_not_sent_by_the_next_edit()
    {
        FakePluginEffectBlocks fake = new(Latency);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect effect = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.1, ["size"] = 0.5 });
        using PluginLiveEffect fresh = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.3, ["size"] = 0.5 });
        using PluginLiveEffect other = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = 0.3, ["size"] = 0.8 });
        Assert.True(effect.TryRetune(fresh));
        session.WindowEdited("mix", 0.7, "change");
        effect.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        WaitFor(() => effect.ProducedFrames >= 1792);
        Assert.True(effect.TryRetune(other));
        effect.ProcessFloat(Constant(2048, 0.8f), 2048, 2048);
        WaitFor(() => effect.ProducedFrames >= 3840);
        Assert.Equal([0.7], Sent(fake, "mix"));
        Assert.Equal([0.8], Sent(fake, "size"));
    }

    // a plugin that plays nothing takes nothing: only the newest values of each twin wait
    [Fact]
    public void Values_that_nobody_takes_do_not_pile_up()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency) { AuxCount = 1 });
        using PluginLiveEffect one = new(session, floats: true), two = new(session, floats: true, output: "out2");
        for (int i = 0; i < 50; i++)
        {
            using PluginLiveEffect fresh = new(session, floats: true, values: new Dictionary<string, double> { ["mix"] = i }), aux = new(session, floats: true, output: "out2");
            Assert.True(one.TryRetune(fresh));
            Assert.True(two.TryRetune(aux));
        }

        Assert.Equal(2, one.WaitingRetunes);
    }
}
