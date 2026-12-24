using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of a tracker block against its take: the same samples in every buffer size and from every place, one player for the lanes that are read together, and a
/// change of a value while it plays that glides and then is the build of the new value.
/// </summary>
public sealed class TrackerTwinTests
{
    private const int Rate = 44_100;
    private const string Lanes = "  lanes lane1=1 lane2=2 lane3=3\n";

    // a take holds only the outputs that something reads
    private const string Readers = "mixer lanes {\n  from t.lane1 -> audio1\n  from t.lane2 -> audio2\n  from t.lane3 -> audio3\n}\n";

    private static StreamTiming Timing(AmpleDocument doc, int bar, long tempoMilli) =>
        new(1, bar, Rate, Rate, 4, AmpleVersions.Of(doc), doc.Project!.FloatTakes, doc.Project.FloatAll) { TempoMilli = tempoMilli };

    private static TrackerStream Twin(
        TrackerRig rig, string song, string output = "audio", TrackerTileTable? table = null, int bars = 1, int bar = TrackerSongs.Bar, long tempoMilli = 125_000)
    {
        AmpleDocument doc = TrackerRig.Parse(song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        IStreamingInstrument? twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, Timing(doc, bar, tempoMilli), bars, BuildEngine.RenderSeed(doc, node), rig.Root, output: output, trackers: table);
        return Assert.IsType<TrackerStream>(twin);
    }

    private static float[] Play(TrackerStream twin, int frames, params int[] pieces)
    {
        float[] got = new float[2 * frames];
        for (int at = 0, k = 0; at < frames; k++)
        {
            int n = Math.Min(pieces[k % pieces.Length], frames - at);
            twin.RenderFloat(got.AsSpan(2 * at, 2 * n), n, 2);
            at += n;
        }

        return got;
    }

    // the same through the 16-bit door, as the take of a song without float takes is
    private static float[] Steps(TrackerStream twin, int frames, params int[] pieces)
    {
        float[] got = new float[2 * frames];
        for (int at = 0, k = 0; at < frames; k++)
        {
            int n = Math.Min(pieces[k % pieces.Length], frames - at);
            int[] piece = new int[2 * n];
            twin.Render(piece, n, 2);
            for (int i = 0; i < piece.Length; i++) got[(2 * at) + i] = piece[i] / 32768f;
            at += n;
        }

        return got;
    }

