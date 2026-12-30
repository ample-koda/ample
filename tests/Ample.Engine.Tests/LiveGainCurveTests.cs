using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A curve on the gain of an instrument is heard live as in the build: every expectation is the take of the build.</summary>
public sealed class LiveGainCurveTests
{
    private const int Bars = 3;
    private const string Melody = "1:0:1.5:57:110 1:1:1:64:120 1:2.5:0.75:60:127 2:0:2:55:127 2:1:0.5:67:120 2:3.5:0.5:62:127 3:0:3:60:100";
    private const string Curve = "auto(1:-20, 2:3, 3.5:-6)";

    private static readonly Dictionary<string, string> Bodies = new(StringComparer.Ordinal)
    {
        ["piano"] = string.Empty,
        ["synth"] = string.Empty,
        ["bass"] = string.Empty,
        ["sampler"] = "  file tone.wav\n",
        ["gm"] = "  file font.sf2\n  program 5\n",
        ["midi-render"] = "  file font.sf2\n  program 5\n",
    };

    private static string Song(string type, string gain, string clip = "", string more = "", string head = "ample 1", int at = 1) =>
        $"composition \"gain\" {{ {head}  tempo 120  master-seed 7 }}\nmidi-clip tune at {at} for {Bars} {{\n  notes \"{Melody}\"\n{clip}}}\n"
        + $"{type} keys at {at} for {Bars} {{\n{Bodies[type]}  gain {gain}\n{more}  from tune.notes -> notes\n}}\nmaster master {{\n  from keys.audio -> audio\n}}\n";

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        File.Copy(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "sf2-twin", "fonts", "plain.sf2"), Path.Combine(rig.ProjectRoot, "font.sf2"));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "tone.wav"), Wav.Encode([.. Enumerable.Range(0, P.Rate).Select(i => (short)((i % 200) * 100 - 10000))], P.Rate));
        return rig;
    }

    private static async Task<(IStreamingInstrument? Twin, short[][] Take)> BothAsync(EngineRig rig, string song)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(song));
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        BlockNode node = doc.Blocks.Single(b => b.Name == "keys");
        StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(doc), false, false);
        IStreamingInstrument? twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], P.NotesOf(rig, report, "tune"), timing, Bars, BuildEngine.RenderSeed(doc, node), rig.ProjectRoot);
        return (twin is null ? null : ChannelFold.Wrap(twin, ChannelMode.Of(node, doc)), P.Take(rig, report, "keys"));
    }

    private static short[][] Play(IStreamingInstrument twin, long frames, int buffer = 777)
    {
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++) (y[0][at + f], y[1][at + f]) = ((short)chunk[2 * f], (short)chunk[(2 * f) + 1]);
        }

        return y;
    }

    [Theory]
    [InlineData("piano", Curve, "", "", 1)]
    [InlineData("piano", "lfo(2, -12, 0)", "", "", 1)]
    [InlineData("piano", "\"auto(1:-9, 3:-9)\"", "", "", 1)]   // a flat curve is its value
    [InlineData("piano", "auto(1:48, 3:48.5)", "", "", 1)]   // held at the highest gain, and it clips
    [InlineData("piano", Curve, "  volume auto(1:0, 3:-20)\n  pan 40\n  bend auto(1:0, 2:100, 3:-50)\n", "", 1)]   // after the levels and the bend of the clip
    [InlineData("piano", Curve, "  pan -60\n", "  channels mono\n", 1)]   // after the sum to mono
    [InlineData("bass", Curve, "", "", 1)]
    [InlineData("bass", Curve, "", "", 3)]   // a block that does not start with the song
    [InlineData("sampler", Curve, "", "", 1)]
    [InlineData("synth", "0", "", "  detune auto(1:0, 2:50, 3.5:5)\n", 1)]
    [InlineData("synth", Curve, "", "  detune lfo(2, 0, 40)\n  cutoff auto(1:300, 3:9000)\n", 1)]   // three values that move together
    [InlineData("synth", Curve, "", "  detune auto(1:0, 2:50, 3.5:5)\n", 3)]
    public async Task A_curve_on_the_gain_is_heard_live_as_the_take_of_the_build(string type, string gain, string clip, string more, int at)
    {
        using EngineRig rig = await RigAsync();
        (IStreamingInstrument? twin, short[][] take) = await BothAsync(rig, Song(type, gain, clip, more, at: at));
        (_, short[][] plain) = await BothAsync(rig, Song(type, "0", clip, type == "synth" ? string.Empty : more, at: at));
        Assert.True(P.Differ(plain, take, 0, take[0].Length) > 0, "the curve is heard in the build");
        Assert.NotNull(twin);
        Assert.Equal(0, P.Differ(Play(twin, take[0].Length), take, 0, take[0].Length));

        // and from a place inside the take
        int from = P.Bar + 1234;
        ISeekableInstrument seekable = Assert.IsAssignableFrom<ISeekableInstrument>(twin);
        if (seekable.SkipTo(from))
        {
            short[][] rest = Play(twin, take[0].Length - from);
            for (int c = 0; c < 2; c++) Assert.Equal(take[Math.Min(c, take.Length - 1)][from..], rest[c]);
        }
    }

    // the SoundFont player is not sample for sample the renderer of a gm: its level is compared bar by bar, as it is without a curve
    [Theory]
    [InlineData("gm")]
    [InlineData("midi-render")]
    public async Task A_gain_curve_on_a_soundfont_has_the_level_of_the_build_in_every_bar(string type)
    {
        using EngineRig rig = await RigAsync();
        (IStreamingInstrument? twin, short[][] take) = await BothAsync(rig, Song(type, Curve));
        Assert.NotNull(twin);
        short[][] live = Play(twin, take[0].Length);
        for (int bar = 0; bar < Bars; bar++)
        {
            Range part = (bar * P.Bar)..((bar + 1) * P.Bar);
            Assert.InRange(20 * Math.Log10(Rms(live[0][part]) / Rms(take[0][part])), -0.05, 0.05);
        }
    }

    // one store for all the songs: a bar kept under another curve, or under the same notes in another bar, would be heard here
    [Theory]
    [InlineData("piano", "gain")]
    [InlineData("bass", "gain")]
    [InlineData("sampler", "gain")]
    [InlineData("synth", "detune")]
    [Trait("Speed", "Slow")]
    public async Task Pulse_plays_the_curve_exactly_and_never_an_old_segment(string type, string parameter)
    {
        using EngineRig rig = await RigAsync();
        SegmentStore store = new(1L << 28, P.Bar, maxSegmentBars: 1);
        const string Same = "1:0:1.5:57:110 2:0:1.5:57:110 3:0:1.5:57:110";   // the same notes in every bar
        foreach (string value in new[] { "3", "auto(1:0, 4:12)", "auto(1:12, 4:0)", "lfo(2, 0, 10)" })
        {
            string text = Song(type, parameter == "gain" ? value : "0", more: parameter == "gain" ? string.Empty : $"  {parameter} {value}\n")
                .Replace(Melody, Same, StringComparison.Ordinal);
            AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(text));
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
            short[][] take = P.Take(rig, report, "keys");
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, report, "tune") };
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
            foreach ((long a, long b) in new[] { (0L, (long)P.Bar), (P.Bar + 1234L, (2L * P.Bar) + 99), (2L * P.Bar, 3L * P.Bar) })
            {
                Assert.True(P.Differ(planner.Range("keys", a, b), take, a, b) == 0, $"{type} {parameter} {value} from {a}");
            }
        }
    }

    [Fact]
    public async Task Reading_the_curves_allocates_nothing_and_a_live_key_sounds()
    {
        using EngineRig rig = await RigAsync();
        foreach (string song in new[] { Song("piano", Curve, "  volume auto(1:0, 3:-20)\n"), Song("synth", Curve, more: "  detune auto(1:0, 2:50)\n") })
        {
            (IStreamingInstrument? twin, _) = await BothAsync(rig, song);
            int[] buffer = new int[1024];
            twin!.Render(buffer, 512, 2);
            Assert.True(twin.NoteOn(72, 100));
            twin.Render(buffer, 512, 2);
            Assert.Null(Ample.Testing.AudioThreadBytes.Steady(100, _ => twin.Render(buffer, 512, 2)));
        }
    }

    private static double Rms(short[] x) => Math.Sqrt(x.Sum(v => (double)v * v) / x.Length);

    // 0 dB is the default of a piano: at -20 dB a sample is a tenth, worked out by hand and rounded to even
    [Fact]
    public async Task The_factor_is_the_number_worked_out_by_hand()
    {
        using EngineRig rig = await RigAsync();
        (IStreamingInstrument? curved, short[][] take) = await BothAsync(rig, Song("piano", "auto(1:-20, 3:-20, 4:0)"));
        (_, short[][] plain) = await BothAsync(rig, Song("piano", "0"));
        short[][] live = Play(curved!, P.Bar);
        Assert.Equal(plain[0].Take(P.Bar).Select(v => (short)Math.Round(v / 10.0, MidpointRounding.ToEven)), live[0]);
        Assert.Equal(take[0].Take(P.Bar), live[0]);
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("gm")]
    public void A_gain_the_twin_cannot_follow_plays_its_take(string type)
    {
        BlockNode Block(string gain) => EngineRig.Parse(P.Header() + $"{type} inst at 1 for 4 {{\n  gain {gain}\n}}\n").Blocks.Single(b => b.Name == "inst");
        Assert.Contains("gain", StreamingInstruments.TakeReason(Block("fadein(1, 2)"), Path.GetTempPath()), StringComparison.Ordinal);
        Assert.Null(StreamingInstruments.TakeReason(Block(Curve), Path.GetTempPath()));
        Assert.Null(StreamingInstruments.TakeReason(Block("-3"), Path.GetTempPath()));
    }
}
