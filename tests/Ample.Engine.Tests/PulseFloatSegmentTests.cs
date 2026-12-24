using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Float effect segments of the planner (ample 3): the float file, the planner against Build's float takes, and ample 2 left as it was.</summary>
public sealed class PulseFloatSegmentTests
{
    private const int Bars = 8;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    private static string Song(int version) =>
        $"composition \"plan\" {{ ample {version}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
        + "reverb room {\n  from echo.audio -> audio\n}\n"
        + "master master {\n  from room.audio -> audio\n}\n";

    private static float[][] FloatTakeOf(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(ms.ToArray());
        return [left, right];
    }

    private static double MaxDifference(float[][] got, float[][] want, long a)
    {
        double worst = 0;
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < got[c].Length; i++) worst = Math.Max(worst, Math.Abs(got[c][i] - want[c][a + i]));
        }

        return worst;
    }

    [Fact]
    public void A_float_segment_on_disk_reads_back_bit_equal_and_other_files_are_refused()
    {
        string dir = Path.Combine(Path.GetTempPath(), "float-seg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            float[][] x = [[0.5f, -1.25f, 3e-9f, float.Epsilon], [1.5f, 0f, -0f, 0.1f]];
            string file = Path.Combine(dir, "a.amfs");
            FloatSegmentFile.Write(file, 100, 104, x);
            Assert.True(FloatSegmentFile.TryRead(file, 100, 104, out float[][] back));
            for (int c = 0; c < 2; c++) Assert.Equal(x[c].Select(BitConverter.SingleToInt32Bits), back[c].Select(BitConverter.SingleToInt32Bits));
            Assert.False(FloatSegmentFile.TryRead(file, 100, 105, out _));   // another range
            byte[] bytes = File.ReadAllBytes(file);
            bytes[40] ^= 1;
            File.WriteAllBytes(file, bytes);
            Assert.False(FloatSegmentFile.TryRead(file, 100, 104, out _));   // damaged
            string old = Path.Combine(dir, "b.amfs");
            File.WriteAllBytes(old, "RIFF0000WAVEfmt "u8.ToArray());   // a 16-bit style file
            Assert.False(FloatSegmentFile.TryRead(old, 100, 104, out _));
            FloatSegmentStore store = new(dir);
            store.Put("k", 0, 4, x);
            FloatSegmentStore again = new(dir);   // a new run finds it on disk
            Assert.True(again.TryGet("k", 0, 4, out float[][] found));
            Assert.Equal(x[0], found[0]);
            Assert.Equal(1, again.DiskHits);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_ample_3_planner_gives_the_floats_of_Build_within_the_twin_tolerance()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(3));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        foreach (string stage in new[] { "echo", "room" })
        {
            float[][] want = FloatTakeOf(rig, report, stage);
            float[][] got = planner.RangeFloat(stage, Bar * 2, Bar * 3);
            Assert.True(MaxDifference(got, want, Bar * 2) < 1e-4, stage);
            Assert.Contains(got[0].Concat(got[1]), v => Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);   // not on 16-bit steps
        }

        Assert.True(planner.FloatStore.Count > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_ample_2_planner_keeps_its_16_bit_bytes_and_makes_no_float_segment()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(2));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        short[][] master = PulseSegmentPlannerTests.Take(rig, report, "master");
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(planner.Range("master", Bar * 2, Bar * 3), master, Bar * 2, Bar * 3));
        Assert.Equal(0, planner.FloatStore.Count);
    }

    // two float effects, a reverse, a mixer over them and the master: every block between the sound and the master input is float
    private static string MixerSong() =>
        "composition \"plan\" { ample 3  tempo 120  master-seed 7 }\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
        + "reverb room {\n  from synth.audio -> audio\n}\n"
        + "reverse back {\n  from echo.audio -> audio\n}\n"
        + "mixer mix {\n  gains -3 -6 -9\n  pan l r c\n  from echo.audio -> audio1\n  from room.audio -> audio2\n  from back.audio -> audio3\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    private static bool OffSteps(float[][] x) => x.SelectMany(c => c).Any(v => Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_and_a_reverse_between_float_effects_give_Builds_floats_with_no_16_bit_step_at_the_master_input()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(MixerSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        foreach (string block in new[] { "back", "mix", "master" })
        {
            float[][] want = FloatTakeOf(rig, report, block);
            float[][] got = planner.RangeFloat(block, Bar * 2, Bar * 3);
            Assert.True(MaxDifference(got, want, Bar * 2) < 1e-3, block);
            Assert.True(OffSteps(got), block + " is on 16-bit steps");
        }

        // the 16-bit reader of the same block gets the rounding of the floats, once
        float[][] mixFloats = planner.RangeFloat("mix", Bar * 2, Bar * 3);
        short[][] steps = planner.Range("mix", Bar * 2, Bar * 3);
        for (int c = 0; c < 2; c++) Assert.Equal(mixFloats[c].Select(v => FloatTake.Round(v)), steps[c]);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_adaptive_quick_start_in_a_float_song_gives_floats_that_are_the_exact_floats_when_the_pre_roll_reaches_the_start()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(MixerSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        ApproximateResult made = planner.ApproxRange("master", Bar * 2, Bar * 3, 2, 1, null, CancellationToken.None);
        Assert.NotNull(made.FloatFrames);
        Assert.True(OffSteps(made.FloatFrames!));
        float[][] exact = new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart).RangeFloat("master", Bar * 2, Bar * 3);
        Assert.True(MaxDifference(made.FloatFrames!, exact, 0) < 1e-6);
        for (int c = 0; c < 2; c++) Assert.Equal(made.FloatFrames![c].Select(v => FloatTake.Round(v)), made.Frames[c]);   // the steps are the rounding of the floats
        Assert.Equal(0, planner.FloatStore.Count);   // an approximation never reaches the float store
    }

    [Fact]
    public void A_hand_over_from_approximate_to_exact_floats_joins_without_a_16_bit_step_and_the_ring_wraps()
    {
        const int Small = 100, BarsN = 8;
        static float Approx(long f) => 3e-6f + ((f % 7) * 1e-5f);
        static float ExactF(long f) => 7e-6f + ((f % 11) * 1e-5f);
        static string Key(long a, long z) => $"k{a}-{z}";
        SegmentStore store = new(1 << 24, Small, maxSegmentBars: 1);
        foreach (SegmentRange seg in store.Cover(3 * Small, BarsN * Small))
        {
            short[][] part = [new short[seg.End - seg.Start], new short[seg.End - seg.Start]];
            Assert.True(store.Publish(Key(seg.Start, seg.End), seg.Start, seg.End, part, seg.Length));
        }

        float[][] Exact(long a, long z) => [.. Enumerable.Range(0, 2).Select(_ => Enumerable.Range((int)a, (int)(z - a)).Select(f => ExactF(f)).ToArray())];
        float[][] Rough(long a, long z) => [.. Enumerable.Range(0, 2).Select(_ => Enumerable.Range((int)a, (int)(z - a)).Select(f => Approx(f)).ToArray())];
        SegmentInput input = new(store, (a, z, _) => Key(a, z), BarsN * Small, windowBars: 2, priming: SegmentPriming.Off, floatSource: Exact);   // the take is longer than the ring (512)
        Assert.True(input.HasFloat);
        input.Seek(150);
        int epoch = input.SeekGeneration;
        Assert.True(input.TryCursor(epoch, out _, out _));
        short[][] steps = [new short[100], new short[100]];
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, 150, steps, [new short[50], new short[50]], 0, Rough(150, 250), Rough(250, 300)));
        float[] l = new float[650], r = new float[650];
        int got = 0;
        for (int round = 0; round < 2000 && got < 650; round++)
        {
            input.Feed();
            int n = Math.Min(50, 650 - got);
            got += input.PullFloat(l.AsSpan(got, n), r.AsSpan(got, n));
        }

        Assert.Equal(650, got);
        for (int i = 0; i < 650; i++)
        {
            long frame = 150 + i;
            float want = frame < 300 ? Approx(frame) : ExactF(frame);
            Assert.Equal(BitConverter.SingleToInt32Bits(want), BitConverter.SingleToInt32Bits(l[i]));
            Assert.Equal(BitConverter.SingleToInt32Bits(want), BitConverter.SingleToInt32Bits(r[i]));
        }

        Assert.All(l, v => Assert.True(Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f));   // no sample on a 16-bit step, also across the join at 300
        Assert.Equal(1, input.HandOvers);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_16_bit_segment_without_a_float_file_is_made_again_as_floats_and_never_widened()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(MixerSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        SegmentStore store = new(1L << 30, Bar, maxSegmentBars: 1);
        Planner first = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart, Start.Checkpoint, new Checkpoints(), store, null);
        short[][] steps = first.Range("master", Bar * 2, Bar * 3);   // the 16-bit segment is in the store
        Planner later = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart, Start.Checkpoint, new Checkpoints(), store, null);
        Assert.Equal(0, later.FloatStore.Count);   // a new run: no float segment, only the 16-bit one
        float[][]? remade = later.FloatSourceOf("master")!(Bar * 2, Bar * 3);
        Assert.NotNull(remade);
        Assert.True(later.FloatStore.Count > 0);
        Assert.True(OffSteps(remade!));
        for (int c = 0; c < 2; c++) Assert.Equal(steps[c], remade![c].Select(v => FloatTake.Round(v)));   // the 16-bit segment stays what its readers get
        Assert.True(MaxDifference(remade!, FloatTakeOf(rig, report, "master"), Bar * 2) < 1e-3);
    }

    private static string HotSong(string echoTakes, string head = "ample 3") =>
        $"composition \"plan\" {{ {head}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"delay echo {{\n  {echoTakes}\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}}\n"
        + "reverb room {\n  from echo.audio -> audio\n}\n"
        + "master master {\n  from room.audio -> audio\n}\n";

    private static async Task<(Planner Planner, float[][] Build)> PlannerAndBuildOf(string song, string block)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        return (new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart), FloatTakeOf(rig, report, block));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_float_range_that_reaches_outside_the_take_keeps_its_floats_and_pads_with_zeros()
    {
        (Planner planner, _) = await PlannerAndBuildOf(MixerSong().Replace("gains -3 -6 -9", "gains 12 12 12", StringComparison.Ordinal), "mix");
        long n = planner.Length("mix");
        float[][] inside = planner.RangeFloat("mix", 0, n);
        float[][] wide = planner.RangeFloat("mix", -1, n + 1);
        Assert.Contains(inside[0].Concat(inside[1]), v => Math.Abs(v) > 1f);   // above full scale
        Assert.True(OffSteps(inside));   // and below one 16-bit step
        for (int c = 0; c < 2; c++)
        {
            Assert.Equal(n + 2, wide[c].Length);
            Assert.Equal(0, BitConverter.SingleToInt32Bits(wide[c][0]));
            Assert.Equal(0, BitConverter.SingleToInt32Bits(wide[c][n + 1]));
            Assert.Equal(inside[c].Select(BitConverter.SingleToInt32Bits), wide[c].Skip(1).Take((int)n).Select(BitConverter.SingleToInt32Bits));
        }
    }

    [Fact]
    public async Task A_takes_16_block_in_a_float_song_is_16_bit_in_the_planner_as_in_Build()
    {
        (Planner planner, float[][] build) = await PlannerAndBuildOf(HotSong("takes 16"), "echo");
        float[][] got = planner.RangeFloat("echo", Bar * 2, Bar * 3);
        Assert.False(OffSteps(got));   // on 16-bit steps like Build's take
        Assert.True(MaxDifference(got, build, Bar * 2) < 1e-4);
        Assert.True(OffSteps(planner.RangeFloat("room", Bar * 2, Bar * 3)));   // the float block after it stays float
    }

    [Fact]
    public async Task A_takes_float_block_in_a_16_bit_song_is_float_in_the_planner_as_in_Build()
    {
        (Planner planner, float[][] build) = await PlannerAndBuildOf(HotSong("takes float", "ample 1"), "echo");
        Assert.True(OffSteps(build));
        float[][] got = planner.RangeFloat("echo", Bar * 2, Bar * 3);
        Assert.True(OffSteps(got));
        Assert.True(MaxDifference(got, build, Bar * 2) < 1e-4);
    }

    [Fact]
    public void Pulse_lists_a_takes_float_block_of_a_16_bit_song_as_a_float_block()
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(HotSong("takes float", "ample 1")));
        HashSet<string> heard = new(StringComparer.Ordinal) { "master", "room", "echo", "synth", "chords" };
        Assert.Contains("echo", PulseSession.FloatBlocks(doc, heard, "master"));
    }
}
