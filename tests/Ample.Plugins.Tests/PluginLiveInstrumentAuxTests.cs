using Ample.Audio.Streaming;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The extra outputs (out2 to out5) of a live plugin instrument: aux rings next to the main ring, a reader that never runs the plugin, a driver shared through the hub,
/// a seek, a plugin that stopped, and the reason a missing bus gives. Each test waits for the pump through the produced frames, never a sleep.
/// </summary>
[Collection("Plugin live instrument hooks (process-wide statics)")]
public sealed class PluginLiveInstrumentAuxTests
{
    private const int Length = 1 << 22;
    private const int Latency = 100;

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    private static PluginLiveInstrumentHub.Key KeyOf() => new("song-" + Guid.NewGuid().ToString("N"), "lead", "vendor.synth", "notes");

    // the plugin thread is there and has asked for a block: a driver that is let go before that never opens its plugin, so there is nothing to end either
    private static void WaitForPlugin(FakePluginInstrumentBlocks fake) => WaitFor(() => fake.Blocks > 0);

    // a main twin registered as the owner of its driver, as MakeTwin does
    private static (PluginLiveInstrument Driver, PluginLiveInstrumentHub.Entry Entry) Owner(
        FakePluginInstrumentBlocks fake, PluginLiveInstrumentHub.Key key, List<(int At, bool On, int Note, int Velocity)>? events = null)
    {
        PluginLiveInstrument driver = PluginLiveInstrument.Over("fake", _ => fake, events ?? [], Length);
        driver.RestartClock = new FakeClock();
        driver.Entry = PluginLiveInstrumentHub.Register(key, driver);
        WaitForPlugin(fake);
        return (driver, driver.Entry!);
    }

