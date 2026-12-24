using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The old reading of a random level (<see cref="ClipLevels.IsDrawnLegacy"/>) in a clip that begins again at every placement: a gm and a midi-render follow it, and every other instrument plays
/// what it plays without the level, as a clip without <c>placements restart</c> does. The clip writes the curve out as points, and those moved every instrument.
/// </summary>
public sealed class ClipPlacementLevelsTests
{
    private const string Volume = "random(0.5, -30, 0, seed=5)", Expression = "walk(0.25, -20, 0, 6, seed=3)";
    private const string Legacy = "  level-curves ample-legacy-v0.3.1\n";

    // two bars, placed twice: written out for both placements, or once with placements restart
    private static string Song(int version, string type, string lines, bool restart) =>
        $"composition \"p\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 2, 5 for 2 {{\n  notes \"1:0:4:60:100 2:0:4:60:100"
        + (restart ? "\"\n  placements restart\n" : " 5:0:4:60:100 6:0:4:60:100\"\n") + lines
        + $"}}\n{type} keys at 1 for 6 {{\n  from tune.notes -> notes\n}}\nmaster master {{\n  tail off\n  from keys.audio -> audio\n}}\n";

    private static async Task<(float[] Left, float[] Right)> Sound(EngineRig rig, string song)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.True(b.TakeId is not null, $"{b.Block}: {b.Status} {b.Message}"));
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "keys").TakeId!).Data.Single(d => d.Role == "audio").DataId);
        using MemoryStream m = new();
        s.CopyTo(m);
        byte[] wav = m.ToArray();
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
            return (left, right);
        }

        StereoBuffer sound = ChannelAudio.Decode(wav).Buffer;
        return ([.. sound.Left.Select(x => x / 32768f)], [.. sound.Right.Select(x => x / 32768f)]);
    }

    public static TheoryData<int, string, string> Old()
    {
        TheoryData<int, string, string> data = [];
        foreach (string type in new[] { "synth", "piano" })
        {
            foreach (string line in new[] { "volume " + Volume, "expression " + Expression, "pan random(0.5, -80, 80, seed=5)", "pan walk(0.5, -80, 80, 30, seed=5)", "volume random(0.5)" })
            {
                foreach (int version in new[] { 1, 3 }) data.Add(version, type, "  " + line + "\n");
                if (line != "volume random(0.5)") data.Add(4, type, "  " + line + "\n" + Legacy);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Old))]
    public async Task An_instrument_that_does_not_follow_a_random_level_does_not_follow_it_with_placements_either(int version, string type, string lines)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (float[] left, float[] right) = await Sound(rig, Song(version, type, lines, restart: false));   // main gives these samples too
        (float[] againLeft, float[] againRight) = await Sound(rig, Song(version, type, lines, restart: true));
        Assert.Contains(left, x => x != 0);
        Assert.Equal(left, againLeft);
        Assert.Equal(right, againRight);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_random_bend_bends_nothing_with_placements_either(int version)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Assert.Equal((await Sound(rig, Song(version, "synth", string.Empty, restart: true))).Left,
            (await Sound(rig, Song(version, "synth", "  bend random(0.5, -100, 100, seed=5)\n", restart: true))).Left);
    }

    // a new song: every instrument follows the level, and it begins again with the notes
    [Theory]
    [InlineData("volume " + Volume)]
    [InlineData("expression " + Expression)]
    public async Task In_a_new_song_the_level_begins_again_at_every_placement(string line)
    {
        const int bar = 88200;
        using EngineRig rig = await EngineRig.CreateAsync();
        float[] plain = (await Sound(rig, Song(4, "synth", string.Empty, restart: true))).Left, moved = (await Sound(rig, Song(4, "synth", $"  {line}\n", restart: true))).Left;
        Assert.NotEqual(plain, moved);
        for (int at = 2000; at < 2 * bar; at += 5000)
        {
            Assert.Equal(Level(at), Level(at + (4 * bar)), 0.001);
        }

        double Level(int from) => Rms(moved, from) / Math.Max(1e-9, Rms(plain, from));
    }

    // what a gm and a midi-render read: the points, with the word that says who else follows them
    [Theory]
    [InlineData(3, "", true)]
    [InlineData(4, Legacy, true)]
    [InlineData(4, "", false)]
    public async Task The_clip_says_who_follows_the_points(int version, string more, bool marked)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song(version, "synth", $"  volume {Volume}\n  modwheel random(0.5, 0, 100, seed=2)\n" + more, restart: true)));
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "tune").TakeId!).Data.Single(d => d.Role == "notes").DataId);
        using StreamReader reader = new(s);
        string notes = await reader.ReadToEndAsync();
        Assert.Equal(2, notes.Split("\"value\":\"auto(").Length - 1);
        Assert.Equal(marked ? 1 : 0, notes.Split("\"drawn\":false").Length - 1);   // the modwheel reaches the same blocks either way
    }

    private static double Rms(float[] x, int from)
    {
        double sum = 0;
        for (int i = from; i < from + 2000; i++) sum += (double)x[i] * x[i];
        return Math.Sqrt(sum / 2000);
    }
}
