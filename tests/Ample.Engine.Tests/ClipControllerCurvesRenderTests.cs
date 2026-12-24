using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The random curves and the calls that are no curve in the pan and the other controllers of a clip, as they sound per reader and version.</summary>
public sealed class ClipControllerCurvesRenderTests
{
    private const int Half = 44100;   // half a bar at 120 BPM

    private static readonly int[] Sources = [1, 7, 10, 64, 74, 91, 93];

    private static readonly Dictionary<string, string> Readers = new(StringComparer.Ordinal)
    {
        ["gm"] = "gm keys at 1 for 2 {\n  file font.sf2\n  program 5\n",
        ["midi-render"] = "midi-render keys at 1 for 2 {\n  file font.sf2\n  program 5\n",
        ["synth"] = "synth keys at 1 for 2 {\n",
        ["piano"] = "piano keys at 1 for 2 {\n",
        ["modal"] = "modal keys at 1 for 2 {\n",
        // every controller of the tests is a source here, so one that is sent is heard
        ["sources"] = "synth keys at 1 for 2 {\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 400 }\n"
            + string.Concat(Sources.Select((cc, i) => $"  mod {i + 1} {{ from cc{cc}  to filter1.cutoff  amount 30 }}\n")),
    };

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        string root = global::Ample.Testing.RepoRoot.Find(AppContext.BaseDirectory)!;
        File.Copy(Path.Combine(root, "spec-tests", "sf2-twin", "fonts", "plain.sf2"), Path.Combine(rig.ProjectRoot, "font.sf2"));
        return rig;
    }

    private static string Song(int version, string reader, string line, string more = "") =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 2 {{\n  notes \"1:0:4:60:100 2:0:4:60:100\"\n  {line}\n}}\n"
        + Readers[reader] + "  from tune.notes -> notes\n}\n" + more + "master master {\n  from keys.audio -> audio\n}\n";

    private static async Task<byte[]> Sound(EngineRig rig, string song, string block = "keys")
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.True(b.TakeId is not null, $"{b.Block}: {b.Status} {b.Message}"));
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!).Data.Single(d => d.Role == "audio").DataId);
        using MemoryStream m = new();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static float[][] Sides(byte[] wav)
    {
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
            return [left, right];
        }

        StereoBuffer both = ChannelAudio.Decode(wav).Buffer;
        return [[.. both.Left.Select(x => (float)x)], [.. both.Right.Select(x => (float)x)]];
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("piano")]
    [InlineData("modal")]
    [Trait("Speed", "Slow")]
    public async Task A_random_pan_is_the_drawn_pan_from_ample_4_and_the_centre_before(string reader)
    {
        using EngineRig rig = await RigAsync();
        const string random = "pan random(0.5, -100, 100, seed=5)";
        foreach (int version in new[] { 1, 2, 3 })
        {
            Assert.Equal(await Sound(rig, Song(version, reader, "pan 0")), await Sound(rig, Song(version, reader, random)));
        }

        float[][] moved = Sides(await Sound(rig, Song(4, reader, random)));
        IReadOnlyList<(long Sample, int Value)> points = RandomCurves.Points("random(0.5, -100, 100, seed=5)", 2 * Half, 44100);
        for (int half = 0; half < 4; half++)
        {
            // while a value is held the sound is the sound with that value as its pan
            int from = half * Half, to = from + Half - 1, drawn = points.Last(p => p.Sample <= from).Value;
            float[][] still = Sides(await Sound(rig, Song(4, reader, $"pan {drawn}")));
            for (int side = 0; side < 2; side++) Assert.Equal(still[side][from..to], moved[side][from..to]);
        }

        Assert.True(points.Take(8).Select(p => p.Value).Distinct().Count() > 2);
    }

    [Theory]
    [InlineData("gm", "pan random(0.5, -100, 100, seed=5)", "pan 0")]
    [InlineData("midi-render", "pan random(0.5, -100, 100, seed=5)", "pan 0")]
    [InlineData("sources", "modwheel random(0.5, 0, 100, seed=5)", "modwheel 0")]
    [InlineData("sources", "cc \"74=walk(0.5, 0, 127, 60, seed=5)\"", "cc \"74=0\"")]
    [Trait("Speed", "Slow")]
    public async Task A_block_that_reads_the_controller_followed_it_in_every_version(string reader, string random, string still)
    {
        using EngineRig rig = await RigAsync();
        foreach (int version in new[] { 3, 4 }) Assert.NotEqual(await Sound(rig, Song(version, reader, still)), await Sound(rig, Song(version, reader, random)));
        // the word of the new reading changes nothing for it
        Assert.Equal(await Sound(rig, Song(3, reader, random)), await Sound(rig, Song(3, reader, random + "\n  level-curves exact")));
    }

    public static TheoryData<string, string> Calls()
    {
        TheoryData<string, string> data = [];
        foreach (string reader in new[] { "gm", "midi-render", "synth", "sources" })
        {
            foreach (string line in new[]
            {
                "volume wobble(2)", "pan wobble(2)", "modwheel wobble(2)", "sustain wobble(2)", "reverb_send wobble(2)", "chorus_send wobble(2)", "cc \"74=wobble(2) 1=40\"",
            })
            {
                data.Add(reader, line);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Calls))]
    [Trait("Speed", "Slow")]
    public async Task A_call_that_is_no_curve_sounds_the_same_after_the_migration(string reader, string line)
    {
        using EngineRig rig = await RigAsync();
        string old = Song(3, reader, line);
        byte[] before = await Sound(rig, old);
        Assert.Equal(before, await Sound(rig, AmpleMigration.Plan(old, EngineRig.Spec).Text));
        // the pan of a synth with a source on it has two readers, so the new sound may differ there
        string written = AmpleMigration.Plan(old, EngineRig.Spec, newSound: _ => true).Text;
        if (reader == "sources" && line.StartsWith("pan", StringComparison.Ordinal)) await Sound(rig, written);
        else Assert.Equal(before, await Sound(rig, written));
    }

    [Theory]
    [InlineData("pan wobble(2)")]
    [InlineData("pan random(0.5, -100, 100, seed=5)")]
    public async Task A_clip_for_a_gm_and_a_piano_keeps_both_sounds(string line)
    {
        using EngineRig rig = await RigAsync();
        string old = Song(3, "gm", line, "piano grand at 1 for 2 {\n  from tune.notes -> notes\n}\n"), kept = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Equal(await Sound(rig, old), await Sound(rig, kept));
        Assert.Equal(await Sound(rig, old, "grand"), await Sound(rig, kept, "grand"));
    }
}
