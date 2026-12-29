using System.Diagnostics;
using Ample.Audio.IO;
using Ample.Storage.Takes;
using Ample.Testing;
using Xunit.Abstractions;
using C = Ample.Core.Tests.PulseSegmentCacheTests;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 4 step 4 of plan/pulse/segments-on-demand.md: a request is served from whatever exact segments of one key cover it (memory and disk together), and stable one-bar segments are
/// joined into a coarse segment. The rule for the coarse key, in one sentence: the key of a coarse segment is the planner's key of the whole range (the block, the range, the state the block
/// starts from and the local key of every bar in it), so an edit in one bar gives that range a new key and leaves the key of every other range alone.
/// </summary>
[Collection("Performance")]   // alone: it takes gigabytes
public sealed class PulseSegmentCoarseTests(ITestOutputHelper output)
{
    private const long Bar = 30_000;   // 120 KB stereo, above the packing threshold of the bank
    private const int Rate = 44100, Bars = 32, Chains = 20;

    private static short[][] Noise(long frames, int seed)
    {
        short[][] x = [new short[frames], new short[frames]];
        uint s = (uint)(seed * 2654435761u) | 1;
        for (long i = 0; i < frames; i++)
        {
            for (int c = 0; c < 2; c++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                x[c][i] = (short)(s >> 16);
            }
        }

        return x;
    }

    private static short[][] Slice(short[][] x, long from, long to) => [.. x.Select(c => c[(int)from..(int)to])];

