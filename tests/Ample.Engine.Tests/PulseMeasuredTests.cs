using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A normalize and a denoise are played from a measurement of their whole input; only a normalize with limit on is refused (the Studio plays that in the live tree).</summary>
public sealed class PulseMeasuredTests
{
    private static string Song(string type, string extra = "") => P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + type + " fx {\n" + extra + "  from lead.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    [Theory]
    [InlineData("normalize", PulseMode.Exact)]
    [InlineData("normalize", PulseMode.Dynamic)]
    [InlineData("normalize", PulseMode.Quick)]
    [InlineData("denoise", PulseMode.Exact)]
    [InlineData("denoise", PulseMode.Dynamic)]
    [InlineData("denoise", PulseMode.Quick)]
    public async Task A_normalize_or_denoise_opens_in_every_segment_mode(string type, PulseMode mode)
    {
        using EngineRig fresh = await EngineRig.CreateAsync();

        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(Song(type)), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode });

        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song(type)))));
    }

    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    public async Task A_normalize_with_limit_on_is_still_refused_with_the_reason(PulseMode mode)
    {
        using EngineRig fresh = await EngineRig.CreateAsync();

        NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(Song("normalize", "  mode loudness\n  limit on\n")), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode }));

        Assert.Equal("no normalize with limit on in Pulse (fx)", refused.Message);
    }

    [Fact]
    public void A_bypassed_normalize_or_denoise_is_not_refused()
    {
        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("normalize", "  enabled off\n")))));
        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("denoise", "  enabled off\n")))));
        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("delay")))));
    }

    private const int Bars = 2;

    private static string Planned(int version, string type, string extra) =>
        $"composition \"plan\" {{ ample {version}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F\n}}\n"
        + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + type + " fx {\n" + extra + "  from synth.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    private static (short[][] Want, float[][]? WantFloat) BuildTake(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Ample.Storage.Takes.TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        if (!Ample.Audio.Engine.FloatTake.Is(ms.ToArray())) return (P.Take(rig, report, block), null);
        (float[] left, float[] right, bool _, int _) = Ample.Audio.Engine.FloatTake.Decode(ms.ToArray());
        return ([], [left, right]);
    }

    [Theory]
    [InlineData("normalize", 1, "")]
    [InlineData("normalize", 1, "  mode loudness\n  loudness -20\n")]
    [InlineData("denoise", 1, "")]
    [InlineData("normalize", 3, "")]
    [InlineData("normalize", 3, "  mode loudness\n  loudness -20\n")]
    [InlineData("denoise", 3, "")]
    [Trait("Speed", "Slow")]
    public async Task The_planner_gives_the_take_of_Build_for_a_normalize_and_a_denoise(string type, int version, string extra)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Planned(version, type, extra));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
        (short[][] want, float[][]? wantFloat) = BuildTake(rig, report, "fx");
        long a = P.Bar / 2, b = (P.Bar * 3 / 2) + 7;   // a range inside the take, off the bar lines

        if (wantFloat is null)
        {
            Assert.Equal(0, P.Differ(planner.Range("fx", a, b), want, a, b));
        }
        else
        {
            float[][] got = planner.RangeFloat("fx", a, b);
            // the float twins of the planner are held to the twin tolerance of the other float planner tests (PulseFloatSegmentTests), not to the bit
            double worst = 0;
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < got[c].Length; i++) worst = Math.Max(worst, Math.Abs(wantFloat[c][a + i] - got[c][i]));
            }

            Assert.True(worst < 1e-4, $"the planner and the build differ by up to {worst}");
        }
    }

    [Fact]
    public async Task A_planner_that_starts_late_still_has_the_gain_of_the_whole_input()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Planned(1, "normalize", string.Empty));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner late = new(EngineRig.Spec, doc, notes, Bars, 4096);   // a short warm-up: the second bar is made without the first
        (short[][] want, _) = BuildTake(rig, report, "fx");

        Assert.Equal(0, P.Differ(late.Range("fx", P.Bar, P.Bar + 5000), want, P.Bar, P.Bar + 5000));
    }

    [Theory]
    [InlineData("normalize", true)]
    [InlineData("denoise", true)]
    [InlineData("delay", false)]
    public async Task A_change_late_in_the_input_changes_the_key_of_the_first_bar_of_a_normalize_and_a_denoise_only(string type, bool changes)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string Key(string chords)
        {
            AmpleDocument doc = EngineRig.Parse(Planned(1, type, string.Empty).Replace("chords Am F", "chords " + chords, StringComparison.Ordinal));
            BuildReport report = rig.Engine.BuildAsync(doc).GetAwaiter().GetResult();
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
            return new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()).SegKey("fx", 0, P.Bar);
        }

        Assert.Equal(changes, Key("Am F") != Key("Am G"));
    }

    [Fact]
    public async Task A_quick_start_measures_the_part_it_plays_and_says_it_is_approximate()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Planned(1, "normalize", string.Empty));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);

        ApproximateResult made = planner.ApproxRange("fx", P.Bar, P.Bar + 1000, 0, 1, null, CancellationToken.None);

        Assert.Contains(made.Frames[0], v => v != 0);
        Assert.True(made.ApproximateStarts > 0, "the measured part is an estimate and must count as an approximate start");
    }

    [Fact]
    public void The_Studio_plays_the_live_tree_on_this_refusal()
    {
        string host = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "FuseChainHost.Segments.cs"));

        Assert.Contains("PulseSession.MeasuredRefusal(parsed) is { } measured", host, StringComparison.Ordinal);
    }
}
