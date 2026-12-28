using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>
/// New music for a tracker that plays: before the hand-over the old build, after it the build of the new text to the bit, from the last state both have in common; the newest
/// edit wins, one that cannot be read changes nothing, and an order that is put in before the place moves the place along.
/// </summary>
public sealed class TrackerEditTests
{
    private const int Rate = 44_100, Row = TrackerSongs.Row;

    // the hand-over lies at most two tiles behind the frames that were played already, and those are at most a tile ahead of the reader; then the 10 ms of the fade
    private const int Settle = (4 * TrackerTiles.Tile) + (Rate / 100);

    private static TrackerStream Twin(TrackerRig rig, string song, TrackerTileTable? table = null, int bars = 2, string output = "audio")
    {
        AmpleDocument doc = TrackerRig.Parse(song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        StreamTiming timing = new(1, TrackerSongs.Bar, Rate, Rate, 4, AmpleVersions.Of(doc), doc.Project!.FloatTakes, doc.Project.FloatAll) { TempoMilli = 125_000 };
        IStreamingInstrument? twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, timing, bars, BuildEngine.RenderSeed(doc, node), rig.Root, output: output, trackers: table);
        return Assert.IsType<TrackerStream>(twin);
    }

    private static float[] Play(TrackerStream twin, int frames)
    {
        float[] got = new float[2 * frames];
        for (int at = 0; at < frames; at += 480) twin.RenderFloat(got.AsSpan(2 * at, 2 * Math.Min(480, frames - at)), Math.Min(480, frames - at), 2);
        return got;
    }

    private static void Edit(TrackerRig rig, string from, string to, string name = "two")
    {
        string path = Path.Combine(rig.Root, "trackers", name + ".ampletracker"), text = File.ReadAllText(path);
        Assert.Contains(from, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(from, to, StringComparison.Ordinal));
    }

    // plays to a place, edits the file, takes the edit, and compares what follows with the build of the new text
    private static async Task<(TrackerStream Playing, float[] Before)> Taken(TrackerRig rig, string song, int at, Action edit, TrackerEditOutcome outcome = TrackerEditOutcome.Taken)
    {
        float[] old = await rig.SoundAsync(song);
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        TrackerRig.Same(old.AsSpan(0, 2 * at), Play(playing, at));
        edit();
        TrackerLiveEditResult result = TrackerLiveEdit.Take(playing, Twin(rig, song), CancellationToken.None);
        Assert.Equal(new TrackerLiveEditResult(outcome, 0), result);
        return (playing, old);
    }

    [Fact]
    [Trait("Tracker", "V-21")]
    public async Task A_cell_ahead_of_the_place_is_not_heard_as_a_change_and_then_it_is_the_new_build()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        const int at = 40_000, cell = 12 * Row;
        (TrackerStream playing, float[] old) = await Taken(rig, song, at, () => Edit(rig, "  12  1 C-5 01 v64", "  12  1 E-5 01 v64"));
        float[] want = await rig.SoundAsync(song), got = Play(playing, (want.Length / 2) - at);
        TrackerRig.Same(old.AsSpan(2 * at, 2 * (cell - at)), got.AsSpan(0, 2 * (cell - at)));   // to the bit: no fade where nothing differs
        TrackerRig.Same(want.AsSpan(2 * at), got);
        Assert.Contains(Enumerable.Range(2 * cell, 2 * Row), i => old[i] != want[i]);
        Assert.Equal(1, playing.Tiles.Players);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Tracker", "V-28")]
    public async Task Another_length_of_a_tick_is_taken_where_it_plays_and_then_it_is_the_new_build(bool cut)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        Edit(rig, "speed 6  tempo 125", "speed 6  tempo 131");   // a tick of 841.6 frames
        string exact = TrackerRig.Song("two"), openMpt = TrackerRig.Song("two", "  ticks openmpt\n");
        Assert.NotEqual(exact, openMpt);
        (string from, string to) = cut ? (exact, openMpt) : (openMpt, exact);
        const int at = 40_000, over = 4_096;
        TrackerStream playing = Twin(rig, from, new TrackerTileTable(keepStates: true));
        TrackerRig.Same((await rig.SoundAsync(from)).AsSpan(0, 2 * at), Play(playing, at));
        Assert.NotEqual(at, TrackerLiveEdit.PlaceOf(playing.Tiles.Prepared, Twin(rig, to).Tiles.Prepared, at));   // the same music lies elsewhere, by a few frames