    private static Takebank Reopen(EngineRig rig) => Takebank.Open(new PhysicalFileSystem(), new FakeClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)), rig.ProjectRoot);

    private static SegmentStore Store(Takebank bank, int maxBars = 4) => new(1L << 30, Bar, maxBars, SegmentEviction.LeastRecentlyUsed, new TakebankSegmentDisk(bank, Rate, 1L << 30));

    private static void AssertSame(short[][] expected, short[][] got)
    {
        Assert.Equal(expected.Length, got.Length);
        for (int c = 0; c < expected.Length; c++) Assert.True(expected[c].AsSpan().SequenceEqual(got[c]), "channel " + c + " differs");
    }

    // four one-bar segments of key k on disk (a store that is then dropped), the audio of the four bars
    private static short[][] FourBarsOnDisk(Takebank bank, string key)
    {
        SegmentStore writer = Store(bank);
        short[][] audio = Noise(4 * Bar, 5);
        for (int i = 0; i < 4; i++)
        {
            short[][] part = Slice(audio, i * Bar, (i + 1) * Bar);
            writer.GetOrMake(key, i * Bar, (i + 1) * Bar, () => new SegmentMade(part, Bar, true));
        }

        return audio;
    }

    [Fact]
    public async Task Several_smaller_disk_segments_serve_a_larger_request_without_making_anything()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = FourBarsOnDisk(rig.Bank, "k");
        SegmentStore fresh = Store(Reopen(rig));   // a restart: nothing in memory
        int made = 0;
        short[][] got = fresh.GetOrMake("k", 0, 4 * Bar, () => { made++; return new SegmentMade(Noise(4 * Bar, 99), Bar, true); });
        Assert.Equal(0, made);
        AssertSame(audio, got);
        Assert.Equal(4, fresh.Stats().Segments);
        Assert.Equal(4, fresh.Stats().Disk!.Hits);
    }

    [Fact]
    public async Task A_larger_disk_segment_serves_a_smaller_request_by_slicing()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(4 * Bar, 6);
        Store(rig.Bank).GetOrMake("k", 0, 4 * Bar, () => new SegmentMade(audio, 4 * Bar, true));
        SegmentStore fresh = Store(Reopen(rig));
        int made = 0;
        short[][] got = fresh.GetOrMake("k", 2 * Bar, 3 * Bar, () => { made++; return new SegmentMade(Noise(Bar, 99), Bar, true); });
        Assert.Equal(0, made);
        AssertSame(Slice(audio, 2 * Bar, 3 * Bar), got);
    }

    [Fact]
    public async Task Memory_and_disk_together_cover_a_request_and_a_partial_cover_makes_the_whole_range_once()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = FourBarsOnDisk(rig.Bank, "k");
        SegmentStore fresh = Store(Reopen(rig));
        int made = 0;
        fresh.GetOrMake("k", 0, Bar, () => { made++; return new SegmentMade(Noise(Bar, 98), Bar, true); });   // bar 0 comes to memory from disk
        short[][] got = fresh.GetOrMake("k", 0, 4 * Bar, () => { made++; return new SegmentMade(Noise(4 * Bar, 99), Bar, true); });   // bars 1 to 3 from disk
        Assert.Equal(0, made);
        AssertSame(audio, got);

        // only bars 0 to 2 are held anywhere: the request is not covered, so the producer runs once for the whole range and its audio is what the caller gets
        SegmentStore writer = Store(rig.Bank);
        for (int i = 0; i < 3; i++) writer.GetOrMake("p", i * Bar, (i + 1) * Bar, () => new SegmentMade(Noise(Bar, i), Bar, true));
        SegmentStore partial = Store(Reopen(rig));
        short[][] whole = Noise(4 * Bar, 77);
        short[][] result = partial.GetOrMake("p", 0, 4 * Bar, () => { made++; return new SegmentMade(whole, 4 * Bar, true); });
        Assert.Equal(1, made);
        AssertSame(whole, result);
        Assert.Equal(0, partial.Stats().Disk!.Hits);   // nothing was loaded for a cover that is not complete
    }

    [Fact]
    public async Task A_damaged_part_of_a_cover_falls_back_to_making_and_is_never_served()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        FourBarsOnDisk(rig.Bank, "k");
        string id = rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("k"), 2 * Bar, 3 * Bar)!.DataId;
        string hex = id["sha256:".Length..];
        File.Delete(Path.Combine(rig.ProjectRoot, ".ample", "data", hex[..2], hex));
        SegmentStore fresh = Store(Reopen(rig));
        short[][] whole = Noise(4 * Bar, 55);
        int made = 0;
        short[][] got = fresh.GetOrMake("k", 0, 4 * Bar, () => { made++; return new SegmentMade(whole, 4 * Bar, true); });
        Assert.Equal(1, made);
        AssertSame(whole, got);
    }

    [Fact]
    public async Task Coarsen_joins_stable_bars_exactly_and_drops_them_from_memory_and_disk()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        SegmentStore store = Store(rig.Bank);
        short[][] audio = Noise(4 * Bar, 8);
        string[] keys = ["b0", "b1", "b2", "b3"];
        for (int i = 0; i < 4; i++)
        {
            short[][] part = Slice(audio, i * Bar, (i + 1) * Bar);
            store.GetOrMake(keys[i], i * Bar, (i + 1) * Bar, () => new SegmentMade(part, Bar, true));
        }

        Assert.False(store.Coarsen("whole", 0, 4 * Bar, keys, 1));   // made, never read since: not stable yet
        for (int i = 0; i < 4; i++) Assert.True(store.TryRead(keys[i], i * Bar, (i + 1) * Bar, [new short[Bar], new short[Bar]]));
        Assert.False(store.Coarsen("whole", 0, 4 * Bar, [.. keys.Take(3), "never-made"], 1));   // a bar that is not held
        Assert.Equal(4, store.Stats().Segments);
        Assert.True(store.Coarsen("whole", 0, 4 * Bar, keys, 1));
        SegmentStoreStats s = store.Stats();
        Assert.Equal(1, s.Segments);
        Assert.Equal(1, s.Coarsened);
        Assert.Equal(4 * Bar * 2 * sizeof(short), s.BytesHeld);
        Assert.Equal(1, s.Disk!.Segments);
        short[][] got = [new short[4 * Bar], new short[4 * Bar]];
        Assert.True(store.TryRead("whole", 0, 4 * Bar, got));
        AssertSame(audio, got);
        Assert.False(store.TryRead("b1", Bar, 2 * Bar, [new short[Bar], new short[Bar]]));   // the part is gone
        Assert.Null(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("b1"), Bar, 2 * Bar));
        Assert.False(store.Coarsen("whole", 0, 4 * Bar, keys, 1));   // already held
        short[][] again = Slice(audio, 0, 4 * Bar);
        Assert.True(Store(Reopen(rig)).TryGet("whole", 2 * Bar, 3 * Bar, out short[][] slice));
        AssertSame(Slice(again, 2 * Bar, 3 * Bar), slice);
    }

    [Fact]
    public async Task Coarsen_needs_every_bar_to_have_been_read_at_least_the_given_number_of_times()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        SegmentStore store = Store(rig.Bank);
        string[] keys = ["b0", "b1"];
        for (int i = 0; i < 2; i++) store.GetOrMake(keys[i], i * Bar, (i + 1) * Bar, () => new SegmentMade(Noise(Bar, i), Bar, true));
        short[][] sink = [new short[Bar], new short[Bar]];
        store.TryRead("b0", 0, Bar, sink);
        store.TryRead("b0", 0, Bar, sink);
        store.TryRead("b1", Bar, 2 * Bar, sink);
        Assert.Equal(2, store.HitsOf("b0", 0, Bar));
        Assert.False(store.Coarsen("w", 0, 2 * Bar, keys, 2));   // b1 was read once
        store.TryRead("b1", Bar, 2 * Bar, sink);
        Assert.True(store.Coarsen("w", 0, 2 * Bar, keys, 2));
    }

    private static readonly string[] Cycle = ["Am", "F", "C", "G"];

    private static string Pattern(int changeAt) => string.Join(' ', Enumerable.Range(0, Bars).Select(i => i == changeAt ? "Em" : Cycle[i % 4]));

    private sealed record Figures(string Mode, long Segments, long Bytes, long DiskSegments, long DiskBytes, int Blobs, double WarmMs, double ColdMs, long ColdDiskHits,
        long EditFrames, int EditMade, long Coarsened);

    private static List<string> Ends()
    {
        C.TwentyChains("Am F C G", out List<string> ends);
        return ends;
    }

    private async Task<Figures> MeasureAsync(string mode, bool coarse, C.Song song, C.Song edited, StateLedger ledger)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        TakebankSegmentDisk disk = new(rig.Bank, P.Rate, 1L << 30);
        SegmentStore store = new(2L << 30, P.Bar, 4, SegmentEviction.LeastRecentlyUsed, disk);
        Planner Make(C.Song s, SegmentStore st) => new(EngineRig.Spec, s.Doc, s.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), st, ledger) { CoarseBars = 4, Coarsen = coarse };

        double RunRange(Planner planner, C.Song s, long a, long b, long[]? perChain = null)
        {
            Stopwatch clock = Stopwatch.StartNew();
            short[][][] got = new short[Chains][][];
            for (int c = 0; c < Chains; c++)
            {
                long f = planner.Frames;
                got[c] = planner.Range(s.Ends[c], a, b);
                if (perChain is not null) perChain[c] = planner.Frames - f;
            }

            clock.Stop();
            for (int c = 0; c < Chains; c++) Assert.Equal(0, P.Differ(got[c], s.Wanted[c], a, b));   // fail closed against a fresh Build
            return clock.Elapsed.TotalMilliseconds;
        }

        Planner planner = Make(song, store);
        long first = 16L * P.Bar;   // bars 17 to 24: two groups of four
        for (int lap = 0; lap < 2; lap++)
        {
            for (int bar = 16; bar < 24; bar++) RunRange(planner, song, bar * P.Bar, (bar + 1) * P.Bar);
        }

        // across the group boundaries, also with ends that are not on a bar line
        RunRange(planner, song, 14L * P.Bar, 26L * P.Bar);
        RunRange(planner, song, (18L * P.Bar) + 7000, (21L * P.Bar) + 12345);
        RunRange(planner, song, first, first + (8L * P.Bar));
        SegmentStoreStats held = store.Stats();
        var byBlock = planner.MadeSegments
            .GroupBy(m => m.Block.Length > 2 ? "e" + m.Block[^1] : m.Block[0].ToString())
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}={g.Count()}");
        output.WriteLine($"{mode}: segments made {planner.MadeSegments.Count}, by block: " + string.Join(' ', byBlock));
        int blobs = Directory.GetFiles(Path.Combine(rig.ProjectRoot, ".ample", "data"), "*", SearchOption.AllDirectories).Length;

        double warm = 0;
        for (int i = 0; i < 5; i++) warm += RunRange(planner, song, 20L * P.Bar, 24L * P.Bar) / 5;   // a four-bar request, everything in memory

        SegmentStore restarted = new(2L << 30, P.Bar, 4, SegmentEviction.LeastRecentlyUsed, new TakebankSegmentDisk(Reopen(rig), P.Rate, 1L << 30));
        Planner cold = Make(song, restarted);
        double coldMs = RunRange(cold, song, 20L * P.Bar, 24L * P.Bar);   // a restart: the four bars come from the disk tier

        // the states of the edited song are worked out beforehand (in this mode's ledger), so the figure below is the segments only
        Planner keys = Make(edited, new SegmentStore(0, P.Bar));
        for (int c = 0; c < Chains; c++)
        {
            for (int bar = 16; bar < 24; bar++) keys.SegKey(edited.Ends[c], bar * P.Bar, (bar + 1) * P.Bar);
        }

        Planner after = Make(edited, store);
        long[] work = new long[Chains];
        RunRange(after, edited, first, first + (8L * P.Bar), work);
        Assert.True(work[0] > 0);
        Assert.Equal(0, work.Skip(1).Sum());   // nothing else is made again
        Assert.DoesNotContain(after.MadeSegments, m => m.Bar < 20 && (m.Block is "i0" or "c0e0" or "c0e1"));   // the group before the one with the edit (bars 17 to 20) is untouched
        output.WriteLine($"{mode}: made after the edit: " + string.Join(", ", after.MadeSegments.Select(m => $"{m.Block}@{m.Bar + 1}")));
        Figures figures = new(mode, held.Segments, held.BytesHeld, held.Disk!.Segments, held.Disk.BytesOnDisk, blobs, warm, coldMs, restarted.Stats().Disk!.Hits, work[0],
            after.MadeSegments.Count, held.Coarsened);
        output.WriteLine($"{mode}: {figures}");
        return figures;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Coarsening_the_20_chain_song_stays_bit_for_bit_and_the_numbers_are_measured()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        C.Song song = await C.BuildAsync(rig, C.TwentyChains(Pattern(-1), out _), Ends());
        C.Song edited = await C.BuildAsync(rig, C.TwentyChains(Pattern(21), out _), Ends());
        // each mode has its own ledger: a warm ledger lets the later run skip the segments the first run made only to find the states
        // (Advance reads the input of a stateful block from bar 1), which showed 1326 against 801 segments and said nothing about coarsening
        Figures perBar = await MeasureAsync("one segment per bar", false, song, edited, new StateLedger());
        Figures coarse = await MeasureAsync("coarse (4 bars)", true, song, edited, new StateLedger());
        Assert.True(coarse.Coarsened > 0);
        Assert.True(coarse.Segments < perBar.Segments, "fewer entries in the index");
        Assert.True(coarse.DiskSegments < perBar.DiskSegments, "fewer rows in the bank");
        Assert.True(coarse.Blobs < perBar.Blobs, "fewer blobs on disk");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_coarse_key_follows_the_bars_it_covers()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        C.Song baseSong = await C.BuildAsync(rig, C.TwentyChains(Pattern(-1), out _), Ends());
        C.Song edit = await C.BuildAsync(rig, C.TwentyChains(Pattern(5), out _), Ends());   // bar 6 of chain 0's clip only
        StateLedger ledger = new();
        Planner Planner(C.Song s) => new(EngineRig.Spec, s.Doc, s.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        Planner x = Planner(baseSong), y = Planner(edit);
        string Group(Planner p, int chain, int group) => p.SegKey(baseSong.Ends[chain], group * 4L * P.Bar, (group + 1) * 4L * P.Bar);
        Assert.Equal(Group(x, 0, 0), Group(y, 0, 0));   // bars 1 to 4: before the edit
        Assert.NotEqual(Group(x, 0, 1), Group(y, 0, 1));   // bars 5 to 8: the edit is in it
        for (int g = 0; g < 8; g++) Assert.Equal(Group(x, 1, g), Group(y, 1, g));   // another chain does not play that clip
    }
}
