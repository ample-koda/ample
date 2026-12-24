using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;


/// <summary>
/// Owner decision D-V1 (option A): a vocoder is exact for any range from pre-scale segments (doubles, with the bank's checkpoints) and ONE running sum in Build's
/// order; the final samples are made on read with Build's own Final and Round. An edit at bar k keeps the pre-scale segments before k, makes those from k on again and
/// replays the sum; every final sample is made again.
/// </summary>
public sealed class PulseVocoderSegmentTests(ITestOutputHelper output)
{
    private const int Bar = P.Bar;
    private static readonly string[] Progression = ["Am", "F", "C", "G", "Dm", "Am", "E", "F"];

    private static string Chords(int bars, int? editBar = null) =>
        string.Join(' ', Enumerable.Range(0, bars).Select(k => k == editBar ? "Em" : Progression[k % Progression.Length]));

    // carrier: a synth; voice: a piano (both play the chords); the vocoder's own lines in `extra`
    private static string Song(int bars, int? editBar = null, string extra = "", int? carrierBars = null, int? voiceBars = null) => P.Header()
        + $"midi-clip chords at 1 for {bars} {{\n  chords {Chords(bars, editBar)}\n}}\n"
        + $"synth lead at 1 for {carrierBars ?? bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"piano talk at 1 for {voiceBars ?? bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"vocoder v {{\n{extra}  from lead.audio -> carrier\n  from talk.audio -> modulator\n}}\n"
        + "master master {\n  from v.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Vocoded, short[][] Carrier, short[][] Voice, short[][] Master);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        return new Built(doc, notes, P.Take(rig, report, "v"), P.Take(rig, report, "lead"), P.Take(rig, report, "talk"), P.Take(rig, report, "master"));
    }

    private static readonly (long A, long B)[] Ranges =
        [(0, Bar), (Bar * 3 + 1234, Bar * 4 + 1234), (Bar * 5, Bar * 6), (Bar * 2 - 5, Bar * 2 + 7), (Bar * 6 + 5, Bar * 6 + 22055)];

    private static int RangesDiffer(Planner planner, short[][] want, long length)
    {
        int differ = P.Differ(planner.Range("v", 0, length), want, 0, length);
        foreach ((long a, long b) in Ranges.Where(r => r.B <= length)) differ += P.Differ(planner.Range("v", a, b), want, a, b);
        return differ;
    }

    // the final samples before rounding, bit for bit against the engine's own Vocoder.Process on the same input takes (a reordered product can hide in 16 bits)
    private static int UnroundedDiffer(Planner planner, Built built, string extra, long length)
    {
        Vocoder.Settings s = Vocoder.Settings.Of(name => ParameterOf(extra, name));
        double[] mono = new double[length];
        for (int i = 0; i < mono.Length; i++) mono[i] = VocoderRenderer.VoiceOf(built.Voice[0][i], built.Voice[1][i], true);
        double[][] want = Vocoder.Process(mono, [.. built.Carrier.Select(c => c.Select(v => (double)v).ToArray())], P.Rate, s, 0);
        int differ = 0;
        foreach ((long a, long b) in new[] { (0L, length) }.Concat(Ranges.Where(r => r.B <= length)))
        {
            double[][] got = planner.Unrounded("v", a, b);
            for (int c = 0; c < 2; c++)
            {
                for (long i = a; i < b; i++) if (BitConverter.DoubleToInt64Bits(got[c][i - a]) != BitConverter.DoubleToInt64Bits(want[c][i])) differ++;
            }
        }

        return differ;
    }

    // Build's own scale of the song as doubles, from its input takes (Vocoder.Scales is what the live twin measures with)
    private static double[] BuildScales(Built built, string extra, ulong seed = 0)
    {
        Vocoder.Settings s = Vocoder.Settings.Of(name => ParameterOf(extra, name));
        double[] mono = new double[built.Voice[0].Length];
        for (int i = 0; i < mono.Length; i++) mono[i] = VocoderRenderer.VoiceOf(built.Voice[0][i], built.Voice[1][i], true);
        double[][] channels = [.. built.Carrier.Select(c => c.Select(v => (double)v).ToArray())];
        return Vocoder.Scales(mono, channels, P.Rate, s, seed);
    }

    private static string ParameterOf(string extra, string name)
    {
        foreach (string line in extra.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Trim().Split(' ', 2);
            if (parts[0] == name) return parts[1].Trim();
        }

        // the song is ample 1 (P.Header): its maths are the legacy ones, as the build and the planner read them (#2515)
        if (name == "math") return MathReading.Legacy;
        return EngineRig.Spec.Templates["vocoder"].Parameters.GetValueOrDefault(name) ?? string.Empty;
    }

