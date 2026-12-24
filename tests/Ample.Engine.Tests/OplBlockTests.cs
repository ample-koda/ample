using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>The opl block (FN-01 to FN-04): the same samples as a module that plays the sound, every option in the registers and in the sound, its files, and what
/// happens when there are more notes than voices. Its live twin is in <see cref="PulseMdaTwinTests"/>.</summary>
public sealed class OplBlockTests
{
    private const int Rate = 44_100;
    private const string Reference = "21 31 4F 00 F2 D2 52 73 00 00 0C 00";

    private static string Song(IEnumerable<string> body) =>
        "composition \"t\" { ample 4  tempo 125  master-seed 1 }\nopl b at 1 for 1 {\n" + string.Concat(body.Select(l => "  " + l + "\n")) + "}\n";

    private static BlockNode Block(params string[] body) => EngineRig.Parse(Song(body)).Blocks.Single(b => b.Name == "b");

    private static OplSound SoundOf(BlockNode block, string root = "") => OplRenderer.SoundOf(root, block, EngineRig.Spec.Templates["opl"]);

    private static float[] Play(OplSound sound, int frames, params OplNote[] notes)
    {
        OplEngine engine = new(sound, null, notes, Rate, 125, frames);
        float[] left = new float[frames], right = new float[frames], both = new float[2 * frames];
        engine.Render(left, right);
        for (int i = 0; i < frames; i++) (both[2 * i], both[(2 * i) + 1]) = (left[i], right[i]);
        return both;
    }