        // no shift: the song does not jump, which would make the live tree again
        Assert.Equal(new TrackerLiveEditResult(TrackerEditOutcome.Taken, 0), TrackerLiveEdit.Take(playing, Twin(rig, to), CancellationToken.None));
        float[] want = await rig.SoundAsync(to), got = Play(playing, (want.Length / 2) - at);
        TrackerRig.Same(want.AsSpan(2 * (at + over)), got.AsSpan(2 * over));
        Assert.Equal(1, playing.Tiles.Players);
    }

    [Theory]
    [InlineData("   0  1 C-5 01 v64 |", "   0  1 A-5 01 v64 |")]   // the note is over at the place
    [InlineData("| 3 C-5 03 v64\n  12  1 C-5", "| 2 G-4 02 v64\n  12  1 C-5")]   // this one still sounds there
    [Trait("Tracker", "V-22")]
    public async Task A_cell_behind_the_place_is_the_new_build_after_the_hand_over(string from, string to)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        const int at = 11 * Row;
        (TrackerStream playing, float[] old) = await Taken(rig, song, at, () => Edit(rig, from, to));
        float[] want = await rig.SoundAsync(song), got = Play(playing, (want.Length / 2) - at);
        TrackerRig.Same(want.AsSpan(2 * (at + Settle)), got.AsSpan(2 * Settle));
        // in between it is one of the two or the mix of both, so it stays inside them
        for (int i = 0; i < 2 * Settle; i++)
        {
            float a = old[(2 * at) + i], b = want[(2 * at) + i];
            Assert.InRange(got[i], Math.Min(a, b) - 1e-6f, Math.Max(a, b) + 1e-6f);
        }
    }

    [Fact]
    [Trait("Tracker", "V-22")]
    [Trait("Speed", "Slow")]
    public async Task The_walk_begins_at_the_last_state_both_have()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        string song = TrackerRig.Song("big"), path = Path.Combine(rig.Root, "trackers", "big.ampletracker");
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true), bars: 40);
        const int seconds = 60;
        Play(playing, seconds * Rate);
        TrackerPlan before = playing.Plan;

        // the first note of the pattern that sounds at 50 seconds is taken away
        TrackerRowTime row = TrackerNear.RowsOf(before).First(r => r.Frame > 50 * Rate && r.Row == 0);
        string text = File.ReadAllText(path);
        int pattern = text.IndexOf($"pattern {row.Pattern} rows", StringComparison.Ordinal), line = text.IndexOf('\n', pattern) + 1, end = text.IndexOf('\n', line);
        File.WriteAllText(path, text[..line] + text[(end + 1)..]);

        TrackerStream fresh = Twin(rig, song, bars: 40);
        long same = TrackerPlan.SameUntil(before, fresh.Plan), walked = playing.Tiles.Walked;
        Assert.True(same > 0 && same <= row.Frame, $"the two differ from {same}");
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(playing, fresh, CancellationToken.None).Outcome);
        long most = (seconds * Rate) - same + ((TrackerStates.FarSeconds + 1L) * Rate);
        Assert.InRange(playing.Tiles.Walked - walked, 1, most);
        float[] want = Play(Twin(rig, song, bars: 40), (seconds * Rate) + Settle + (2 * Rate)), got = Play(playing, Settle + (2 * Rate));
        TrackerRig.Same(want.AsSpan(2 * ((seconds * Rate) + Settle)), got.AsSpan(2 * Settle));
    }

    [Theory]
    [InlineData("sample 1 \"pluck\" file \"samples/pluck.wav\" rate 44100 volume 64", "sample 1 \"pluck\" file \"samples/pluck.wav\" rate 32000 volume 40")]
    [InlineData("sample 2 \"saw\" file \"samples/saw.wav\" rate 44100 volume 64 loop 0..200", "sample 2 \"saw\" file \"samples/saw.wav\" rate 44100 volume 64 loop 0..100")]
    [Trait("Tracker", "V-23")]
    public async Task A_sample_is_the_new_build_after_the_hand_over(string from, string to)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        const int at = 50_000;
        (TrackerStream playing, _) = await Taken(rig, song, at, () => Edit(rig, from, to));
        float[] want = await rig.SoundAsync(song);
        TrackerRig.Same(want.AsSpan(2 * (at + Settle)), Play(playing, (want.Length / 2) - at).AsSpan(2 * Settle));
    }

    [Theory]
    [InlineData("nna continue  dct none  dca cut  fadeout 32", "nna fade  dct none  dca cut  fadeout 512")]
    [InlineData("{ 0:64 20:40 60:0 }", "{ 0:64 20:8 60:0 }")]
    [Trait("Tracker", "V-23")]
    public async Task An_instrument_and_its_envelope_are_the_new_build_after_the_hand_over(string from, string to)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("nna");
        string song = TrackerRig.Song("nna");
        const int at = 9 * Row;
        (TrackerStream playing, float[] old) = await Taken(rig, song, at, () => Edit(rig, from, to, "nna"));
        float[] want = await rig.SoundAsync(song);
        Assert.Contains(Enumerable.Range(2 * (at + Settle), 100_000), i => old[i] != want[i]);
        TrackerRig.Same(want.AsSpan(2 * (at + Settle)), Play(playing, (want.Length / 2) - at).AsSpan(2 * Settle));
    }

    [Fact]
    [Trait("Tracker", "V-23")]
    public async Task The_lanes_go_over_at_one_frame()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", "  lanes lane1=1 lane2=2 lane3=3\n");
        TrackerTileTable table = new(keepStates: true);
        TrackerStream[] lanes = [.. Enumerable.Range(1, 3).Select(n => Twin(rig, song, table, output: $"lane{n}"))];
        TrackerStream mix = Twin(rig, song, table);
        const int at = 45_000;
        for (int done = 0; done < at; done += 500)
        {
            foreach (TrackerStream t in lanes.Append(mix)) Play(t, 500);   // side by side, as a mixer reads them: further apart than the ring they would get players of their own
        }

        Edit(rig, "   0  1 C-5 01 v64 | 2 C-4 02 v32", "   0  1 F-5 01 v50 | 2 E-4 02 v64");
        Assert.All(lanes, l => Assert.True(TrackerLiveEdit.Shared(mix, l)));
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(mix, Twin(rig, song), CancellationToken.None).Outcome);
        float[] all = Play(mix, 20_000);
        float[][] parts = [.. lanes.Select(l => Play(l, 20_000))];
        for (int i = 0; i < all.Length; i++) Assert.Equal(all[i], parts[0][i] + parts[1][i] + parts[2][i], 1e-5f);
        Assert.Equal(1, table.Players);
    }

    [Fact]
    [Trait("Tracker", "V-24")]
    public async Task Of_twenty_edits_at_once_only_the_newest_lands()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(playing, 30_000);
        List<TrackerStream> edits = [];
        string last = "C-5";
        foreach (int i in Enumerable.Range(1, 20))
        {
            string note = TrackerNoteName(i);
            Edit(rig, $"   8  1 {last} 01 v64 |", $"   8  1 {note} 01 v64 |");
            last = note;
            edits.Add(Twin(rig, song));
        }

        // the first is held when it is ready to take over; the other nineteen come and go meanwhile
        using ManualResetEventSlim held = new(), go = new();
        playing.Tiles.BeforeSwap = () =>
        {
            held.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        Task<TrackerLiveEditResult> first = Task.Run(() => TrackerLiveEdit.Take(playing, edits[0], CancellationToken.None));
        Assert.True(held.Wait(TimeSpan.FromSeconds(30)));
        playing.Tiles.BeforeSwap = null;
        foreach (TrackerStream edit in edits.Skip(1)) Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(playing, edit, CancellationToken.None).Outcome);
        go.Set();
        Assert.Equal(TrackerEditOutcome.Overtaken, (await first).Outcome);
        float[] want = await rig.SoundAsync(song);
        TrackerRig.Same(want.AsSpan(2 * (30_000 + Settle)), Play(playing, (want.Length / 2) - 30_000).AsSpan(2 * Settle));
    }

    private static string TrackerNoteName(int step) => new[] { "C", "D", "E", "F", "G", "A", "B" }[step % 7] + "-" + (4 + (step % 3));

    [Fact]
    [Trait("Tracker", "V-24")]
    public async Task An_edit_that_is_ended_changes_nothing()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        float[] old = await rig.SoundAsync(song);
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(playing, 30_000);
        Edit(rig, "   8  1 C-5 01 v64 |", "   8  1 G-5 01 v64 |");
        TrackerStream fresh = Twin(rig, song);
        using CancellationTokenSource stop = new();
        playing.Tiles.BeforeSwap = stop.Cancel;
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerLiveEdit.Take(playing, fresh, stop.Token));
        TrackerRig.Same(old.AsSpan(60_000), Play(playing, (old.Length / 2) - 30_000));
    }

    [Fact]
    [Trait("Tracker", "V-25")]
    public async Task An_edit_that_cannot_be_read_has_a_reason_and_the_next_good_one_lands()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two"), path = Path.Combine(rig.Root, "trackers", "two.ampletracker"), good = File.ReadAllText(path);
        float[] old = await rig.SoundAsync(song);
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(playing, 30_000);
        File.WriteAllText(path, good.Replace("1 C-5 01", "1 C-5 zz", StringComparison.Ordinal));
        AmpleDocument doc = TrackerRig.Parse(song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        Assert.Contains("AMP5810", TrackerLiveEdit.Refusal(node, rig.Root), StringComparison.Ordinal);
        StreamTiming timing = new(1, TrackerSongs.Bar, Rate, Rate, 4, 4, true, false) { TempoMilli = 125_000 };
        Assert.Null(StreamingInstruments.Create(node, EngineRig.Spec.Templates["tracker"], null, timing, 2, 0, rig.Root));
        TrackerRig.Same(old.AsSpan(60_000, 2 * 4_800), Play(playing, 4_800));
        File.WriteAllText(path, good.Replace("  12  1 C-5 01", "  12  1 A-5 01", StringComparison.Ordinal));
        Assert.Null(TrackerLiveEdit.Refusal(node, rig.Root));
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(playing, Twin(rig, song), CancellationToken.None).Outcome);
        float[] want = await rig.SoundAsync(song);
        TrackerRig.Same(want.AsSpan(2 * 34_800), Play(playing, (want.Length / 2) - 34_800));
    }

    [Theory]
    [InlineData("{ 0 1 }", "{ 1 0 1 }", 20 * Row + 100, 36 * Row + 100)]   // one more in front
    [InlineData("{ 0 1 }", "{ 1 }", 20 * Row + 100, 4 * Row + 100)]   // the one in front is gone
    [InlineData("{ 0 1 }", "{ 0 1 0 }", 20 * Row + 100, 20 * Row + 100)]   // behind the place: it stays
    [InlineData("speed 6  tempo 125", "speed 3  tempo 125", 20 * Row + 100, 10 * Row + 100)]
    [Trait("Tracker", "V-26")]
    public async Task The_same_order_and_row_goes_on(string from, string to, int at, int there)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        TrackerTileTable table = new(keepStates: true);
        TrackerStream playing = Twin(rig, song, table, bars: 3);
        Play(playing, at);
        Edit(rig, from, to);
        TrackerStream fresh = Twin(rig, song, bars: 3);
        TrackerLiveEditResult result = TrackerLiveEdit.Take(playing, fresh, CancellationToken.None);
        Assert.Equal(new TrackerLiveEditResult(TrackerEditOutcome.Taken, there - at), result);
        // test-pattern-ok: this row of the theory ends here, the edit was taken at the same place and that is asserted above
        if (there == at) return;

        // the tree that is made at the new place has the state that was made for it
        TrackerStream next = Twin(rig, song, new TrackerTileTable(keepStates: true, before: table), bars: 3);
        next.WalkTo(there);
        Assert.Equal(0, next.Tiles.Walked);
        float[] want = Play(fresh, there + (4 * Row));
        TrackerRig.Same(want.AsSpan(2 * there), Play(next, 4 * Row));
    }

    [Fact]
    [Trait("Tracker", "V-26")]
    public void An_order_keeps_its_place_in_the_list()
    {
        ushort[] a = [0, 1, 2, 3];
        Assert.Equal(3, TrackerLiveEdit.OrderOf(a, [0, 9, 1, 2, 3], 2));
        Assert.Equal(0, TrackerLiveEdit.OrderOf(a, [0, 9, 1, 2, 3], 0));
        Assert.Equal(1, TrackerLiveEdit.OrderOf(a, [0, 2, 3], 2));
        Assert.Equal(-1, TrackerLiveEdit.OrderOf(a, [0, 2, 3], 1));   // the one that sounds is taken out: the time goes on
        Assert.Equal(1, TrackerLiveEdit.OrderOf(a, [0, 7, 2, 3], 1));   // another pattern at the same place
        Assert.Equal(-1, TrackerLiveEdit.OrderOf(a, a, 4));
    }

    [Fact]
    [Trait("Tracker", "V-27")]
    public async Task The_same_text_in_another_song_is_not_touched()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two");
        float[] old = await rig.SoundAsync(song);
        TrackerStream a = Twin(rig, song, new TrackerTileTable(keepStates: true)), b = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(a, 20_000);
        Play(b, 10_000);
        Edit(rig, "   4  1 C-5 01 v64\n", "   4  1 G-5 01 v64\n");
        Assert.False(TrackerLiveEdit.Shared(a, b));
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(a, Twin(rig, song), CancellationToken.None).Outcome);
        TrackerRig.Same(old.AsSpan(2 * 10_000), Play(b, (old.Length / 2) - 10_000));
    }

    [Fact]
    [Trait("Tracker", "V-28")]
    public async Task A_sample_that_comes_next_to_the_text_concerns_the_music_that_plays_the_one_of_the_project()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        Directory.CreateDirectory(Path.Combine(rig.Root, "samples"));
        File.Move(Path.Combine(rig.Root, "trackers", "samples", "saw.wav"), Path.Combine(rig.Root, "samples", "saw.wav"));
        TrackerStream playing = Twin(rig, TrackerRig.Song("two"), new TrackerTileTable(keepStates: true));
        Assert.True(TrackerLiveEdit.Reads(playing, "samples/saw.wav"));
        Assert.True(TrackerLiveEdit.Reads(playing, "trackers/samples/saw.wav"));   // it goes before the other one when it is there
        Assert.False(TrackerLiveEdit.Reads(playing, "trackers/saw.wav"));
    }

    [Fact]
    [Trait("Tracker", "V-28")]
    public async Task A_file_that_turns_to_garbage_plays_on_and_then_only_its_block_fails()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        const string more = "click hum at 1 for 1 {\n}\n";
        string song = TrackerRig.Song("two", more: more);
        float[] old = await rig.SoundAsync(song);
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(playing, 30_000);
        Assert.True(TrackerLiveEdit.Reads(playing, "trackers/two.ampletracker"));
        Assert.True(TrackerLiveEdit.Reads(playing, "trackers/samples/saw.wav"));
        Assert.False(TrackerLiveEdit.Reads(playing, "trackers/other.ampletracker"));
        await File.WriteAllBytesAsync(Path.Combine(rig.Root, "trackers", "two.ampletracker"), [0, 1, 2, 3, 255, 254, 0, 0]);
        TrackerRig.Same(old.AsSpan(60_000), Play(playing, (old.Length / 2) - 30_000));
        BuildReport report = await rig.Rig.Engine.BuildAsync(TrackerRig.Parse(song), new BuildOptions());
        // the master that reads it has nothing to play, so it says so too; the block beside it is there
        Assert.Equal(["m", "t"], report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block).Order(StringComparer.Ordinal));
        BlockResult failed = report.Blocks.Single(b => b.Block == "t");
        Assert.Contains("AMP5810", failed.Message, StringComparison.Ordinal);
        Assert.NotNull(report.Blocks.Single(b => b.Block == "hum").TakeId);
    }

    [Fact]
    [Trait("Tracker", "V-10")]
    public async Task A_key_that_is_held_sounds_on_over_an_edit()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", "  instrument 2\n");
        TrackerStream playing = Twin(rig, song, new TrackerTileTable(keepStates: true));
        Play(playing, 10_000);
        Assert.True(playing.NoteOn(60, 127));   // the looped sample: it sounds until it is let go
        Play(playing, 4_800);
        Edit(rig, "  12  1 C-5 01 v64", "  12  1 E-5 01 v64");
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(playing, Twin(rig, song), CancellationToken.None).Outcome);
        float[] want = await rig.SoundAsync(song), got = Play(playing, 20_000);
        const int late = 15_000;
        Assert.Contains(Enumerable.Range(2 * late, 2_000), i => Math.Abs(got[i] - want[(2 * 14_800) + i]) > 0.01f);
        playing.NoteOff(60);
        Play(playing, 3 * Row);
        const int then = 14_800 + 20_000 + (3 * Row);
        TrackerRig.Same(want.AsSpan(2 * then, 2 * Row), Play(playing, Row), 1e-5f);
    }
}
