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

    // ---- every file option of every template (issue 3284)

    private static byte[] Changed(byte[] bytes, int at)
    {
        byte[] other = [.. bytes];
        other[at] ^= 0x10;
        return other;
    }

    // one note of 60 or 64 in a file of its own
    private static byte[] Midi(byte note) =>
    [
        .. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8, 0, 0, 0, 12, 0, 0x90, note, 100, 96, 0x80, note, 0, 0, 0xFF, 0x2F, 0,
    ];

    private static byte[] Font() => File.ReadAllBytes(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "sf2-twin", "fonts", "plain.sf2"));

    private static byte[] Utf(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    private static string Sequence(int note) => $"sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead 1:1:1:{note}:100\nplaylist\n  clip p track=1 at=1 for=1\n";

    private static string Tracker(string sample, string note) =>
        $"tracker 1\nformat it\nchannel 1\nsample 1 \"x\" {sample} rate 8363 volume 64\npattern 0 rows 4 {{\n  0 1 {note} 01\n}}\nsequence 1 {{ 0 }} speed 6\n";

    // An option with a file: the lines of the block, the file, and its bytes before and after. The lines name nothing but this file.
    private static readonly Dictionary<string, (string Body, string File, byte[] Before, byte[] After)> FileOptions = new(StringComparer.Ordinal)
    {
        ["ambience.file"] = ("  file f.wav\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["convolution.file"] = ("  ir file\n  file f.wav\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["drum-voice.file"] = ("  file f.ampledrum\n  pattern kick:x...\n", "f.ampledrum", Utf("voice kick { preset 808-kick }\n"),
            Utf("voice kick { preset 808-kick  level -6 dB }\n")),
        ["gm.file"] = ("  file f.sf2\n  program 5\n", "f.sf2", Font(), Changed(Font(), 400)),
        ["import-amplet.file"] = ("  file f\n", "f.amplet", Utf(Inner(60)), Utf(Inner(64))),
        ["import-audio.file"] = ("  file f.wav\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["lyrics.file"] = ("  file f.lyr\n", "f.lyr", Utf("[00:00.00]one\n"), Utf("[00:00.00]two\n")),
        ["macro.wavetable-bank"] = ("  engine wavetable\n  wavetable-bank f.bin\n", "f.bin", new byte[4096], Changed(new byte[4096], 1000)),
        ["macro.terrain"] = ("  engine wave-terrain\n  terrain f.bin\n", "f.bin", new byte[4096], Changed(new byte[4096], 1000)),
        ["macro.six-op-bank"] = ("  engine six-op-a\n  six-op-bank f.bin\n", "f.bin", new byte[4096], Changed(new byte[4096], 1000)),
        ["midi-render.file"] = ("  file f.sf2\n  program 5\n", "f.sf2", Font(), Changed(Font(), 400)),
        ["midi.file"] = ("  file f.mid\n", "f.mid", Midi(60), Midi(64)),
        ["opl.file"] = ("  file f.txt\n", "f.txt",
            Utf("21 31 4F 00 F2 D2 52 73 00 00 0C 00"), Utf("21 21 1F 00 F2 F2 25 25 00 00 0A 00")),
        ["sampler.file"] = ("  file f.wav\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["sequencer.file"] = ("  file f.ampleseq\n", "f.ampleseq", Utf(Sequence(60)), Utf(Sequence(64))),
        ["tracker.file"] = ("  file f.ampletracker\n", "f.ampletracker", Utf(Tracker("empty", "C-5")), Utf(Tracker("empty", "D-5"))),
        // the options in the sections, which the templates have as plain text
        ["sampler zone.file"] = ("  zone 1 { file f.wav  keys 0-127  root 60 }\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["sampler sfz.file"] = ("  sfz { file f.sfz }\n", "f.sfz", Utf(Pad("<global> volume=-6\n")), Utf(Pad("<global> volume=-12\n"))),
        ["synth osc.sample"] = ("  osc 1 { wave sample  sample f.wav }\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["synth osc.table"] = ("  osc 1 { wave wavetable  table f.wav }\n", "f.wav", Wav.Encode(Tone(9000), Rate), Wav.Encode(Tone(4000), Rate)),
        ["synth voice.tuning"] = ("  osc 1 { wave saw }\n  voice { tuning f.scl }\n", "f.scl", Utf("! f.scl\nx\n 1\n!\n2/1\n"), Utf("! f.scl\nx\n 2\n!\n3/2\n2/1\n")),
    };

    // An option that is not in the table above, with the reason.
    private static readonly Dictionary<string, string> OtherOptions = new(StringComparer.Ordinal)
    {
        ["ai-voice.voice_sample"] = "needs the voice program of the machine; its plan pins ReferenceFile",
        ["voice-clone.file"] = "needs the voice program of the machine; its plan pins ReferenceFile",
        ["midi.source-file"] = "never read by the build: the file an editable variant was made from",
        ["midi.variant-file"] = "never read by the build: the file an editable variant was written to",
        ["tracker.samples"] = "a folder: the sample in it is TrackerFiles.Of, see TrackerCacheTests",
    };

    // a midi block plays the General MIDI pack, so its take needs that pack: a test of its own
    public static TheoryData<string> OptionsWithAFile => [.. FileOptions.Keys.Where(k => k != "midi.file")];

    // the others are no instrument that plays live, or are keyed by the planner: a convolution (SampleFileList), a drum-voice (DrumVoiceIdentity)
    public static TheoryData<string> OptionsOfLiveTwins =>
        [.. FileOptions.Keys.Where(k => Ample.Audio.Streaming.StreamingInstruments.Types.Contains(k.Split('.', ' ')[0])
            && !k.StartsWith("drum-voice", StringComparison.Ordinal))];

    private static string Inner(int note) =>
        $"composition \"i\" {{ ample 1  tempo 120  master-seed 1 }}\n"
        + $"midi-clip c at 1 for 1 {{\n  notes 1:0:1:{note}:100\n}}\n"
        + "synth s {\n  from c.notes -> notes\n}\nmaster m {\n  from s.audio -> audio\n}\n";

    [Fact]
    public void Every_file_option_of_every_template_is_in_the_table()
    {
        string[] options =
        [
            .. EngineRig.Spec.Templates.SelectMany(t => t.Value.ParameterSpecs.Where(p => p.Value.Kind == "file").Select(p => $"{t.Key}.{p.Key}"))
                .Order(StringComparer.Ordinal),
        ];
        Assert.True(options.Length >= 20, string.Join(' ', options));
        Assert.Equal(options, FileOptions.Keys.Where(k => !k.Contains(' ')).Concat(OtherOptions.Keys).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(OptionsWithAFile))]
    public Task Other_bytes_in_the_file_of_an_option_are_a_new_take(string option) => OtherBytesAreANewTake(option);

    [PackFact("licensed/musescore-general/MuseScore_General.sf2")]
    public Task Other_bytes_in_the_file_of_a_midi_block_are_a_new_take() => OtherBytesAreANewTake("midi.file");

    private async Task OtherBytesAreANewTake(string option)
    {
        (string body, string file, byte[] before, byte[] after) = FileOptions[option];
        void Prepare(string root)
        {
            Wave(root, "a.wav", 9000);   // what the SFZ file plays
            Put(root, file, before);
        }

        await ChangeMakesNewTake(option.Split('.', ' ')[0], body, Prepare, root => Put(root, file, after));
    }

    /// <summary>The key of a live twin (Pulse, the keys, Listen in the roll) names the same files as the plan of the build.</summary>
    [Theory]
    [MemberData(nameof(OptionsOfLiveTwins))]
    public void Other_bytes_in_the_file_of_an_option_are_another_key_for_its_live_twin(string option)
    {
        (string body, string file, byte[] before, byte[] after) = FileOptions[option];
        string type = option.Split('.', ' ')[0];
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(type, body), EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        Wave(folder, "a.wav", 9000);
        Put(folder, file, before);
        string first = Key();
        Assert.Equal(first, Key());
        DateTime written = File.GetLastWriteTimeUtc(Path.Combine(folder, file));
        Put(folder, file, after);

        // the live key names a file by its size and time, and a file system can give two writes within a few milliseconds the same time: this write is a later one
        File.SetLastWriteTimeUtc(Path.Combine(folder, file), written.AddSeconds(1));
        Assert.NotEqual(first, Key());

        string Key() => Ample.Audio.Streaming.StreamingInstruments.SampleFilesIdentity(block, folder)
            + Ample.Audio.Streaming.StreamingInstruments.SoundFontIdentity(block, EngineRig.Spec.Templates[type], folder);
    }

    [Fact]
    public void A_block_without_a_file_option_has_no_file_in_its_live_key()
    {
        foreach ((string type, string body) in new[] { ("macro", "  engine wave-terrain\n"), ("synth", "  osc 1 { wave saw }\n"), ("synth", ""), ("opl", "") })
        {
            using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
            BlockNode block = Parser.Parse(Song(type, body), EngineRig.Spec).Blocks.Single(b => b.Name == "b");
            Assert.Equal("", Ample.Audio.Streaming.StreamingInstruments.SampleFilesIdentity(block, folder));
        }
    }
}