    private static PluginLiveInstrumentAux Reader(PluginLiveInstrumentHub.Key key, int bus)
    {
        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => throw new InvalidOperationException("a driver is there"));
        Assert.NotNull(entry);
        return new PluginLiveInstrumentAux(entry, bus);
    }

    [Fact]
    public void A_reader_gives_the_aux_of_the_same_take_frame_as_the_main_output()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 2, Latency);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        using PluginLiveInstrumentAux out2 = Reader(key, 0);
        using PluginLiveInstrumentAux out3 = Reader(key, 1);
        try
        {
            WaitFor(() => driver.ProducedFrames >= 2048);
            float[] main = new float[1024 * 2], second = new float[1024 * 2], third = new float[1024 * 2];

            driver.RenderFloat(main, 1024, 2);
            out2.RenderFloat(second, 1024, 2);
            out3.RenderFloat(third, 1024, 2);

            Assert.True(main[2000] != 0f, "the main output has the signal the aux is compared with");
            for (int i = 0; i < 1024 * 2; i++)
            {
                Assert.Equal(main[i] * 0.5f, second[i], 5);   // bus 1 of the fake: the main value times 0.5
                Assert.Equal(main[i], third[i], 5);   // bus 2: times 1
            }
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void The_plugin_runs_once_for_the_main_twin_and_its_readers()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 2, gated: true);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        using PluginLiveInstrumentAux out2 = Reader(key, 0);
        using PluginLiveInstrumentAux out3 = Reader(key, 1);
        try
        {
            fake.Let(4);
            WaitFor(() => driver.ProducedFrames >= 4 * 512);
            float[] buffer = new float[512 * 2];

            driver.RenderFloat(buffer, 512, 2);
            out2.RenderFloat(buffer, 512, 2);
            out3.RenderFloat(buffer, 512, 2);
            out2.RenderFloat(buffer, 512, 2);

            // the pump asked for the 4 blocks it was let have and is held on the fifth: readers that ran the plugin would have asked for more
            WaitFor(() => fake.Blocks >= 5);
            Assert.Equal(5, fake.Blocks);
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void A_reader_alone_moves_the_driver_so_frames_come_without_a_main_twin()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        // the reader made the driver and owns it: no main twin, so the reader paces it
        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => PluginLiveInstrument.Over("fake", _ => fake, [], Length));
        Assert.NotNull(entry);
        PluginLiveInstrument driver = entry.Driver;
        using PluginLiveInstrumentAux out2 = new(entry, 0);
        {
            float[] buffer = new float[4096 * 2];
            for (int k = 0; k < 10; k++)
            {
                WaitFor(() => driver.ProducedFrames >= out2.Position + 4096);
                out2.RenderFloat(buffer, 4096, 2);
            }

            Assert.Equal(40960, out2.Position);
            Assert.Equal(40960, driver.Position);   // nobody rendered the main output: only the reader moved the driver
            WaitFor(() => driver.ProducedFrames >= 40960 + 8192);   // and the pump kept its lead ahead of it
            Assert.Contains(buffer, v => v != 0f);
        }
    }

    [Fact]
    public void A_plugin_without_that_bus_has_none_and_the_rule_gives_the_reason()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        try
        {
            // no driver of that block: nothing is known, the twin decides (the pump may already have run for the block below, so this is not asked of it)
            Assert.Null(PluginInstrumentLiveRules.AuxRefusal(key.Root, "no-such-block", "out5"));
            WaitFor(() => driver.AuxKnown);

            Assert.Equal(1, driver.AuxBuses);
            Assert.Null(PluginInstrumentLiveRules.AuxRefusal(key.Root, key.Block, "out2"));
            Assert.Null(PluginInstrumentLiveRules.AuxRefusal(key.Root, key.Block, "audio"));
            string? why = PluginInstrumentLiveRules.AuxRefusal(key.Root, key.Block, "out3");
            Assert.NotNull(why);
            Assert.Contains("out3", why, StringComparison.Ordinal);
            Assert.Contains("2 output bus", why, StringComparison.Ordinal);
            Assert.Contains("plays from its take", why, StringComparison.Ordinal);
            Assert.NotNull(PluginInstrumentLiveRules.AuxRefusal(key.Root, key.Block, "out9"));
        }
        finally
        {
            driver.Dispose();
        }

        FakePluginInstrumentBlocks none = new(auxCount: 0);
        PluginLiveInstrumentHub.Key other = KeyOf();
        (PluginLiveInstrument plain, _) = Owner(none, other);
        try
        {
            WaitFor(() => plain.AuxKnown);
            Assert.Equal(0, plain.AuxBuses);
            Assert.NotNull(PluginInstrumentLiveRules.AuxRefusal(other.Root, other.Block, "out2"));
        }
        finally
        {
            plain.Dispose();
        }
    }

    [Fact]
    public void A_seek_that_restarts_the_main_twin_and_a_reader_restarts_the_plugin_once_and_the_frames_follow()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key, [(0, true, 60, 100)]);
        using PluginLiveInstrumentAux out2 = Reader(key, 0);
        try
        {
            WaitFor(() => driver.ProducedFrames >= 2048);
            float[] buffer = new float[512 * 2];
            driver.RenderFloat(buffer, 512, 2);
            out2.RenderFloat(buffer, 512, 2);

            driver.Restart();
            out2.Restart();   // the same seek: the driver is at 0 already, a second restart would drop what it makes

            Assert.Equal(1, driver.RestartsAsked);
            Assert.Equal(0, out2.Position);
            WaitFor(() => fake.NoteOns >= 2);   // the note at frame 0 is sent again: the plugin started over
            WaitFor(() => driver.ProducedFrames >= 1024);
            float[] main = new float[512 * 2], second = new float[512 * 2];
            driver.RenderFloat(main, 512, 2);
            out2.RenderFloat(second, 512, 2);
            Assert.Equal(2, fake.NoteOns);
            for (int i = 0; i < 512 * 2; i++) Assert.Equal(main[i] * 0.5f, second[i], 5);
            Assert.Contains(second, v => v != 0f);
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void A_reader_of_a_driver_that_stopped_gives_silence_counts_misses_and_does_not_throw()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1, gated: true);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        using PluginLiveInstrumentAux out2 = Reader(key, 0);
        try
        {
            fake.Let(4);
            WaitFor(() => driver.ProducedFrames >= 4 * 512);
            float[] heard = new float[512 * 2];
            out2.RenderFloat(heard, 512, 2);
            Assert.Contains(heard, v => v != 0f);   // the same read with the plugin running is not silent: the check below means something

            fake.FailNext();
            fake.Let(1);   // the fifth block is held inside the plugin: it fails when it is let go
            WaitFor(() => driver.Failed);
            float[] buffer = new float[512 * 2];
            int before = driver.AuxMisses;
            Array.Fill(buffer, 1f);

            out2.RenderFloat(buffer, 512, 2);

            Assert.All(buffer, v => Assert.Equal(0f, v));
            Assert.True(driver.AuxMisses >= before + 512);
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void A_place_the_ring_does_not_hold_is_silence_and_counted()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        try
        {
            WaitFor(() => driver.ProducedFrames >= 2048);
            float[] far = new float[256 * 2];
            Array.Fill(far, 1f);

            driver.ReadAux(far, 256, 0, 900000);

            Assert.All(far, v => Assert.Equal(0f, v));
            Assert.Equal(256, driver.AuxMisses);
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void The_last_user_that_lets_go_ends_the_driver_once_and_the_main_twin_that_leaves_first_keeps_it_for_the_reader()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, PluginLiveInstrumentHub.Entry entry) = Owner(fake, key);
        PluginLiveInstrumentAux reader = Reader(key, 0);
        Assert.Equal(2, entry.Users);

        driver.Dispose();
        driver.Dispose();   // a second Dispose of the main twin lets go of nothing

        Assert.Equal(1, entry.Users);
        Assert.NotNull(PluginLiveInstrumentHub.FindFor(key.Root, key.Block));
        Assert.False(fake.Disposed);
        reader.Dispose();
        reader.Dispose();

        WaitFor(() => fake.Disposed);
        Assert.Equal(0, entry.Users);
        Assert.Equal(1, fake.DisposeCalls);
        Assert.Null(PluginLiveInstrumentHub.FindFor(key.Root, key.Block));
    }

    [Fact]
    public void A_reader_that_leaves_first_keeps_the_driver_for_the_main_twin()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, PluginLiveInstrumentHub.Entry entry) = Owner(fake, key);
        PluginLiveInstrumentAux reader = Reader(key, 0);

        reader.Dispose();

        Assert.Equal(1, entry.Users);
        Assert.False(fake.Disposed);
        driver.Dispose();
        WaitFor(() => fake.Disposed);
        Assert.Equal(1, fake.DisposeCalls);
    }

    [Fact]
    public void A_main_twin_that_comes_after_a_reader_takes_the_driver_the_reader_made_and_the_plugin_has_one_pump()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => PluginLiveInstrument.Over("fake", _ => fake, [], Length));
        Assert.NotNull(entry);
        WaitForPlugin(fake);
        entry.Driver.Entry = entry;

        PluginLiveInstrument? main = PluginLiveInstrumentHub.JoinAsOwner(key);

        Assert.NotNull(main);
        Assert.Same(entry.Driver, main);   // not a second driver: a second driver would run the same plugin on a second pump
        Assert.Equal(2, entry.Users);
        main.Dispose();   // the main twin lets go of its share only
        Assert.Equal(1, entry.Users);
        Assert.False(fake.Disposed);
        main.Dispose();   // a second Dispose of the same main twin is nothing
        Assert.Equal(1, entry.Users);
        entry.Release();
        WaitFor(() => fake.Disposed);
    }

    [Fact]
    public void A_main_twin_does_not_join_a_driver_another_main_twin_owns()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, PluginLiveInstrumentHub.Entry entry) = Owner(fake, key);

        Assert.True(driver.HasOwner);
        Assert.Null(PluginLiveInstrumentHub.JoinAsOwner(key));   // Pulse and Fuse at once, or a rebuilt chain: two players would seek one driver

        Assert.Equal(1, entry.Users);
        driver.Dispose();
        WaitFor(() => fake.Disposed);
    }

    [Fact]
    public void A_reader_does_not_seek_or_pace_a_driver_a_main_twin_owns()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        (PluginLiveInstrument driver, _) = Owner(fake, key);
        using PluginLiveInstrumentAux out2 = Reader(key, 0);
        try
        {
            WaitFor(() => driver.ProducedFrames >= 2048);
            float[] buffer = new float[512 * 2];
            driver.RenderFloat(buffer, 512, 2);
            long was = driver.Position;
            out2.RenderFloat(buffer, 512, 2);
            out2.RenderFloat(buffer, 512, 2);

            Assert.Equal(was, driver.Position);   // the reader reads ahead of the main twin, it does not move the driver's place
            out2.Restart();
            Assert.Equal(0, driver.RestartsAsked);   // only the main twin's chain restarts it
            Assert.Equal(0, out2.Position);
        }
        finally
        {
            driver.Dispose();
        }
    }

    [Fact]
    public void A_main_twin_for_other_notes_does_not_take_a_driver_made_for_the_old_notes()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();
        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => PluginLiveInstrument.Over("fake", _ => fake, [], Length));
        Assert.NotNull(entry);
        WaitForPlugin(fake);

        Assert.Null(PluginLiveInstrumentHub.JoinAsOwner(key with { Notes = "other notes" }));

        entry.Release();
        WaitFor(() => fake.Disposed);
    }

    [Fact]
    public void A_reader_that_finds_no_driver_makes_one_and_owns_it()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 1);
        PluginLiveInstrumentHub.Key key = KeyOf();

        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => PluginLiveInstrument.Over("fake", _ => fake, [], Length));

        Assert.NotNull(entry);
        WaitForPlugin(fake);
        Assert.Same(entry.Driver, PluginLiveInstrumentHub.FindFor(key.Root, key.Block));
        Assert.Equal(1, entry.Users);
        entry.Release();
        WaitFor(() => fake.Disposed);
        Assert.Null(PluginLiveInstrumentHub.FindFor(key.Root, key.Block));
        Assert.Null(PluginLiveInstrumentHub.Acquire(key, () => null));
    }

    [Fact]
    public void The_hooks_and_the_label_are_installed_and_a_link_to_an_extra_output_is_not_played_by_the_plain_check()
    {
        var twin = StreamingInstruments.ExtendedTwin;
        var aux = StreamingInstruments.ExtendedAuxTwin;
        IReadOnlyDictionary<string, string> labels = StreamingInstruments.ExtendedLabels;
        try
        {
            PluginLiveInstrument.Install();

            Assert.NotNull(StreamingInstruments.ExtendedAuxTwin);
            Assert.NotNull(StreamingInstruments.ExtendedTwin);
            Assert.Contains("plugin-instrument", StreamingInstruments.ExtendedLabels.Keys);
            Assert.Contains("plugin-instrument", StreamingInstruments.Types);
            Assert.True(StreamingInstruments.PlaysOutput("plugin-instrument", "audio"));
            // FuseChain asks PluginInstrumentLiveRules for these; the plain check keeps the planner and Pulse on the take
            Assert.False(StreamingInstruments.PlaysOutput("plugin-instrument", "out2"));
            Assert.True(StreamingInstruments.IsAuxOutput("out5"));
            Assert.False(StreamingInstruments.IsAuxOutput("out6"));
            Assert.False(StreamingInstruments.IsAuxOutput("audio"));
        }
        finally
        {
            StreamingInstruments.Extend(labels);
            StreamingInstruments.ExtendedTwin = twin;
            StreamingInstruments.ExtendedAuxTwin = aux;
        }
    }
}
