using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>random(...) and walk(...) as the level of a clip, as they sound (issue 3136): every instrument follows them from ample 4, with the values a gm gets.</summary>
public sealed class ClipLevelCurvesRenderTests
{
    private const string Random = "random(0.5, -30, 0, seed=5)";
    private const int Bar = 88200;

    // one long note over eight bars: its level is the level of the clip
    private static string Song(int version, string type, string levels, string more = "") =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 8 {{\n  notes \""
        + string.Join(' ', Enumerable.Range(1, 8).Select(b => $"{b}:0:4:60:100")) + $"\"\n{levels}}}\n"
        + $"{type} keys at 1 for 8 {{\n  from tune.notes -> notes\n}}\n{more}master master {{\n  tail off\n  from keys.audio -> audio\n}}\n";

    private static async Task<(float[] Left, BuildReport Report)> Build(EngineRig rig, string song, BuildOptions? options = null)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song), options);
        Assert.All(report.Blocks, b => Assert.True(b.TakeId is not null, $"{b.Block}: {b.Status} {b.Message}"));
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "keys").TakeId!).Data.Single(d => d.Role == "audio").DataId);
        using MemoryStream m = new();
        s.CopyTo(m);
        byte[] wav = m.ToArray();
        return (FloatTake.Is(wav) ? FloatTake.Decode(wav).Left : [.. ChannelAudio.Decode(wav).Buffer.Left.Select(x => x / 32768f)], report);
    }

    private static double Rms(float[] x, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += (double)x[i] * x[i];
        return Math.Sqrt(sum / count);
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("piano")]
    [InlineData("modal")]
    [Trait("Speed", "Slow")]
    public async Task Ample_4_follows_the_curve_and_the_older_versions_play_what_they_played(string type)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (int version in new[] { 1, 2, 3 })
        {
            float[] plain = (await Build(rig, Song(version, type, string.Empty))).Left;
            Assert.Equal(plain, (await Build(rig, Song(version, type, $"  volume {Random}\n"))).Left);
            Assert.Equal(plain, (await Build(rig, Song(version, type, "  volume wobble(2)\n"))).Left);
        }

        float[] full = (await Build(rig, Song(4, type, string.Empty))).Left, moved = (await Build(rig, Song(4, type, $"  volume {Random}\n"))).Left;
        // half a bar per value: in the middle of each the level is the drawn one, the value a gm gets
        IReadOnlyList<(long Sample, int Value)> points = RandomCurves.Points(Random, Bar, 44100);
        for (int half = 0; half < 16; half++)
        {
            int at = (half * Bar / 2) + 2000, drawn = points.Last(p => p.Sample <= at).Value;
            if (Rms(full, at, 4000) < 0.001) continue;   // the note has died away
            Assert.Equal(drawn, 20 * Math.Log10(Rms(moved, at, 4000) / Rms(full, at, 4000)), 0.05);
        }

        Assert.Equal(moved, (await Build(rig, Song(3, type, $"  volume {Random}\n  level-curves exact\n"))).Left);
        Assert.Equal(full, (await Build(rig, Song(4, type, $"  volume {Random}\n  level-curves ample-legacy-v0.3.1\n"))).Left);
    }

    [Theory]
    [InlineData("random(0.3, -30, 0, seed=5)")]
    [InlineData("walk(0.13, -30, 0, 6, seed=5)")]
    [InlineData("random(0.7s, -30, 0, seed=5)")]
    public async Task A_range_has_the_values_of_the_same_place_in_the_whole_song(string curve)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = Song(4, "synth", $"  volume {curve}\n");
        float[] Master(BuildReport report) => FloatTake.Is(rig.Master(report)) ? FloatTake.Decode(rig.Master(report)).Left
            : [.. ChannelAudio.Decode(rig.Master(report)).Buffer.Left.Select(x => x / 32768f)];
        float[] whole = Master((await Build(rig, song)).Report), plain = Master((await Build(rig, Song(4, "synth", string.Empty))).Report);
        float[] part = Master((await Build(rig, song, new BuildOptions(Range: new BarRange(4, 2)))).Report);
        Assert.Equal(2 * Bar, part.Length);
        Assert.NotEqual(plain[(3 * Bar)..(5 * Bar)], part);
        Assert.Equal(whole[(3 * Bar)..(5 * Bar)], part);
    }

    [Theory]
    [InlineData("synth", "")]
    [InlineData("synth", "piano grand at 1 for 8 {\n  from tune.notes -> notes\n}\n")]
    [Trait("Speed", "Slow")]
    public async Task The_migration_keeps_the_sound_or_the_curve(string type, string more)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(3, type, $"  volume {Random}\n  expression wobble(2)\n", more);
        string kept = AmpleMigration.Plan(old, EngineRig.Spec).Text, written = AmpleMigration.Plan(old, EngineRig.Spec, newSound: _ => true).Text;
        Assert.Equal((await Build(rig, old)).Left, (await Build(rig, kept)).Left);
        Assert.Equal((await Build(rig, Song(4, type, $"  volume {Random}\n", more))).Left, (await Build(rig, written)).Left);
    }

    // the notes and the identity of a clip of ample 3 with a random level, as the code before this change made them (main 1d8cecd59)
    [Fact]
    public async Task An_older_clip_keeps_its_notes_and_no_plan_knows_the_line()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = (await Build(rig, Song(3, "synth", $"  volume {Random}\n"))).Report;
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "tune").TakeId!).Data.Single(d => d.Role == "notes").DataId);
        using StreamReader reader = new(s);
        Assert.EndsWith($"\"controls\":[{{\"cc\":7,\"value\":\"{Random}\",\"unit\":\"db\"}}]}}", await reader.ReadToEndAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(ClipLevels.DrawnParameter, rig.Bank.GetPlan(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "tune").TakeId!).PlanId).Plan.SettingsJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [Trait("Speed", "Slow")]
    public async Task A_song_with_a_later_tempo_follows_the_curve_in_every_version(int version)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        float[] full = (await Build(rig, Later(Song(version, "synth", string.Empty)))).Left, moved = (await Build(rig, Later(Song(version, "synth", $"  volume {Random}\n")))).Left;
        Assert.NotEqual(full, moved);
        AmpleDocument doc = EngineRig.Parse(Later(Song(3, "synth", $"  volume {Random}\n")));
        Assert.DoesNotContain(SoundChanges.Rows(doc, 4), r => r.Change.Key == "ClipLevels.DrawnFrom");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1157");
    }

    private static string Later(string song) => song.Replace("tempo 120 ", "tempo 120  tempo 140 at 3 ", StringComparison.Ordinal);
}
