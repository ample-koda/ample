using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The extra outputs (out2 to out5) of a live plugin effect: rings next to the main ring, readers that never run the plugin, a driver that can leave, a seek, and the
/// reason a missing bus gives. Each test waits for the pump through the produced frames, never a sleep.
/// </summary>
public sealed class PluginLiveAuxTests
{
    private const int Latency = 100;

    private static PluginLiveSession SessionOf(FakePluginEffectBlocks fake) => new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);

    private static float[] Constant(int frames, float value)
    {
        float[] audio = new float[frames * 2];
        Array.Fill(audio, value);
        return audio;
    }

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    // two blocks of 2048 frames: the first is pushed and processed, the second is read; the main output of the second block is 0.4 (input 0.8, gain 0.5)
    private static void Feed(PluginLiveEffect driver)
    {
        driver.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        WaitFor(() => driver.ProducedFrames >= 2048);
    }

    [Fact]
    public void An_extra_output_is_the_aux_of_the_same_frame_as_the_main_output_with_the_same_delay()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5) { AuxCount = 2, AuxGain = 0.25 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect out2 = new(session, floats: true, output: "out2");
        using PluginLiveEffect out3 = new(session, floats: true, output: "out3");
        Feed(main);

        float[] audio = Constant(2048, 0f), second = Constant(2048, 0f), third = Constant(2048, 0f);
        main.ProcessFloat(audio, 2048, 2048);
        out2.ProcessFloat(second, 2048, 2048);
        out3.ProcessFloat(third, 2048, 2048);

        Assert.Equal(0.4f, audio[0], 4);
        for (int i = 0; i < 512; i++)
        {
            // the same frames as the main output, scaled by what the plugin does to each bus (delayed input times 0.25, times the bus number)
            Assert.Equal(audio[i * 2] * 0.5f, second[i * 2], 4);
            Assert.Equal(audio[(i * 2) + 1] * 0.5f, second[(i * 2) + 1], 4);
            Assert.Equal(audio[i * 2], third[i * 2], 4);
        }

        Assert.Equal(0.2f, second[0], 4);
        Assert.Equal(0.4f, third[0], 4);
    }

    [Fact]
    public void A_reader_never_runs_the_plugin_or_feeds_the_input_again()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        Feed(main);
        WaitFor(() => main.ProducedFrames >= 2048);

        reader.ProcessFloat(Constant(2048, 0.8f), 2048, 2048);
        reader.ProcessFloat(Constant(2048, 0.8f), 2048, 4096);

        Assert.True(main.IsDriver);
        Assert.False(reader.IsDriver);
        Assert.Equal(8, fake.Events.Count);   // 2048 frames of the driver in blocks of 256, once; the reader's input is not sent
        Assert.Equal(2048, main.ProducedFrames);
        Assert.Equal(2048, reader.ProducedFrames);
    }

    [Fact]
    public void A_reader_gives_silence_and_counts_a_miss_for_a_place_that_was_not_made()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        Feed(main);
        float[] far = Constant(256, 0.7f);

        reader.ProcessFloat(far, 256, 900000);

        Assert.All(far, v => Assert.Equal(0f, v));
        Assert.True(reader.Misses >= 256);
    }

    [Fact]
    public void After_a_seek_the_reader_is_silent_until_the_new_place_is_made_and_then_follows_it()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        Feed(main);
        main.Reset();
        main.SetPlace(50000);
        float[] early = Constant(256, 0.7f);

        reader.ProcessFloat(early, 256, 54096);   // a place the new stream has not made yet

        Assert.All(early, v => Assert.Equal(0f, v));   // nothing of the old place, no exception
        Assert.True(reader.Misses >= 256);
        main.ProcessFloat(Constant(2048, 0.8f), 2048, 50000);
        WaitFor(() => main.ProducedFrames >= 1792);
        float[] later = Constant(2048, 0f);
        reader.ProcessFloat(later, 2048, 52048);
        Assert.Equal(0.2f, later[0], 4);   // delayed input 0.8 times 0.25
    }

    [Fact]
    public void A_reader_after_a_loop_reads_the_lap_that_is_in_the_ring_and_not_the_first_lap()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        main.ProcessFloat(Constant(2048, 0.2f), 2048, 0);
        WaitFor(() => main.ProducedFrames >= 2048);
        main.Wrapped(1024);   // the take looped: the next frames stand for take frame 1024 on
        main.ProcessFloat(Constant(2048, 0.8f), 2048, 1024);
        WaitFor(() => main.ProducedFrames >= 4096);
        float[] lap2 = Constant(256, 0f);

        // take frame 2048 exists in both laps (index 2048 of lap 1, index 3072 of lap 2); the reader's own chain went round the loop too: it gets the lap in
        // progress, input 0.8 times 0.25 (lap 1 would give 0.05)
        reader.Wrapped(1024);
        reader.ProcessFloat(lap2, 256, 2048);

        Assert.Equal(0.2f, lap2[0], 4);
        Assert.Equal(0.2f, lap2[255 * 2], 4);
    }

    [Fact]
    public void A_reader_that_has_not_gone_round_the_loop_yet_reads_the_lap_before()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        main.ProcessFloat(Constant(2048, 0.2f), 2048, 0);
        WaitFor(() => main.ProducedFrames >= 2048);
        main.Wrapped(1024);
        main.ProcessFloat(Constant(2048, 0.8f), 2048, 1024);
        WaitFor(() => main.ProducedFrames >= 4096);
        float[] lap1 = Constant(256, 0f);

        // the reader's chain is behind: it has not reached the loop point, so take frame 2048 is the first lap's (input 0.2 times 0.25)
        reader.ProcessFloat(lap1, 256, 2048);

        Assert.Equal(0.05f, lap1[0], 4);
    }

    [Fact]
    public void A_block_the_pump_makes_after_the_second_loop_still_gets_the_place_of_its_own_lap()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5);
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffectCore core = new(session, 0, null, null);
        float[] block = Constant(2048, 0.5f);
        core.Move(block, default, 2048);   // lap 0: input frames 0 to 2047
        core.Wrapped(1024);
        core.Move(Constant(2048, 0.5f), default, 2048);   // lap 1: input frames 2048 to 4095 stand for take frames 1024 on
        core.Wrapped(1024);   // lap 2 from input frame 4096 on

        // the pump is behind the input: blocks of lap 1 are made after the second loop, and must stand for their own lap, not for lap 0
        Assert.Equal(1024, core.PlaceOf(2048));
        Assert.Equal(2048, core.PlaceOf(3072));
        Assert.Equal(1024, core.PlaceOf(4096));
        Assert.Equal(512, core.PlaceOf(512));
    }

    [Fact]
    public void After_three_laps_a_reader_reads_the_lap_its_own_chain_is_in()
    {
        FakePluginEffectBlocks fake = new(Latency, gain: 0.5) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        main.ProcessFloat(Constant(2048, 0.2f), 2048, 0);
        WaitFor(() => main.ProducedFrames >= 2048);
        main.Wrapped(1024);
        main.ProcessFloat(Constant(2048, 0.5f), 2048, 1024);
        WaitFor(() => main.ProducedFrames >= 4096);
        main.Wrapped(1024);
        main.ProcessFloat(Constant(2048, 0.8f), 2048, 1024);
        WaitFor(() => main.ProducedFrames >= 6144);
        float[] second = Constant(256, 0f), third = Constant(256, 0f);

        // take frame 2048 is in the second and the third lap (and its stamp is in the ring for both): the reader reads the lap of its own chain
        reader.Wrapped(1024);
        reader.ProcessFloat(second, 256, 2048);
        reader.Wrapped(1024);
        reader.ProcessFloat(third, 256, 2048);

        Assert.Equal(0.125f, second[0], 4);   // lap 1: input 0.5 times 0.25; a rule that holds for the first loop only would give the third lap's 0.2
        Assert.Equal(0.2f, third[0], 4);   // lap 2: input 0.8 times 0.25
    }

    [Fact]
    public void When_the_driver_leaves_a_reader_takes_over_and_the_plugin_still_runs_each_block_once()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        Feed(main);
        WaitFor(() => main.ProducedFrames >= 2048);

        main.Dispose();
        reader.ProcessFloat(Constant(2048, 0.8f), 2048, 2048);
        WaitFor(() => reader.ProducedFrames >= 4096);

        Assert.True(reader.IsDriver);
        Assert.False(reader.Stopped);
        Assert.False(fake.Disposed);
        Assert.Equal(16, fake.Events.Count);   // 4096 frames in blocks of 256, each once
    }

    [Fact]
    public void The_last_twin_that_leaves_ends_the_pump_and_not_before()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        PluginLiveEffect main = new(session, floats: true);
        PluginLiveEffect reader = new(session, floats: true, output: "out2");

        main.Dispose();
        Assert.False(reader.Stopped);
        reader.Dispose();

        Assert.True(reader.Stopped);
        Assert.False(fake.Disposed);   // the session is borrowed
    }

    [Fact]
    public void A_twin_that_only_reads_out2_drives_the_plugin_and_gives_that_output()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect only = new(session, floats: true, output: "out2");
        only.ProcessFloat(Constant(2048, 0.8f), 2048, 0);
        WaitFor(() => only.ProducedFrames >= 1792);
        float[] second = Constant(2048, 0f);

        only.ProcessFloat(second, 2048, 2048);

        Assert.True(only.IsDriver);
        Assert.Equal(0.2f, second[0], 4);
    }

    [Fact]
    public void A_bypassed_or_stopped_plugin_gives_silence_on_an_extra_output()
    {
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        using PluginLiveSession session = SessionOf(fake);
        using PluginLiveEffect main = new(session, floats: true);
        using PluginLiveEffect reader = new(session, floats: true, output: "out2");
        Feed(main);
        float[] heard = Constant(2048, 0f);
        reader.ProcessFloat(heard, 2048, 2048);
        Assert.Contains(heard, v => v != 0f);   // the same read with the plugin on is not silent: the check below means something

        main.Bypass = true;
        float[] bypassed = Constant(2048, 0f);
        reader.ProcessFloat(bypassed, 2048, 2048);

        Assert.All(bypassed, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Two_sessions_with_one_key_text_do_not_share_a_core()
    {
        // the sessions of two projects can carry the same block and plugin names: what is shared is the running plugin (the session object), never the key text
        using PluginLiveSession one = SessionOf(new FakePluginEffectBlocks(Latency));
        using PluginLiveSession two = SessionOf(new FakePluginEffectBlocks(Latency));
        using PluginLiveEffect first = new(one, floats: true);
        using PluginLiveEffect second = new(two, floats: true);

        Assert.True(first.IsDriver);
        Assert.True(second.IsDriver);
    }

    [Fact]
    public void A_plugin_with_fewer_outputs_than_the_link_names_gives_a_reason_and_one_that_has_it_gives_none()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-aux-" + Guid.NewGuid().ToString("N"));
        FakePluginEffectBlocks fake = new(Latency) { AuxCount = 1 };
        try
        {
            PluginLiveSessions.For(root).Acquire(new PluginSessionKey(root, "verb", "vendor.reverb", "1.0", "in:2,out:2"), () => fake);

            Assert.Null(PluginEffectLiveRules.AuxRefusal(root, "verb", "out2"));
            Assert.Null(PluginEffectLiveRules.AuxRefusal(root, "verb", "audio"));
            string? why = PluginEffectLiveRules.AuxRefusal(root, "verb", "out3");
            Assert.NotNull(why);
            Assert.Contains("out3", why, StringComparison.Ordinal);
            Assert.Contains("2 output bus", why, StringComparison.Ordinal);
            Assert.Contains("plays from its take", why, StringComparison.Ordinal);
            Assert.NotNull(PluginEffectLiveRules.AuxRefusal(root, "verb", "out9"));
        }
        finally
        {
            PluginLiveSessions.Forget(root);
        }
    }

    [Fact]
    public void An_output_name_the_plugin_cannot_have_is_refused_when_the_twin_is_made()
    {
        using PluginLiveSession session = SessionOf(new FakePluginEffectBlocks(Latency));

        Assert.Throws<ArgumentOutOfRangeException>(() => new PluginLiveEffect(session, floats: true, output: "out6"));
        Assert.Equal(4, PluginLiveEffect.BusOf("out5"));
        Assert.Equal(0, PluginLiveEffect.BusOf("audio"));
        Assert.Null(PluginLiveEffect.BusOf("out1"));
    }
}