    private static JsonElement Corpus(string name)
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "opl", name)));
        return file.RootElement.Clone();
    }

    // a module of one FM sample that is struck once, at C-5 (key 60), and what the player of the tracker core makes of it
    private static float[] Module(string bytes, int volume, int frames)
    {
        string folder = Directory.CreateTempSubdirectory("ample-opl-").FullName;
        try
        {
            string text = "tracker 1\nformat s3m\nspeed 6  tempo 125\nchannel 1 \"Lead\"\nsample 1 \"fm\" opl " + bytes + " rate 8363 volume 64\n"
                + "pattern 0 \"A\" rows 64 {\n   0  1 C-5 01 v" + volume.ToString(CultureInfo.InvariantCulture) + "\n}\nsequence 1 \"Main\" { 0 }\n";
            File.WriteAllText(Path.Combine(folder, "fm.ampletracker"), text);
            TrackerLoadResult read = TrackerFiles.TryLoadFile(BuildFiles.Of(folder, null), "fm.ampletracker", null, TrackerLimits.Default, CancellationToken.None);
            TrackerLoaded loaded = read.Loaded ?? throw new InvalidOperationException(read.Message);
            TrackerPlayOptions options = TrackerSongs.Settings(loaded, TrackerSongs.Block()).Options;
            float[] sound = new float[2 * frames];
            new TrackerPlayer(TrackerPlayer.Prepare(loaded.Module, options, TrackerLimits.Default, CancellationToken.None)).Render(sound, frames);
            return sound;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [Trait("Tracker", "FN-01")]
    [InlineData(Reference, 64, 127)]
    [InlineData(Reference, 32, 64)]
    [InlineData("02 01 1A 00 F4 F3 36 44 00 01 0E 00", 64, 127)]
    [InlineData("21 21 14 0A F0 F0 07 07 00 02 01 00", 64, 127)]
    public void A_note_is_what_a_module_plays_with_the_same_bytes(string bytes, int volume, int velocity)
    {
        int frames = 8 * TrackerSongs.Row;
        float[] want = Module(bytes, volume, frames);
        float[] got = Play(SoundOf(Block($"file \"{bytes}\"")), frames, new OplNote(0, 2L * frames, 60, velocity));
        Assert.True(TrackerRig.Peak(want) > 0.005, "the module is heard");
        TrackerRig.Same(want, got, 1e-6f);
    }

    [Fact]
    [Trait("Tracker", "FN-02")]
    public void The_presets_are_the_bytes_of_the_corpus()
    {
        JsonElement corpus = Corpus("presets.json");
        Assert.Equal(corpus.GetProperty("neutral").GetString(), OplPresets.Find(OplPresets.None)!.ToHex());
        (string, string)[] want = [.. corpus.GetProperty("presets").EnumerateArray().Select(p => (p[0].GetString()!, p[1].GetString()!))];
        Assert.Equal(want, OplPresets.Names.Skip(1).Select(n => (n, OplPresets.Find(n)!.ToHex())));
        Assert.Equal(OplPresets.Names, EngineRig.Spec.Templates["opl"].ParameterSpecs["preset"].Options!);
    }

    [Fact]
    [Trait("Tracker", "FN-02")]
    [Trait("Tracker", "FN-03")]
    public void Every_block_of_the_corpus_writes_its_registers_or_is_refused()
    {
        foreach (JsonElement c in Corpus("sounds.json").GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            BlockNode block = Block([.. c.GetProperty("body").EnumerateArray().Select(l => l.GetString()!)]);
            if (c.TryGetProperty("error", out JsonElement error))
            {
                AmpleException refused = Assert.Throws<AmpleException>(() => SoundOf(block));
                Assert.True(refused.Message.Contains(error.GetString()!, StringComparison.Ordinal), $"{name}: {refused.Message}");
                continue;
            }

            OplSound sound = SoundOf(block);
            bool deep = c.TryGetProperty("deep", out JsonElement both) && both.GetBoolean();
            Assert.Equal((name, c.GetProperty("bytes").GetString()!), (name, sound.Patch.ToHex()));
            Assert.Equal((name, c.GetProperty("voices").GetInt32(), deep, deep), (name, sound.Voices, sound.DeepTremolo, sound.DeepVibrato));
        }
    }

    [Fact]
    [Trait("Tracker", "FN-02")]
    public void Every_option_changes_the_sound()
    {
        // what each option needs next to it to be heard; the tuning has tests of its own (VoiceTuningTests)
        (string Section, string Option, string Value, string Beside)[] all =
        [
            ("op", "ratio", "2", ""), ("op", "level", "20", ""), ("op", "attack", "5", ""), ("op", "decay", "9", ""), ("op", "sustain", "9", "decay 9"), ("op", "release", "12", ""),
            ("op", "wave", "3", ""), ("op", "key-scale-level", "3", ""), ("op", "tremolo", "on", ""), ("op", "vibrato", "on", ""), ("op", "sustained", "on", "decay 12"),
            ("op", "scale-rate", "on", ""), ("voice", "connection", "add", ""), ("voice", "feedback", "5", ""), ("voice", "voices", "1", ""),
            ("voice", "tremolo-depth", "high", "tremolo on"), ("voice", "vibrato-depth", "high", "vibrato on"),
        ];
        IEnumerable<string> inTemplate = EngineRig.Spec.Templates["opl"].Sections.SelectMany(s => s.Options!.Select(o => s.Kind + " " + o.Name));
        Assert.Equal(inTemplate.Except(["voice tuning", "voice tuning-root"]).Order(StringComparer.Ordinal), all.Select(a => a.Section + " " + a.Option).Order(StringComparer.Ordinal));
        OplNote[] notes = [new(0, 12_000, 60, 100), new(4_000, 12_000, 67, 100)];
        foreach ((string section, string option, string value, string beside) in all)
        {
            string op = section == "op" ? $"op 2 {{ {beside}{(beside.Length > 0 ? "  " : "")}{option} {value} }}" : $"op 2 {{ {(beside.Length > 0 ? beside : "ratio 1")} }}";
            string plain = section == "op" ? $"op 2 {{ {(beside.Length > 0 ? beside : "ratio 1")} }}" : op;
            string[] voice = section == "voice" ? [$"voice {{ {option} {value} }}"] : [];
            float[] with = Play(SoundOf(Block([op, .. voice])), 44_100, notes), without = Play(SoundOf(Block(plain)), 44_100, notes);
            Assert.True(TrackerRig.Peak(with) > 0.005, option + " is heard");
            Assert.False(with.AsSpan().SequenceEqual(without), option + " changes nothing");
        }
    }

    // an .sbi file and an .s3i file of a sound, with a name
    private static byte[] Sbi(byte[] patch) => [.. "SBI\x1A"u8, .. Encoding.ASCII.GetBytes("Bell".PadRight(32, '\0')), .. patch, 0, 0, 0, 0];

    private static byte[] S3i(byte[] patch)
    {
        byte[] file = new byte[80];
        file[0] = 2;
        patch.CopyTo(file, 16);
        file[28] = 64;
        "SCRI"u8.CopyTo(file.AsSpan(76));
        return file;
    }

    [Fact]
    [Trait("Tracker", "FN-03")]
    public void An_instrument_file_is_read_and_a_cut_one_is_refused()
    {
        string folder = Directory.CreateTempSubdirectory("ample-opl-").FullName;
        try
        {
            byte[] patch = Convert.FromHexString(Reference.Replace(" ", string.Empty, StringComparison.Ordinal));
            Directory.CreateDirectory(Path.Combine(folder, "fm"));
            (string Name, byte[] Bytes)[] files =
                [("a.sbi", Sbi(patch)), ("b.s3i", S3i(patch)), ("c.sbi", Encoding.ASCII.GetBytes(Reference)), ("cut.sbi", Sbi(patch)[..30]), ("cut.s3i", S3i(patch)[..60])];
            foreach ((string name, byte[] bytes) in files) File.WriteAllBytes(Path.Combine(folder, "fm", name), bytes);
            foreach (string name in new[] { "a.sbi", "b.s3i", "c.sbi" }) Assert.Equal((name, Reference), (name, SoundOf(Block("file fm/" + name), folder).Patch.ToHex()));
            foreach (string name in new[] { "cut.sbi", "cut.s3i" })
            {
                Assert.Contains("is not an FM instrument", Assert.Throws<AmpleException>(() => SoundOf(Block("file fm/" + name), folder)).Message, StringComparison.Ordinal);
            }

            Assert.Throws<AmpleException>(() => SoundOf(Block("file fm/none.sbi"), folder));
            Assert.Throws<AmpleException>(() => SoundOf(Block("file ../a.sbi"), folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [Trait("Tracker", "FN-03")]
    [InlineData("file \"" + Reference + "\"", "op 1 { ratio 2 }", true)]
    [InlineData("file \"" + Reference + "\"", "voice { feedback 2 }", false)]
    [InlineData("preset reed", "op 1 { ratio 2 }", false)]
    [InlineData("preset reed", "op 3 { ratio 2 }", true)]
    public void The_check_says_what_the_build_refuses(string source, string section, bool refused)
    {
        AmpleDocument song = EngineRig.Parse(Song([source, section]));
        Assert.Equal(refused, song.Diagnostics.Any(d => d.Code == "AMP7134"));
        if (refused) Assert.Throws<AmpleException>(() => SoundOf(song.Blocks.Single(b => b.Name == "b")));
        else Assert.Equal(12, SoundOf(song.Blocks.Single(b => b.Name == "b")).Patch.Bytes.Length);
    }

    [Theory]
    [Trait("Tracker", "FN-04")]
    [InlineData("fm", 18)]
    [InlineData("4op-fm-fm", 9)]
    public void One_note_too_many_takes_the_place_of_the_oldest_without_a_click(string connection, int most)
    {
        const int Apart = 1_000;
        // quiet notes, so the chip is far from its limit with all of them at once
        OplSound sound = SoundOf(Block($"voice {{ connection {connection} }}", "op 2 { level 24  sustained on }", "op 1 { sustained on }"));
        Assert.Equal(most, sound.Voices);
        int last = most * Apart, frames = last + 8_000;
        OplNote[] notes = [.. Enumerable.Range(0, most + 1).Select(i => new OplNote(i * Apart, 2L * frames, 48 + (2 * i), 40))];
        OplEngine engine = new(sound, null, notes, Rate, 125, frames);
        float[] left = new float[frames], right = new float[frames];
        engine.Render(left.AsSpan(0, last), right.AsSpan(0, last));
        Assert.Equal(most, engine.Sounding);
        engine.Render(left.AsSpan(last), right.AsSpan(last));
        Assert.Equal(most, engine.Sounding);

        // after the change it is the sound of the notes without the oldest; before it that note was there
        float[] rest = Play(sound, frames, notes[1..]);
        Assert.True(Gap(left, rest, last - 2_000, last) > 0.0003, "the oldest note was heard");   // quiet notes: all of them together have a peak of 0.01
        Assert.True(Gap(left, rest, last + 200, frames) < 0.00001, $"what is left: {Gap(left, rest, last + 200, frames)}");
        Assert.True(Jump(left, last - 1, last + 200) < 2 * Jump(left, last - 4_000, last - 1), "no click");
    }

    private static float Gap(float[] left, float[] both, int from, int to)
    {
        float gap = 0;
        for (int i = from; i < to; i++) gap = Math.Max(gap, Math.Abs(left[i] - both[2 * i]));
        return gap;
    }

    private static float Jump(float[] sound, int from, int to)
    {
        float jump = 0;
        for (int i = from + 1; i <= to; i++) jump = Math.Max(jump, Math.Abs(sound[i] - sound[i - 1]));
        return jump;
    }
}
