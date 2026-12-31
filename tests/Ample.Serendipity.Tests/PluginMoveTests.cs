using System.Text.Json.Nodes;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>What a plugin instrument plays in Live before it is heard again after a move of the playhead.</summary>
public sealed class PluginMoveTests
{
    private const int Rate = 44100;

    // Pins: after a move the plugin played the song from its start up to the place: 3 to 10 seconds of silence at 2:00 and 3:50 of a song of four minutes
    [Theory]
    [InlineData(10)]
    [InlineData(120)]
    [InlineData(230)]
    public void After_a_move_a_plugin_plays_at_most_a_second_before_it_is_heard(int second)
    {
        const long Length = 240L * Rate;
        long place = (long)second * Rate / 512 * 512;
        Counting plugin = new();
        // a note that sounds at the place, and one that ended long before it
        List<(int At, bool On, int Note, int Velocity)> notes = [(0, true, 40, 90), (Rate, false, 40, 0), ((int)place - Rate, true, 60, 100), ((int)place + Rate, false, 60, 0)];
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, notes, Length);
        InstrumentInput input = new(twin, Rate, 2);
        int[] into = new int[2 * 512];
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        input.Pull(into, 512);

        plugin.Forget();
        input.SeekTo(place);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames > place, 60_000), "the plugin did not get to the place");

        Assert.InRange(plugin.Frames, 1, Rate);
        Assert.Contains(plugin.Notes, n => n == 60);
        Assert.DoesNotContain(plugin.Notes, n => n == 40);
    }

    // the sound of the place is that of the place: each frame a plugin gives says which frame of the song it is
    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    public void After_a_move_the_sound_is_that_of_the_place(int latency)
    {
        Counting plugin = new(latency);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, [((60 * Rate) + 100, true, 64, 100)], 240L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        const long Place = (60L * Rate) + 37;   // not at the start of a block of the plugin
        Assert.True(twin.BeginAt(Place));
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= Place + 512 && twin.ProducedFrames < Place + 100_000, 20_000));
        float[] got = new float[2 * 512];
        twin.RenderFloat(got, 512, 2);
        Assert.Equal(63, Array.FindIndex(got, v => v != 0) / 2);   // the note begins at frame 100 of the minute
    }

    // Pins: a plugin that rings on was heard at the new place, and a controller that is moved later in the song kept its later value
    [Fact]
    public void After_a_move_back_nothing_of_the_later_place_is_left()
    {
        Counting plugin = new();
        List<(int At, int Number, int Value)> controllers = [(0, 7, 90), (30 * Rate, 1, 127)];
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, [], 240L * Rate, controllers: controllers);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        twin.BeginAt(60L * Rate);
        Assert.True(SpinWait.SpinUntil(() => plugin.Controllers.Contains((1, 127)), 20_000));
        int resets = plugin.Resets;
        plugin.Forget();
        twin.BeginAt(10L * Rate);
        Assert.True(SpinWait.SpinUntil(() => plugin.Controllers.Count >= 2, 20_000));
        Assert.Equal([(1, 0), (7, 90)], plugin.Controllers);
        Assert.Equal(resets + 1, plugin.Resets);
    }

    [Fact]
    public void A_move_into_what_was_made_ahead_plays_on_and_a_lap_does_not_clear_the_plugin()
    {
        Counting plugin = new();
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, [(4000, true, 64, 100)], 240L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        twin.BeginAt(4000);
        float[] got = new float[2 * 64];
        twin.RenderFloat(got, 64, 2);   // at once: nothing is waited for
        Assert.All(got, v => Assert.NotEqual(0, v));
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 4000 + 8192, 20_000));
        Assert.Equal((0, 1), (plugin.Resets, plugin.Notes.Count));
        twin.Restart();
        Assert.True(SpinWait.SpinUntil(() => plugin.Notes.Count == 2, 20_000));   // the lap begins again
        Assert.Equal(0, plugin.Resets);
    }

    // while a plugin that stopped is started again the clock goes on: that stretch was never made, so a move back into it is a move like any other
    [Fact]
    public void A_move_back_into_what_was_missed_while_the_plugin_was_gone_makes_it()
    {
        Counting first = new(), second = new();
        int starts = 0;
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => Interlocked.Increment(ref starts) == 1 ? first : second, [(100, true, 64, 100)], 240L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        first.Fails = true;
        float[] got = new float[2 * 512];
        for (int i = 0; i < 40; i++) twin.RenderFloat(got, 512, 2);
        long place = twin.Position;
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= place + 4096, 20_000), "it did not start again");
        long back = place - 4096;   // after the last frame of the first program
        twin.BeginAt(back);
        Assert.True(SpinWait.SpinUntil(() => second.Resets == 1, 20_000), "it plays what is not there");
    }

    // Pins: Live that starts later in the song makes the plugin and moves at once. The program was still opening, the move was not seen, and it played up to the place
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(230)]
    public void A_move_while_the_plugin_still_opens_is_not_missed(int second)
    {
        long place = (long)second * Rate / 512 * 512;
        Counting plugin = new();
        using ManualResetEventSlim opening = new(), go = new();
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", Open, [(0, true, 40, 90), (Rate, false, 40, 0)], 240L * Rate);
        Assert.True(opening.Wait(20_000));
        twin.BeginAt(place);
        go.Set();
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= place + 8192, 60_000), "the plugin did not get to the place");
        Assert.InRange(plugin.Frames, 1, Rate);
        Assert.Equal(second == 0 ? [40] : [], plugin.Notes);

        IPluginBlocks Open(CancellationToken token)
        {
            opening.Set();
            go.Wait(token);
            return plugin;
        }
    }

    // Pins: after a crash the place was read before the program opened. A move back in that time left the plugin ahead of the clock, and silent until the clock got there
    [Theory]
    [InlineData(10)]
    [InlineData(120)]
    public void A_move_while_a_plugin_that_stopped_opens_again_is_not_missed(int second)
    {
        long place = (long)second * Rate / 512 * 512;
        Counting first = new(), again = new();
        using ManualResetEventSlim opening = new(), go = new();
        int starts = 0;
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", Open, [], 240L * Rate);
        twin.BeginAt(60L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= (60L * Rate) + 8192, 20_000));
        first.Fails = true;
        float[] got = new float[2 * 512];
        for (int i = 0; i < 40; i++) twin.RenderFloat(got, 512, 2);
        Assert.True(opening.Wait(20_000), "it did not start again");
        twin.BeginAt(place);
        go.Set();
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= place + 8192 && twin.ProducedFrames < place + (2 * Rate), 20_000), "it is not at the place");
        Assert.InRange(again.Frames, 1, Rate);

        IPluginBlocks Open(CancellationToken token)
        {
            if (Interlocked.Increment(ref starts) == 1) return first;
            opening.Set();
            go.Wait(token);
            return again;
        }
    }

    // Pins: a plugin stopped late in the song and the playhead went to the start before it was made again. What it had made was still counted from the old place, so it waited
    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    [InlineData(10 * Rate)]
    public void A_move_while_a_plugin_that_stopped_is_away_is_where_it_begins_again(int place)
    {
        Counting first = new(), again = new();
        int starts = 0;
        using PluginLiveInstrument twin = PluginLiveInstrument.Over(
            "test", _ => Interlocked.Increment(ref starts) == 1 ? first : again, [(0, true, 40, 90), (20 * Rate, false, 40, 0)], 240L * Rate);
        twin.BeginAt(60L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= (60L * Rate) + 8192, 20_000));
        first.Fails = true;
        float[] got = new float[2 * 512];
        for (int i = 0; i < 40; i++) twin.RenderFloat(got, 512, 2);
        Assert.True(SpinWait.SpinUntil(() => first.Stopped, 20_000));
        twin.BeginAt(place);   // a second before it is made again; no sound is pulled from here on, as in a pause
        Assert.Equal(1, Volatile.Read(ref starts));
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= place + 4096 && twin.ProducedFrames < place + (2 * Rate), 20_000), "it is not at the place");
        Assert.InRange(again.Frames, 1, Rate);
        Assert.Equal([40], again.Notes);
        twin.RenderFloat(got, 512, 2);
        Assert.NotEqual(0, got[^1]);
    }

    // a second small move back, right after a move: what lies before the place in the ring is of the old place
    [Fact]
    public void A_small_move_back_right_after_a_move_reads_nothing_of_the_old_place()
    {
        Counting plugin = new();
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, [(0, true, 64, 100)], 240L * Rate);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= 8192, 20_000));
        const long Place = (40L * PluginLiveInstrument.RingFrames) + 4096;   // the old sound lies in the same part of the ring
        twin.BeginAt(Place);
        Assert.True(SpinWait.SpinUntil(() => twin.ProducedFrames >= Place + 8192, 20_000));
        using ManualResetEventSlim go = new();
        plugin.Hold = go;
        twin.BeginAt(Place - 256);
        float[] got = new float[2 * 128];
        twin.RenderFloat(got, 128, 2);
        go.Set();
        Assert.All(got, v => Assert.Equal(0, v));
    }

    // the level of a clip and the sum to one channel lie around the plugin: a move has to reach it through them
    [Theory]
    [InlineData("mono")]
    [InlineData("levels")]
    public void A_move_reaches_a_plugin_under_a_wrapper(string wrapper)
    {
        Counting plugin = new();
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("test", _ => plugin, [], 240L * Rate);
        Ample.Audio.Streaming.IStreamingInstrument over = wrapper == "mono" ? Ample.Audio.Streaming.ChannelFold.Wrap(twin, "mono")
            : Ample.Audio.Streaming.ClipLevelStream.WithGain(twin, null!, new Ample.Audio.Streaming.StreamTiming(1, Rate, Rate, Rate, 4, 4, true, true));   // the curve is not asked by a move
        Assert.NotSame(twin, over);
        new InstrumentInput(over, Rate, 2).SeekTo(100L * Rate);
        Assert.Equal((1, 100L * Rate), (twin.RestartsAsked, twin.Position));
    }

    private sealed class Counting(int latency = 0) : IPluginEffectBlocks
    {
        private readonly Lock gate = new();
        private readonly List<int> notes = [];
        private readonly List<(int, int)> controllers = [];
        private long frames;
        private int resets, on, wait;

        public int Latency => latency;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public int Resets => Volatile.Read(ref resets);

        public bool Fails { get; set; }

        public bool Stopped { get; private set; }

        /// <summary>Gets or sets what the plugin waits for before it does anything.</summary>
        public ManualResetEventSlim? Hold { get; set; }

        public IReadOnlyList<(int, int)> Controllers
        {
            get
            {
                lock (gate) return [.. controllers];
            }
        }

        public long Frames
        {
            get
            {
                lock (gate) return frames;
            }
        }

        public IReadOnlyList<int> Notes
        {
            get
            {
                lock (gate) return [.. notes];
            }
        }

        public void Forget()
        {
            lock (gate)
            {
                frames = 0;
                notes.Clear();
                controllers.Clear();
            }
        }

        public Task ResetAsync(CancellationToken cancellationToken)
        {
            Hold?.Wait(cancellationToken);
            Interlocked.Increment(ref resets);
            on = wait = 0;
            return Task.CompletedTask;
        }

        public Task<float[]> ProcessAsync(int count, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken) =>
            ProcessAsync(count, events, cancellationToken);

        // a note sounds as a one from its frame on, later by the delay
        public Task<float[]> ProcessAsync(int count, JsonArray events, CancellationToken cancellationToken)
        {
            Hold?.Wait(cancellationToken);
            if (Fails)
            {
                Stopped = true;
                throw new Ample.Core.Abstractions.AmpleException("AMP5270", "it stopped");
            }

            float[] made = new float[count * 2];
            lock (gate)
            {
                frames += count;
                for (int i = 0; i < count; i++)
                {
                    foreach (JsonNode e in events.Where(e => (int?)e!["at"] == i)!)
                    {
                        if ((string?)e["type"] == "on")
                        {
                            notes.Add((int)e["note"]!);
                            on = 1;
                            wait = latency;
                        }
                        else if ((string?)e["type"] == "cc")
                        {
                            controllers.Add(((int)e["note"]!, (int)e["value"]!));
                        }
                    }

                    if (on != 0 && wait-- <= 0) made[2 * i] = made[(2 * i) + 1] = 1;
                }
            }

            return Task.FromResult(made);
        }

        public void Dispose()
        {
            // nothing runs
        }
    }
}
