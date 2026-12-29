using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary><c>tail-bars</c> of an import-audio: the file sounds on after its placement, into the tail of the master, and the song is not longer for it.</summary>
[Trait("Category", "Engine")]
public sealed class TailBarsTests
{
    // the song lasts two bars of two seconds and the file three
    private static string Song(string more, string tail = "on") => "composition \"tail\" { ample 4  takes 16  tempo 120  master-seed 7 }\n"
        + $"import-audio ring at 1 for 2 {{\n  file ring.wav\n{more}}}\nvolume after {{\n  gain -2 dB\n  from ring.audio -> audio\n}}\n"
        + $"mixer sum {{\n  from after.audio -> audio1\n}}\nmaster out {{\n  tail {tail}\n  from sum.audio -> audio\n}}\n";

    private static async Task<(string Sha, int Frames)> BuiltAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[] sound = [.. Enumerable.Range(0, 3 * P.Bar).Select(i => (short)(6000 * Math.Sin(i * 0.05)))];
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "ring.wav"), Wav.Encode(sound, P.Rate));
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(2, rig.Engine.SongBars(doc));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        byte[] master = rig.Master(built);   // the take of the block runs on; this is the song as it comes out
        return (rig.MasterSha(built), (master.Length - 44) / (2 * BitConverter.ToInt16(master, 22)));
    }

    [Fact]
    public async Task The_file_sounds_on_into_the_tail()
    {
        (string plain, int cut) = await BuiltAsync(Song(string.Empty));
        (_, int whole) = await BuiltAsync(Song("  tail-bars 1\n"));
        Assert.Equal(2 * P.Bar, cut);
        Assert.InRange(whole, (3 * P.Bar) - 2, 3 * P.Bar);
        Assert.Equal(plain, (await BuiltAsync(Song("  tail-bars 0\n"))).Sha);
        Assert.Equal(2 * P.Bar, (await BuiltAsync(Song("  tail-bars 1\n", tail: "off"))).Frames);   // a song without a tail ends at its last bar
    }

    [Fact]
    public void What_reads_the_file_lasts_as_long_and_live_play_knows_it()
    {
        AmpleDocument doc = EngineRig.Parse(Song("  tail-bars 1\n"));
        foreach (string name in (string[])["ring", "after"])
        {
            Assert.Equal(3, BuildEngine.EffectiveBars(doc.Blocks.Single(b => b.Name == name), doc, BuildFiles.None, EngineRig.Spec));
        }

        Assert.Equal(3, BuildEngine.SoundingBars(doc, BuildFiles.None, EngineRig.Spec));
    }

    [Fact]
    public async Task The_takes_of_a_song_without_the_word_are_those_of_before_it_was_there()
    {
        // the templates as they were before the word came: a take with another identity would be made again, in every old song
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec");
        Dictionary<string, string> files = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);
        JsonObject template = JsonNode.Parse(files["templates/import-audio.json"])!.AsObject();
        JsonArray parameters = template["parameters"]!.AsArray();
        parameters.Remove(parameters.Single(p => (string?)p!["name"] == TailBars.Parameter));
        files["templates/import-audio.json"] = template.ToJsonString();
        SpecData before = SpecData.FromFiles(files);

        using EngineRig rig = await EngineRig.CreateAsync();
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "ring.wav"), Wav.Encode(new short[P.Bar], P.Rate));
        async Task<string?[]> Takes(BuildEngine engine, SpecData spec, string more) =>
            [.. (await engine.BuildAsync(Parser.Parse(Song(more), spec))).Blocks.OrderBy(b => b.Block, StringComparer.Ordinal).Select(b => b.TakeId)];
        string?[] old = await Takes(new BuildEngine(rig.Bank, before, rig.ProjectId, rig.ProjectRoot), before, string.Empty);
        Assert.DoesNotContain(null, old);
        Assert.Equal(old, await Takes(rig.Engine, EngineRig.Spec, string.Empty));
        Assert.Equal(old, await Takes(rig.Engine, EngineRig.Spec, "  tail-bars 0\n"));
        Assert.NotEqual(old, await Takes(rig.Engine, EngineRig.Spec, "  tail-bars 1\n"));
    }
}
