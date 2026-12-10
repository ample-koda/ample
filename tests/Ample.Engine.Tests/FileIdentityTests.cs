using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The content of every file a block reads is part of its take: change only that file (the song text stays the same) and the block is rendered again.</summary>
[Trait("Category", "Sampler")]
public sealed class FileIdentityTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-fileid-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static short[] Tone(short level)
    {
        short[] s = new short[4000];
        for (int i = 0; i < s.Length; i++) s[i] = (short)(level * Math.Sin(i * 0.05));
        return s;
    }

    private static void Wave(string root, string rel, short level) => Put(root, rel, Wav.Encode(Tone(level), Rate));

    private static void Put(string root, string rel, byte[] bytes)
    {
        string path = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static void Text(string root, string rel, string text) => Put(root, rel, System.Text.Encoding.UTF8.GetBytes(text));

    private static string Pad(string head) => head + "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60" + Environment.NewLine;

    private static string Song(string type, string body, string input = "notes") =>
        "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nmidi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
        + $"{type} b at 1 for 1 {{\n  from c.notes -> notes\n{body}}}\n";

    private async Task<(string Root, BuildEngine Engine)> RigAsync()
    {
        string root = Path.Combine(folder, "proj");
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        return (root, new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root));
    }

    // builds, runs the change that touches one file only, builds again: the block must be a new take
    private async Task ChangeMakesNewTake(string type, string body, Action<string> prepare, Action<string> change)
    {
        (string root, BuildEngine engine) = await RigAsync();
        prepare(root);
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(type, body), EngineRig.Spec);
        AmpleDocument later = Parser.Parse(Song(type, body), EngineRig.Spec);   // the gate is per thread: both are read before the first await
        Assert.True(doc.Blocks.Single(b => b.Name == "b").Sections.Count > 0 || !body.Contains((char)123), string.Join(";", doc.Diagnostics.Select(d => d.Code + d.Message)));
        BuildReport first = await engine.BuildAsync(doc);
        BlockResult one = first.Blocks.Single(b => b.Block == "b");
        Assert.True(one.Status is "rendered" or "cached", one.Message);
        change(root);
        BuildReport again = await engine.BuildAsync(later);
        BlockResult two = again.Blocks.Single(b => b.Block == "b");
        Assert.True(two.Status == "rendered", two.Status + ": " + two.Message);
        Assert.NotEqual(one.TakeId, two.TakeId);
    }

    [Fact]
    public Task A_changed_sfz_file_of_a_sampler_section_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  sfz { file samples/pad.sfz }\n",
        r => { Wave(r, "samples/a.wav", 9000); Text(r, "samples/pad.sfz", "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60 volume=-6\n"); },
        r => Text(r, "samples/pad.sfz", "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60 volume=-12\n"));

    [Fact]
    public Task A_changed_wav_of_an_sfz_section_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  sfz { file samples/pad.sfz }\n",
        r => { Wave(r, "samples/a.wav", 9000); Text(r, "samples/pad.sfz", "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60\n"); },
        r => Wave(r, "samples/a.wav", 4000));

    [Fact]
    public Task A_changed_include_of_an_sfz_section_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  sfz { file samples/pad.sfz }\n",
        r => { Wave(r, "samples/a.wav", 9000); Text(r, "samples/inc.sfz", "<group> volume=-6\n"); Text(r, "samples/pad.sfz", Pad("#include \"inc.sfz\"\n")); },
        r => Text(r, "samples/inc.sfz", "<group> volume=-12\n"));

    [Fact]
    public Task A_changed_wav_below_a_default_path_of_an_sfz_section_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  sfz { file samples/pad.sfz }\n",
        r => { Wave(r, "samples/wavs/a.wav", 9000); Text(r, "samples/pad.sfz", "<global> default_path=wavs/\n<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60\n"); },
        r => Wave(r, "samples/wavs/a.wav", 4000));

    [Fact]
    public Task A_changed_wav_of_a_zone_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  zone 1 { file hit.wav  keys 0-127  root 60 }\n",
        r => Wave(r, "hit.wav", 9000), r => Wave(r, "hit.wav", 4000));

    [Fact]
    public Task A_changed_wav_of_a_release_sample_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  file hit.wav\n  mode hold\n  release-sample { file rel.wav }\n",
        r => { Wave(r, "hit.wav", 9000); Wave(r, "rel.wav", 9000); }, r => Wave(r, "rel.wav", 4000));

    [Fact]
    public Task A_changed_file_of_a_sampler_is_a_new_take() => ChangeMakesNewTake(
        "sampler", "  file hit.wav\n", r => Wave(r, "hit.wav", 9000), r => Wave(r, "hit.wav", 4000));

    [Fact]
    public Task A_changed_wav_of_an_sfz_set_of_a_guitar_is_a_new_take() => ChangeMakesNewTake(
        "guitar", "  set samples/pad.sfz\n",
        r => { Wave(r, "samples/a.wav", 9000); Text(r, "samples/pad.sfz", "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60\n"); },
        r => Wave(r, "samples/a.wav", 4000));

    [Fact]
    public Task A_changed_wav_of_a_synth_table_is_a_new_take() => ChangeMakesNewTake(
        "synth", "  osc 1 { wave wavetable  table t.wav }\n", r => Wave(r, "t.wav", 9000), r => Wave(r, "t.wav", 4000));

    [Fact]
    public Task A_changed_ir_file_of_a_convolution_is_a_new_take() => ChangeMakesNewTake(
        "convolution", "  ir file\n  file ir.wav\n", r => Wave(r, "ir.wav", 9000), r => Wave(r, "ir.wav", 4000));

    [Fact]
    public Task A_changed_file_of_an_ambience_is_a_new_take() => ChangeMakesNewTake(
        "ambience", "  file amb.wav\n", r => Wave(r, "amb.wav", 9000), r => Wave(r, "amb.wav", 4000));

    [Fact]
    public Task A_changed_ampledrum_file_is_a_new_take() => ChangeMakesNewTake(
        "drum-voice", "  file drums/kit.ampledrum\n  pattern kick:x...\n",
        r => Text(r, "drums/kit.ampledrum", "voice kick { preset 808-kick }\n"), r => Text(r, "drums/kit.ampledrum", "voice kick { preset 808-kick  level -6 dB }\n"));
}