    // the largest step between two samples of one side
    private static float Step(ReadOnlySpan<float> sound)
    {
        float most = 0;
        for (int i = 2; i < sound.Length; i++) most = Math.Max(most, Math.Abs(sound[i] - sound[i - 2]));
        return most;
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(4, 64)]
    [InlineData(4, 441)]
    [InlineData(4, 4096)]
    [InlineData(4, 0)]
    [InlineData(1, 441)]
    [InlineData(1, 0)]
    [Trait("Tracker", "V-01")]
    [Trait("Speed", "Slow")]
    public async Task The_twin_is_the_take_in_every_buffer_size(int version, int piece)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = TrackerRig.Song("tiny", Lanes + "  gain -3 dB\n", version: version, more: Readers);
        BuildReport built = await rig.BuildAsync(song);
        int[] pieces = piece > 0 ? [piece] : [1, 441, 64, 4096, 17, 1023, 1024, 1025];
        foreach (string output in new[] { "audio", "lane1", "lane2", "lane3" })
        {
            byte[] take = rig.Bytes(built, "t", output)!;
            float[] want = TrackerRig.Interleaved(take);
            Assert.True(TrackerRig.Peak(want) > 0.01f, output);
            TrackerStream twin = Twin(rig, song, output);
            Assert.Equal(FloatTake.Is(take), twin.GivesFloat);
            Assert.Equal(want.Length / 2, twin.LengthFrames);
            TrackerRig.Same(want, twin.GivesFloat ? Play(twin, want.Length / 2, pieces) : Steps(twin, want.Length / 2, pieces));
        }
    }

    [Fact]
    [Trait("Tracker", "V-01")]
    public async Task A_tempo_whose_bar_is_no_whole_number_of_frames_is_the_take()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        // 128.7 bpm: a bar is 82,237.76 frames, so the tempo cannot be worked out from the bar
        string song = TrackerRig.Song("two", "  tempo song\n", tempo: "128.7");
        float[] want = await rig.SoundAsync(song);
        BlockClock clock = TrackerSongs.ClockOf(128_700, 4);
        int bars = want.Length / 2 / clock.SamplesPerBar;
        TrackerRig.Same(want, Play(Twin(rig, song, bars: bars, bar: clock.SamplesPerBar, tempoMilli: 128_700), want.Length / 2, 441));
    }

    [Theory]
    [Trait("Tracker", "V-29")]
    [InlineData("two", "off", 192 * 804)]
    [InlineData("two", "on", 192 * 804)]
    [InlineData("turns", "off", 48 * (804 + 670))]
    [Trait("Speed", "Slow")]
    public async Task Ticks_as_long_as_in_OpenMPT_are_the_same_in_a_build_and_live(string name, string varispeed, int frames)
    {
        // at 137 bpm a tick is 804.74 frames, and after the tempo change of "turns" 670.62; here they are whole ones
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        (string, string)[] settings = [("tempo", "137"), ("varispeed", varispeed)];
        Assert.Equal(frames, TrackerRig.Prepared(name, 2, [.. settings, ("ticks", "openmpt")]).Plan.SongFrames);
        Assert.InRange(TrackerRig.Prepared(name, 2, settings).Plan.SongFrames, frames + 50, frames + 200);
        string lines = $"  tempo 137\n  varispeed {varispeed}\n", song = TrackerRig.Song(name, lines + "  ticks openmpt\n");
        float[] want = await rig.SoundAsync(song), exact = await rig.SoundAsync(TrackerRig.Song(name, lines));
        Assert.False(want.AsSpan().SequenceEqual(exact));
        // what is written out as the default is the sound of a block without it
        float[] written = await rig.SoundAsync(TrackerRig.Song(name, lines + "  ticks exact\n"));
        TrackerRig.Same(exact, written);
        int length = want.Length / 2, bars = length / TrackerSongs.Bar;
        TrackerRig.Same(want, Play(Twin(rig, song, bars: bars), length, 441));
        const int at = 50_001;
        TrackerStream twin = Twin(rig, song, bars: bars);
        if (!twin.SkipTo(at)) twin.WalkTo(at);
        TrackerRig.Same(want.AsSpan(2 * at, 20_000), Play(twin, 10_000, 441));
    }

    [Fact]
    [Trait("Tracker", "V-01")]
    public async Task Steps_of_16_bits_are_the_nearest_ones()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = TrackerRig.Song("tiny");
        float[] want = await rig.SoundAsync(song);
        int[] both = new int[2 * 5000];
        Twin(rig, song).Render(both, 5000, 2);
        for (int i = 0; i < both.Length; i++) Assert.True(both[i] == FloatTake.Round(want[i]), $"at {i}");
    }

    [Fact]
    [Trait("Tracker", "V-02")]
    public async Task Playing_allocates_nothing_over_a_jump_a_mute_a_gain_and_the_end_of_the_ring()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", Lanes, more: Readers);
        TrackerTileTable table = new();
        TrackerStream mix = Twin(rig, song, table: table, bars: 2), lane = Twin(rig, song, "lane2", table, bars: 2);
        TrackerTiles tiles = mix.Tiles;
        TrackerValues[] values =
        [
            TrackerValues.Of(Twin(rig, TrackerRig.Song("two", Lanes + "  gain -9 dB\n"), bars: 2).Tiles.Prepared),
            TrackerValues.Of(Twin(rig, TrackerRig.Song("two", Lanes + "  mute 1\n"), bars: 2).Tiles.Prepared),
        ];
        Assert.All(values, v => Assert.True(tiles.Fits(v)));
        float[] buffer = new float[2 * 480];

        void Round(int turn)
        {
            mix.Restart();
            lane.Restart();
            for (int i = 0; i < 120; i++)   // 57,600 frames: past the end of the ring
            {
                mix.RenderFloat(buffer, 480, 2);
                lane.RenderFloat(buffer, 480, 2);
                if (i == 20) tiles.Take(values[turn % 2]);
            }

            mix.SkipTo(50_000);   // the ring still has it
            for (int i = 0; i < 10; i++) mix.RenderFloat(buffer, 480, 2);
        }

        for (int i = 0; i < 6; i++) Round(i);
        // a player that took other values begins anew with one made for them; that is the only thing that may allocate, so it is left out of the measured window
        mix.Restart();
        lane.Restart();
        for (int i = 0; i < 4; i++)
        {
            mix.RenderFloat(buffer, 480, 2);
            lane.RenderFloat(buffer, 480, 2);
        }

        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            mix.Restart();
            lane.Restart();
            for (int i = 0; i < 4; i++)
            {
                mix.RenderFloat(buffer, 480, 2);
                lane.RenderFloat(buffer, 480, 2);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++)
            {
                mix.RenderFloat(buffer, 480, 2);
                lane.RenderFloat(buffer, 480, 2);
                if (i == 20) tiles.Take(values[0]);
                if (i == 60) tiles.Take(values[1]);
            }

            mix.SkipTo(mix.Position - 7_000);
            for (int i = 0; i < 10; i++) mix.RenderFloat(buffer, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    [Fact]
    [Trait("Tracker", "V-03")]
    public async Task A_state_from_any_frame_goes_on_as_if_nothing_happened()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("nna");
        string song = TrackerRig.Song("nna");
        float[] want = await rig.SoundAsync(song);
        int length = want.Length / 2;
        TrackerStream from = Twin(rig, song, bars: 2), to = Twin(rig, song, bars: 2);
        int[] places = new int[200];
        Random random = new(11);
        for (int i = 0; i < places.Length; i++) places[i] = random.Next(1, length - 700);
        Array.Sort(places);
        int at = 0;
        float[] drop = new float[2 * 4096];
        foreach (int place in places)
        {
            for (; at < place; at += Math.Min(4096, place - at)) from.RenderFloat(drop, Math.Min(4096, place - at), 2);
            long[] state = from.SaveState();
            Assert.Equal(place, from.Position);
            to.SkipTo(place);
            to.RestoreState(state);
            TrackerRig.Same(want.AsSpan(2 * place, 2 * 600), Play(to, 600, 600));
        }
    }

    [Fact]
    [Trait("Tracker", "V-04")]
    public async Task Three_lanes_that_are_read_together_have_one_player()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", Lanes, more: Readers);
        BuildReport built = await rig.BuildAsync(song);
        TrackerTileTable table = new();
        string[] names = ["lane1", "lane2", "lane3"];
        TrackerStream[] twins = [.. names.Select(n => Twin(rig, song, n, table, bars: 2))];
        float[][] want = [.. names.Select(n => rig.Sound(built, n))];
        int length = want[0].Length / 2;
        float[] piece = new float[2 * 1000];
        for (int at = 0; at < length; at += 1000)
        {
            int n = Math.Min(1000, length - at);
            for (int k = 0; k < twins.Length; k++)
            {
                twins[k].RenderFloat(piece, n, 2);
                TrackerRig.Same(want[k].AsSpan(2 * at, 2 * n), piece.AsSpan(0, 2 * n));
            }
        }

        Assert.Equal(1, table.Players);
        Assert.Equal(0, twins[0].Tiles.Walked);
        Assert.All(twins, t => Assert.Same(twins[0].Tiles, t.Tiles));
    }

    [Fact]
    [Trait("Tracker", "V-05")]
    public async Task A_reader_that_is_far_away_gets_a_player_of_its_own_and_a_close_one_does_not()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", Lanes, more: Readers);
        BuildReport built = await rig.BuildAsync(song);
        float[] mix = rig.Sound(built), lane = rig.Sound(built, "lane1");
        TrackerTileTable table = new();
        TrackerStream first = Twin(rig, song, table: table, bars: 2), second = Twin(rig, song, "lane1", table, bars: 2);
        const int near = 3 * TrackerTiles.Tile, far = 40 * TrackerTiles.Tile;   // the ring keeps 32 tiles
        TrackerRig.Same(mix.AsSpan(0, 2 * near), Play(first, near, 480));
        TrackerRig.Same(lane.AsSpan(0, 2 * near), Play(second, near, 480));   // three tiles behind
        Assert.Equal(1, table.Players);

        TrackerRig.Same(mix.AsSpan(2 * near, 2 * far), Play(first, far, 480));
        TrackerRig.Same(lane.AsSpan(2 * near, 2 * 5000), Play(second, 5000, 480));   // forty behind: its frames are gone
        Assert.Equal(2, table.Players);

        // the far one comes back to the other: the player it leaves is used again, not a third one
        long there = second.Position;
        first.WalkTo(there);
        TrackerRig.Same(mix.AsSpan((int)(2 * there), 2 * 5000), Play(first, 5000, 480));
        Assert.Equal(2, table.Players);
        second.SkipTo(0);
        TrackerRig.Same(lane.AsSpan(0, 2 * 5000), Play(second, 5000, 480));
        Assert.Equal(2, table.Players);
    }

    [Theory]
    [InlineData("  gain -9 dB\n")]
    [InlineData("  mute 2\n")]
    [InlineData("  solo 1\n")]
    [InlineData("  channel 2 { gain -12 dB }\n")]
    [Trait("Tracker", "V-07")]
    [Trait("Speed", "Slow")]
    public async Task A_new_value_glides_in_and_is_then_the_build_of_that_value(string change)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        // the channel has a gain before the change too, so the core knows that its level may move (0 dB is the same as no line: from there a new player is made)
        string start = change.Contains("channel", StringComparison.Ordinal) ? "  channel 2 { gain -3 dB }\n" : string.Empty;
        string song = TrackerRig.Song("two", start), changed = TrackerRig.Song("two", change);
        float[] was = await rig.SoundAsync(song), want = await rig.SoundAsync(changed);
        const int at = 10_000, glide = Rate / 100, settle = (3 * glide) + TrackerTiles.Tile;
        TrackerStream playing = Twin(rig, song, bars: 2);
        TrackerRig.Same(was.AsSpan(0, 2 * at), Play(playing, at, 480));
        TrackerStream next = Twin(rig, changed, bars: 2);
        Assert.True(next.CanTakeOver(playing));
        Assert.True(next.TakeOver(playing));
        Assert.Equal(at, next.Position);
        float[] after = Play(next, settle, 480);
        Assert.True(Step(after) <= Step(was) * 1.05f, $"a step of {Step(after)}, the music itself has {Step(was)}");
        // the channels are steered with the factors of the new block: the same sound to the last bit or two
        int left = (want.Length / 2) - at - settle;
        TrackerRig.Same(want.AsSpan(2 * (at + settle)), Play(next, left, 480), 1e-5f);
    }

    [Fact]
    [Trait("Tracker", "V-07")]
    public async Task Another_pitch_glides_too_and_other_music_needs_a_new_player()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two", "tiny");
        TrackerStream playing = Twin(rig, TrackerRig.Song("two", "  pitch 1 st\n"), bars: 2);
        float[] before = Play(playing, 10_000, 480);
        TrackerStream higher = Twin(rig, TrackerRig.Song("two", "  pitch 2 st\n"), bars: 2);
        Assert.True(higher.TakeOver(playing));
        float[] after = Play(higher, 4_000, 480);
        Assert.True(Step(after) <= Step(before) * 1.3f);   // a higher note is steeper by itself (two semitones: 1.06 to 1.12 times)
        Assert.False(Twin(rig, TrackerRig.Song("tiny", "  pitch 2 st\n"), bars: 2).CanTakeOver(higher));
        Assert.False(Twin(rig, TrackerRig.Song("two", Lanes + "  pitch 2 st\n"), "lane1", bars: 2).CanTakeOver(higher));
        Assert.False(Twin(rig, TrackerRig.Song("two", "  pitch 2 st\n  interpolation none\n"), bars: 2).TakeOver(higher));
        Assert.Equal(14_000, higher.Position);   // a refusal changes nothing
    }

    [Fact]
    [Trait("Tracker", "V-08")]
    public async Task A_channel_that_was_silent_comes_back_where_it_would_have_been()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string open = TrackerRig.Song("two"), closed = TrackerRig.Song("two", "  mute 2\n");
        float[] want = await rig.SoundAsync(open);
        TrackerStream a = Twin(rig, open, bars: 2);
        Play(a, 9_000, 480);
        TrackerStream b = Twin(rig, closed, bars: 2);
        Assert.True(b.TakeOver(a));
        Play(b, 9_000, 480);
        TrackerStream c = Twin(rig, open, bars: 2);
        Assert.True(c.TakeOver(b));
        const int settle = 3_000;
        Play(c, settle, 480);
        TrackerRig.Same(want.AsSpan(2 * (18_000 + settle)), Play(c, (want.Length / 2) - 18_000 - settle, 480), 1e-5f);
    }

    [Fact]
    [Trait("Tracker", "V-08")]
    public async Task After_a_change_a_jump_is_the_build_of_the_new_value_to_the_bit()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string changed = TrackerRig.Song("two", "  mute 2\n  gain -4 dB\n");
        float[] want = await rig.SoundAsync(changed);
        TrackerTileTable table = new(keepStates: true);
        TrackerStream playing = Twin(rig, TrackerRig.Song("two"), table: table, bars: 2);
        Play(playing, 40_000, 480);
        TrackerStream next = Twin(rig, changed, bars: 2);
        Assert.True(next.TakeOver(playing));
        Play(next, 60_000, 480);
        foreach (int place in new[] { 0, 52_345, 20_001, 120_000 })
        {
            if (!next.SkipTo(place)) next.WalkTo(place);
            if (place == 0) next.WalkTo(90_000);   // away from the frames that were played with the glide
            next.WalkTo(place);
            TrackerRig.Same(want.AsSpan(2 * place, 2 * 6_000), Play(next, 6_000, 480));
        }
    }

    [Fact]
    [Trait("Tracker", "V-10")]
    public async Task A_key_sounds_over_the_song_and_is_in_no_state()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = TrackerRig.Song("tiny", "  instrument 3\n");
        float[] want = await rig.SoundAsync(song);
        TrackerStream twin = Twin(rig, song);
        TrackerRig.Same(want.AsSpan(0, 2 * 10_000), Play(twin, 10_000, 480));
        Assert.True(twin.NoteOn(60, 127));
        float[] with = Play(twin, 3_000, 480);
        Assert.Contains(Enumerable.Range(0, with.Length), i => Math.Abs(with[i] - want[20_000 + i]) > 0.01f);
        twin.NoteOff(60);
        Play(twin, 30_000, 480);
        TrackerStream again = Twin(rig, song);
        TrackerRig.Same(want, Play(again, want.Length / 2, 480));   // a new one knows of no key
    }

    [Fact]
    [Trait("Tracker", "V-12")]
    public async Task Only_a_plugin_of_this_machine_makes_a_block_play_its_take()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BlockNode node = TrackerRig.Parse(TrackerRig.Song("tiny")).Blocks.Single(b => b.Name == "t");
        Assert.Null(TrackerLive.TakeReason(node, rig.Root));
        Assert.Null(StreamingInstruments.TakeReason(node, rig.Root));
        Assert.Null(TrackerLive.TakeReason(node, null));
        File.Delete(Path.Combine(rig.Root, "trackers", "tiny.ampletracker"));
        Assert.Null(TrackerLive.TakeReason(node, rig.Root));   // the take says what is wrong
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("tiny"));
        Assert.Null(StreamingInstruments.Create(node, EngineRig.Spec.Templates["tracker"], null, Timing(doc, TrackerSongs.Bar, 125_000), 1, 0, rig.Root));
    }

    [Fact]
    public void States_are_close_together_near_the_place_and_far_apart_before_it()
    {
        TrackerStates states = new(100);
        for (long at = 50; at <= 20_000; at += 50)   // 200 seconds
        {
            if (states.Wants(at)) states.Add(at, [at, 0]);
        }

        Assert.Equal(20_000, states.At(20_000)!.Value.Frame);
        Assert.Null(states.At(0));
        long newest = states.All()[^1].Frame;
        for (long at = newest - 6_000 + 200; at <= newest; at += 200) Assert.True(at - states.At(at)!.Value.Frame <= 200, $"at {at}");
        for (long at = 1_600; at < newest - 6_000; at += 100) Assert.True(at - states.At(at)!.Value.Frame <= 1_700, $"at {at}");
        Assert.True(states.Count < 60, $"{states.Count} states");
        Assert.Equal(16L * states.Count, states.Bytes);
        states.Clear();
        Assert.Equal(0, states.Count);
        Assert.Equal(0, states.Bytes);
    }

    [Fact]
    public void States_never_take_more_than_their_bound_and_some_of_the_start_stays()
    {
        TrackerStates states = new(100, 8 * 100 * 20);   // 20 states of 100 words
        for (long at = 200; at <= 100_000; at += 200)
        {
            if (states.Wants(at)) states.Add(at, new long[100]);
            Assert.True(states.Bytes <= 8 * 100 * 20, $"{states.Bytes} bytes at {at}");
        }

        Assert.Contains(states.All(), s => s.Frame <= 50_000);
        Assert.Equal(100_000, states.At(100_000)!.Value.Frame);
    }
}
