using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

public sealed partial class PulseSegmentPlannerTests
{
}

/// <summary>
/// Phase 4 of plan/pulse/segments-on-demand.md, step 1: the exact segment store (<see cref="SegmentStore"/>) behind the test planner of phase 1b, keyed by the whole-block
/// identity. Every range is compared bit for bit with Build's take (fail closed), and the measurements are printed.
/// </summary>
public sealed class PulseSegmentCacheTests(ITestOutputHelper output)
{
    private const int Bars = 32, Chains = 20;

    internal sealed record Song(AmpleDocument Doc, BuildReport Report, Dictionary<string, byte[]> Notes, short[][][] Wanted, List<string> Ends);

    // the 20-chain song of Twenty_chains_with_different_instruments_and_time_effects_scale, plus a clip of its own for chain 0 ("solo") and an optional extra line on one block
    internal static string TwentyChains(string soloChords, out List<string> ends, string? editBlock = null, string? editLine = null)
    {
        string[] instruments = ["synth", "bass", "piano", "synth", "bass"];
        string[][] effects =
        [
            ["delay", "reverb"], ["reverse", "eq"], ["chorus", "delay", "reverse"], ["compressor", "reverb"], ["flanger", "filter"],
            ["phaser", "delay"], ["reverse", "reverb"], ["eq", "compressor", "limiter"],
        ];
        StringBuilder song = new(P.Header());
        song.Append(CultureInfo.InvariantCulture, $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip line at 1 for {Bars} {{\n  chords Dm G C Am\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip solo at 1 for {Bars} {{\n  chords {soloChords}\n}}\n");
        ends = [];
        for (int c = 0; c < Chains; c++)
        {
            string source = $"i{c}", last = source, clip = c == 0 ? "solo" : c % 2 == 0 ? "chords" : "line";
            song.Append(CultureInfo.InvariantCulture, $"{instruments[c % instruments.Length]} {source} at 1 for {Bars} {{\n  from {clip}.notes -> notes\n}}\n");
            string[] chain = effects[c % effects.Length];
            for (int k = 0; k < chain.Length; k++)
            {
                string name = $"c{c}e{k}";
                string extra = name == editBlock ? $"  {editLine}\n" : string.Empty;
                song.Append(CultureInfo.InvariantCulture, $"{chain[k]} {name} {{\n{extra}  from {last}.audio -> audio\n}}\n");
                last = name;
            }

            ends.Add(last);
        }

        return song.ToString();
    }

    internal static async Task<Song> BuildAsync(EngineRig rig, string text, List<string> ends)
    {
        AmpleDocument doc = EngineRig.Parse(text);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal)
        {
            ["chords"] = P.NotesOf(rig, report, "chords"),
            ["line"] = P.NotesOf(rig, report, "line"),
            ["solo"] = P.NotesOf(rig, report, "solo"),
        };
        return new Song(doc, report, notes, [.. ends.Select(e => P.Take(rig, report, e))], ends);
    }

    internal static Checkpoints MakeAll(Song song, IEnumerable<string>? only = null)
    {
        Checkpoints store = new();
        Planner maker = new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart);
        foreach (BlockNode block in song.Doc.Blocks.Where(x => only is null || only.Contains(x.Name)))
        {
            if (StreamingInstruments.Types.Contains(block.Type)) maker.MakeCheckpoints(block.Name, store);
            else if (block.Froms.Count == 1) maker.MakeEffectCheckpoints(block.Name, store);
        }

        return store;
    }

    private static void Merge(Checkpoints into, Checkpoints more)
    {
        foreach ((string k, var list) in more.ByIdentity) into.ByIdentity[k] = list;
    }

    private sealed record Row(string Label, int ChainsRun, int Exact, long FramesComputed, long Hits, long Partial, long Misses, long Published,
        long FramesServed, long Bytes, double Ms, long[] PerChain, string Note = "");

    private Row Run(string label, Song song, Planner planner, SegmentStore store, long a, long b, IEnumerable<int>? only = null, string note = "")
    {
        SegmentStoreStats before = store.Stats();
        long frames = planner.Frames;
        Stopwatch clock = Stopwatch.StartNew();
        int[] chains = [.. only ?? Enumerable.Range(0, Chains)];
        long[] perChain = new long[Chains];
        List<short[][]> got = [];
        foreach (int c in chains)
        {
            long f = planner.Frames;
            got.Add(planner.Range(song.Ends[c], a, b));
            perChain[c] = planner.Frames - f;
        }

        clock.Stop();
        int exact = 0;
        for (int i = 0; i < chains.Length; i++)
        {
            int differ = P.Differ(got[i], song.Wanted[chains[i]], a, b);   // fail closed: the shape is checked and every sample compared
            Assert.Equal(0, differ);
            exact++;
        }

        SegmentStoreStats after = store.Stats();
        Row row = new(label, chains.Length, exact, planner.Frames - frames, after.Hits - before.Hits, after.PartialHits - before.PartialHits, after.Misses - before.Misses,
            after.FramesPublished - before.FramesPublished, after.FramesServed - before.FramesServed, after.BytesHeld, clock.Elapsed.TotalMilliseconds, perChain, note);
        output.WriteLine($"{row.Label}: {row.Exact}/{row.ChainsRun} chains bit for bit; recomputed {row.FramesComputed} instrument+effect frames; store hits {row.Hits}, partial {row.Partial}, "
            + $"misses {row.Misses}; published {row.Published} frames, served {row.FramesServed} frames; held {row.Bytes / 1048576.0:0.0} MiB; {row.Ms:0} ms {row.Note}");
        return row;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Repeated_overlapping_looped_and_edited_requests_reuse_exact_segments_and_stay_bit_for_bit()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Song song = await BuildAsync(rig, TwentyChains("Am F C G", out List<string> ends), ends);
        Checkpoints checkpoints = MakeAll(song);
        SegmentStore store = new(2L << 30, P.Bar);
        Planner planner = new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Checkpoint, checkpoints, store);
        long bar21 = P.Bar * 20L;

        Row first = Run("1. bar 21, first request (20 chains)", song, planner, store, bar21, bar21 + P.Bar);
        Row repeat = Run("2. bar 21 again", song, planner, store, bar21, bar21 + P.Bar);
        Row overlap = Run("3. bars 20-22 after bar 21", song, planner, store, bar21 - P.Bar, bar21 + (2 * P.Bar));
        Row[] laps = [.. Enumerable.Range(1, 3).Select(l => Run($"4. loop of bars 21-24, lap {l}", song, planner, store, bar21, bar21 + (4 * P.Bar)))];

        Assert.True(first.FramesComputed > 0);
        Assert.Equal(0, repeat.FramesComputed);
        Assert.Equal(0, repeat.Misses + repeat.Partial);
        Assert.Equal(20, repeat.Hits);
        Assert.True(overlap.FramesComputed < first.FramesComputed * 4, "only the bars not yet held are made");
        Assert.Equal(0, laps[1].FramesComputed);
        Assert.Equal(0, laps[2].FramesComputed);

        // an edit of one effect value (chain 3: its reverb gets another decay): every other chain is untouched
        Song edited = await BuildAsync(rig, TwentyChains("Am F C G", out _, "c3e1", "decay 45 %"), ends);
        Checkpoints editedCheckpoints = new();
        Merge(editedCheckpoints, checkpoints);
        Merge(editedCheckpoints, MakeAll(edited, ["c3e1"]));   // a new pass makes the new effect's checkpoints; the old ones are refused by identity
        Planner editPlanner = new(EngineRig.Spec, edited.Doc, edited.Notes, Bars, P.FromStart, Start.Checkpoint, editedCheckpoints, store);
        Row effectEdit = Run("5. after editing the reverb of chain 3, bar 21", edited, editPlanner, store, bar21, bar21 + P.Bar);
        Assert.True(effectEdit.PerChain[3] > 0);
        Assert.Equal(0, Enumerable.Range(0, Chains).Where(c => c != 3).Sum(c => effectEdit.PerChain[c]));   // only that chain misses
        Assert.True(effectEdit.Hits >= Chains - 1);

        // the notes of one instrument: chain 0 plays a clip of its own, changed
        Song notesEdit = await BuildAsync(rig, TwentyChains("Em C G D", out _), ends);
        Checkpoints noteCheckpoints = new();
        Merge(noteCheckpoints, checkpoints);
        Merge(noteCheckpoints, MakeAll(notesEdit, ["i0", "c0e0", "c0e1"]));
        Planner notePlanner = new(EngineRig.Spec, notesEdit.Doc, notesEdit.Notes, Bars, P.FromStart, Start.Checkpoint, noteCheckpoints, store);
        Row noteEdit = Run("6. after changing the notes of chain 0, bar 21", notesEdit, notePlanner, store, bar21, bar21 + P.Bar);
        Assert.True(noteEdit.PerChain[0] > 0);
        Assert.Equal(0, Enumerable.Range(1, Chains - 1).Sum(c => noteEdit.PerChain[c]));
        Row noteAgain = Run("6b. the same again", notesEdit, notePlanner, store, bar21, bar21 + P.Bar);
        Assert.Equal(0, noteAgain.FramesComputed);

        SegmentStoreStats end = store.Stats();
        output.WriteLine($"store at the end: {end.Segments} segments, {end.BytesHeld / 1048576.0:0.0} MiB held (RAM that buys speed, kind: derived cache), peak {end.PeakBytes / 1048576.0:0.0} MiB, "
            + $"hits {end.Hits}, partial {end.PartialHits}, misses {end.Misses}, evictions {end.Evictions}, published {end.FramesPublished} frames, cost {end.CostFramesPublished} frames");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Approximate_results_are_never_published()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Song song = await BuildAsync(rig, TwentyChains("Am F C G", out List<string> ends), ends);
        SegmentStore store = new(2L << 30, P.Bar);
        long a = P.Bar * 20L, b = a + P.Bar;
        // effects that start 6 s before the range (no checkpoint) are an observation, not Build's bytes: the planner marks them and the store must stay empty of them
        Planner warm = new(EngineRig.Spec, song.Doc, song.Notes, Bars, 6L * P.Rate, Start.Sequential, null, store);
        string end = ends[3];
        warm.Range(end, a, b);
        SegmentStoreStats s = store.Stats();
        output.WriteLine($"warm-up run: {warm.EffectsApproximate} approximate effect ranges, {s.NotExact} results refused by the store, {s.Segments} segments held");
        Assert.True(warm.EffectsApproximate > 0);
        Assert.True(s.NotExact > 0);
        Assert.NotEmpty(store.Missing(warm.SegmentKey(end), a, b));   // the approximate bar is not there
        // and what is there is Build's: an exact planner that reads the same store is bit for bit
        Planner exact = new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Sequential, null, store);
        Assert.Equal(0, P.Differ(exact.Range(end, a, b), song.Wanted[3], a, b));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_chains_whole_take_assembled_from_cached_exact_segments_is_Builds_take_byte_for_byte()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Song song = await BuildAsync(rig, TwentyChains("Am F C G", out List<string> ends), ends);
        Checkpoints checkpoints = MakeAll(song, ["i2", "c2e0", "c2e1", "c2e2", "i3", "c3e0", "c3e1"]);
        SegmentStore store = new(2L << 30, P.Bar);
        foreach (int chain in new[] { 2, 3 })   // chain 2 ends in a reverse (a mirrored range of its whole input), chain 3 is a compressor and a reverb
        {
            Planner planner = new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Checkpoint, checkpoints, store);
            string end = ends[chain];
            long length = planner.Length(end);
            Assert.Equal(song.Wanted[chain][0].LongLength, length);
            Stopwatch clock = Stopwatch.StartNew();
            // make it by 4-bar requests, so the take is built up from several canonical segments
            for (long at = 0; at < length; at += 4 * P.Bar) planner.Range(end, at, Math.Min(length, at + (4 * P.Bar)));
            clock.Stop();
            string key = planner.SegmentKey(end);
            Assert.Empty(store.Missing(key, 0, length));   // the segments cover [0, length)
            short[][] take = [new short[length], new short[length]];
            long hits = store.Stats().Hits;
            Assert.True(store.TryRead(key, 0, length, take));
            Assert.Equal(hits + 1, store.Stats().Hits);
            Assert.Equal(0, P.Differ(take, song.Wanted[chain], 0, length));   // every sample, both channels, equal length
            for (int c = 0; c < 2; c++) Assert.True(take[c].AsSpan().SequenceEqual(song.Wanted[chain][c]));
            output.WriteLine($"chain {chain} ({end}): {length / P.Bar} bars assembled from {store.Cover(0, length).Count} canonical segments ({clock.Elapsed.TotalMilliseconds:0} ms to make, "
                + $"{planner.Frames} frames computed) equal Build's take byte for byte");
        }

        output.WriteLine($"store: {store.Stats().Segments} segments, {store.Stats().BytesHeld / 1048576.0:0.0} MiB held");
    }
}