    [Theory]
    [InlineData("")]
    [InlineData("  bands 12\n  shift 3\n  mix 70\n  gain -3\n  sibilance 60\n")]
    [InlineData("  attack 2\n  release 120\n  width 200\n  low 200\n  high 6000\n  mix 35\n")]
    [Trait("Speed", "Slow")]
    public async Task A_vocoder_is_exact_for_any_range_and_its_scale_is_builds(string extra)
    {
        const int Bars = 8;
        Built built = await BuildAsync(Song(Bars, null, extra));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        Assert.Equal((long)Bars * Bar, planner.Length("v"));
        Assert.Equal(built.Vocoded[0].LongLength, planner.Length("v"));
        Assert.Equal(0, RangesDiffer(planner, built.Vocoded, planner.Length("v")));
        double[] want = BuildScales(built, extra);
        Assert.Equal(0, UnroundedDiffer(planner, built, extra, planner.Length("v")));
        Assert.Equal(want[0], planner.VocoderScales("v")[0]);   // the same doubles, to the bit
        Assert.Equal(want[1], planner.VocoderScales("v")[1]);
        Assert.Equal(0, P.Differ(planner.Range("master", Bar * 3, Bar * 5), built.Master, Bar * 3, Bar * 5));   // through the master
        Assert.Equal((long)Bars * Bar, planner.VocoderFilteredFrames);   // every frame filtered once, whatever the ranges asked
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_shorter_voice_or_carrier_gives_the_longer_length_and_silence_for_the_rest()
    {
        Built shortVoice = await BuildAsync(Song(8, null, string.Empty, voiceBars: 5));
        Planner planner = new(EngineRig.Spec, shortVoice.Doc, shortVoice.Notes, 8, P.FromStart);
        Assert.Equal(shortVoice.Vocoded[0].LongLength, planner.Length("v"));
        Assert.Equal(0, RangesDiffer(planner, shortVoice.Vocoded, planner.Length("v")));
        Built shortCarrier = await BuildAsync(Song(8, null, string.Empty, carrierBars: 5));
        planner = new(EngineRig.Spec, shortCarrier.Doc, shortCarrier.Notes, 8, P.FromStart);
        Assert.Equal(shortCarrier.Vocoded[0].LongLength, planner.Length("v"));
        Assert.Equal(0, RangesDiffer(planner, shortCarrier.Vocoded, planner.Length("v")));
    }

    [Theory]
    [InlineData("Stored")]
    [InlineData("Replayed")]
    [Trait("Speed", "Slow")]
    public async Task An_edit_at_bar_k_keeps_the_segments_before_it_makes_the_rest_again_and_is_exact(string modeName)
    {
        VocoderSums mode = Enum.Parse<VocoderSums>(modeName);
        const int Bars = 8;
        Built before = await BuildAsync(Song(Bars));
        VocoderCache cache = new();
        Planner first = new(EngineRig.Spec, before.Doc, before.Notes, Bars, P.FromStart) { VocoderStore = cache, SumMode = mode };
        Assert.Equal(0, RangesDiffer(first, before.Vocoded, Bars * (long)Bar));
        Assert.Equal(Bars, cache.SegmentCount);
        foreach (int editBar in new[] { 0, 3, 7 })
        {
            Built after = await BuildAsync(Song(Bars, editBar));
            Assert.NotEqual(before.Carrier[0], after.Carrier[0]);
            Planner next = new(EngineRig.Spec, after.Doc, after.Notes, Bars, P.FromStart) { VocoderStore = new VocoderCache(), SumMode = mode };
            next.VocoderStore.ByBlock["v"] = Copy(cache.ByBlock["v"]);
            VocoderCache.Segment?[] held = [.. next.VocoderStore.ByBlock["v"].Segments];
            Assert.Equal(0, RangesDiffer(next, after.Vocoded, Bars * (long)Bar));
            // the changed bar is the first bar the carrier or voice differs in: the segments before it are the very objects that were held
            int changed = FirstDifferent(before, after);
            Assert.True(changed >= 0 && changed <= editBar + 1, $"edit at {editBar}, first changed bar {changed}");
            for (int k = 0; k < changed; k++) Assert.Same(held[k], next.VocoderStore.ByBlock["v"].Segments[k]);
            Assert.Equal(Enumerable.Range(changed, Bars - changed), next.VocoderSegmentsMade);
            Assert.Equal((Bars - changed) * (long)Bar, next.VocoderFilteredFrames);
            if (mode == VocoderSums.Replayed) Assert.Equal(changed * (long)Bar, next.VocoderReplayedFrames);
            else Assert.Equal(0, next.VocoderReplayedFrames);
            Assert.Equal(0, P.Differ(next.Range("master", Bar * 2, Bar * 4), after.Master, Bar * 2, Bar * 4));
            output.WriteLine($"{mode}: edit at bar {editBar + 1}: first changed bar {changed + 1}, {next.VocoderFilteredFrames} frames filtered, {next.VocoderReplayedFrames} replayed, exact");
        }
    }

    // a copy of a track (an edit starts from what the old planner left; the old one must not see the new planner's writes)
    private static VocoderCache.Track Copy(VocoderCache.Track from)
    {
        VocoderCache.Track copy = new();
        copy.Boundaries.AddRange(from.Boundaries);
        copy.Segments.AddRange(from.Segments);
        return copy;
    }

    private static int FirstDifferent(Built a, Built b)
    {
        long length = a.Carrier[0].LongLength;
        for (long i = 0; i < length; i++)
        {
            if (a.Carrier[0][i] != b.Carrier[0][i] || a.Carrier[1][i] != b.Carrier[1][i] || a.Voice[0][i] != b.Voice[0][i] || a.Voice[1][i] != b.Voice[1][i]) return (int)(i / Bar);
        }

        return -1;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_gain_or_mix_edit_filters_nothing_and_is_exact()
    {
        const int Bars = 6;
        Built plain = await BuildAsync(Song(Bars));
        VocoderCache cache = new();
        _ = new Planner(EngineRig.Spec, plain.Doc, plain.Notes, Bars, P.FromStart) { VocoderStore = cache }.Range("v", 0, Bar);
        foreach (string edit in new[] { "  gain -6\n", "  mix 55\n", "  gain 4\n  mix 80\n" })
        {
            Built after = await BuildAsync(Song(Bars, null, edit));
            Planner planner = new(EngineRig.Spec, after.Doc, after.Notes, Bars, P.FromStart) { VocoderStore = cache };
            Assert.Equal(0, RangesDiffer(planner, after.Vocoded, Bars * (long)Bar));
            Assert.Equal(0, planner.VocoderFilteredFrames);   // the pre-scale segments do not depend on gain and mix
            Assert.Equal(BuildScales(after, edit)[0], planner.VocoderScales("v")[0]);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_final_segment_in_the_store_is_made_again_after_an_edit_at_any_bar()
    {
        const int Bars = 8;
        Built before = await BuildAsync(Song(Bars));
        SegmentStore store = new(1L << 30, Bar);
        VocoderCache cache = new();
        Planner reader = new(EngineRig.Spec, before.Doc, before.Notes, Bars, P.FromStart, segments: store) { VocoderStore = cache };
        Assert.Equal(0, P.Differ(reader.Range("v", Bar * 2, Bar * 4), before.Vocoded, Bar * 2, Bar * 4));
        Built after = await BuildAsync(Song(Bars, 7));   // an edit in the last bar changes the scale of every earlier bar
        Planner planner = new(EngineRig.Spec, after.Doc, after.Notes, Bars, P.FromStart, segments: store) { VocoderStore = cache };
        Assert.Equal(0, P.Differ(planner.Range("v", Bar * 2, Bar * 4), after.Vocoded, Bar * 2, Bar * 4));
        short[][] was = [.. before.Vocoded.Select(c => c[(Bar * 2)..(Bar * 4)])];
        Assert.True(P.Differ(was, after.Vocoded, Bar * 2, Bar * 4) > 0);   // the earlier bars did change, so a stored final segment of them would be wrong
    }

    [Theory]
    [InlineData("SumInSegmentOrder")]
    [InlineData("FloatStorage")]
    [InlineData("ScaleBeforeMix")]
    [InlineData("KeepSegmentsAfterEdit")]
    [InlineData("SkipSumReplay")]
    [Trait("Speed", "Slow")]
    public async Task Breaking_a_rule_of_the_exact_path_is_noticed(string mutationName)
    {
        VocoderMutation mutation = Enum.Parse<VocoderMutation>(mutationName);
        const int Bars = 8;
        string extra = "  mix 70\n  gain -2\n";
        Built before = await BuildAsync(Song(Bars, null, extra));
        Built after = await BuildAsync(Song(Bars, 5, extra));
        VocoderCache cache = new();
        Planner first = new(EngineRig.Spec, before.Doc, before.Notes, Bars, P.FromStart) { VocoderStore = cache, Mutation = mutation };
        Planner second = new(EngineRig.Spec, after.Doc, after.Notes, Bars, P.FromStart) { VocoderStore = cache, Mutation = mutation };
        int differ = RangesDiffer(first, before.Vocoded, Bars * (long)Bar);
        int unrounded = UnroundedDiffer(first, before, extra, Bars * (long)Bar);   // before the second planner changes the shared segments
        bool scaleBits = first.VocoderScales("v")[0].Equals(BuildScales(before, extra)[0]);
        differ += RangesDiffer(second, after.Vocoded, Bars * (long)Bar);
        unrounded += UnroundedDiffer(second, after, extra, Bars * (long)Bar);
        scaleBits &= second.VocoderScales("v")[0].Equals(BuildScales(after, extra)[0]);
        output.WriteLine($"{mutation}: {differ} samples differ, {unrounded} doubles before rounding differ, scale equal to Build's to the bit: {scaleBits}");
        Assert.True(differ > 0 || unrounded > 0 || !scaleBits, $"the mutation {mutation} was not noticed");
    }

    // ---- the cost of option A on a long song (Linux container numbers); AMPLE_PULSE_SCALE_BARS=64 or 256 ----
    [PulseScaleFact]
    public async Task The_cost_of_the_exact_vocoder_on_a_long_song()
    {
        int bars = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_PULSE_SCALE_BARS"), out int asked) && asked >= 16 ? asked : 64;
        Built before = await BuildAsync(Song(bars));
        long length = bars * (long)Bar;
        VocoderCache cache = new();
        Stopwatch clock = Stopwatch.StartNew();
        Planner cold = new(EngineRig.Spec, before.Doc, before.Notes, bars, P.FromStart) { VocoderStore = cache };
        short[][] got = cold.Range("v", length - Bar, length);
        clock.Stop();
        Assert.Equal(0, P.Differ(got, before.Vocoded, length - Bar, length));
        long yBytes = cache.SegmentBytes, shorts = 2L * 2 * length;
        output.WriteLine($"[{bars} bars] cold, last bar asked: {clock.Elapsed.TotalMilliseconds:0} ms total, "
            + $"{cold.VocoderFilteredFrames} frames filtered in {cold.VocoderFilterTime.TotalMilliseconds:0} ms "
            + $"({cold.VocoderFilterTime.TotalMilliseconds * 1000 / cold.VocoderFilteredFrames:0.00} us a frame); "
            + $"mem.vocoder.prescale_double_bytes={yBytes} ({yBytes / 1048576.0:0.0} MiB), mem.vocoder.final_short_bytes_if_cached={shorts} ({shorts / 1048576.0:0.0} MiB), "
            + $"cache.vocoder.boundary_bytes={cache.BoundaryBytes} ({cache.BoundaryBytes / 1024.0:0} KiB, {cache.ByBlock["v"].Boundaries.Count(b => b is not null)} states)");
        foreach (VocoderSums mode in new[] { VocoderSums.Stored, VocoderSums.Replayed })
        {
            foreach ((string label, int editBar) in new[] { ("start", 0), ("middle", bars / 2), ("end", bars - 1) })
            {
                Built after = await BuildAsync(Song(bars, editBar));
                VocoderCache copy = new();
                copy.ByBlock["v"] = Copy(cache.ByBlock["v"]);
                Stopwatch edit = Stopwatch.StartNew();
                Planner planner = new(EngineRig.Spec, after.Doc, after.Notes, bars, P.FromStart) { VocoderStore = copy, SumMode = mode };
                short[][] range = planner.Range("v", 0, Bar);   // a range at the start: everything it needs is the scale, so the tail is filtered anyway
                edit.Stop();
                Assert.Equal(0, P.Differ(range, after.Vocoded, 0, Bar));
                Stopwatch again = Stopwatch.StartNew();
                Assert.Equal(0, P.Differ(planner.Range("v", length / 2, (length / 2) + Bar), after.Vocoded, length / 2, (length / 2) + Bar));
                again.Stop();
                double refilter = planner.VocoderFilteredFrames * 1.0 / length;
                output.WriteLine($"[{bars} bars] {mode} sums, edit at {label} (bar {editBar + 1}): first range {edit.Elapsed.TotalMilliseconds:0} ms, {planner.VocoderFilteredFrames} frames filtered "
                    + $"({refilter:P0} of the song, {planner.VocoderFilterTime.TotalMilliseconds:0} ms), "
                    + $"{planner.VocoderReplayedFrames} frames replayed ({planner.VocoderReplayTime.TotalMilliseconds:0.0} ms); "
                    + $"a second range then {again.Elapsed.TotalMilliseconds:0.0} ms; cold full pass was {cold.VocoderFilterTime.TotalMilliseconds:0} ms");
            }
        }
    }
}
