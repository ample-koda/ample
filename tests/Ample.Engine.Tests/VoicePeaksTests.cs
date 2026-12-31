using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A drum voice louder than full scale keeps its peaks up to the output of its block from ample 4 (<see cref="VoicePeaks"/>), and <c>gain</c> of a voice adds to the level it has. The
/// songs of ample 1 to 3 keep the bytes they had: the hashes below are of the code before the change (main at 9e58b961f), as written and migrated to ample 4.
/// </summary>
public sealed class VoicePeaksTests
{
    private const string Old = VoicePeaks.Parameter + " " + VoicePeaks.Legacy;

    private static readonly Dictionary<string, string> Songs = new(StringComparer.Ordinal)
    {
        ["voices"] = "drum-voice d at 1 for 2 {\n  voice kick { preset 909-kick }\n  voice clap { preset 909-clap }\n  voice snare { preset 909-snare  level 4 dB }\n"
            + "  pattern \"kick:x...x...x...x... clap:....x.......x... snare:..x...x...x...x.\"\n}\n",
        ["kit909"] = "drums d at 1 for 2 {\n  kit 909\n"
            + "  pattern \"kick:x...x...x...x... clap:....x.......x...@p-10 snare:..x...x...x...x.@t2 crash:x...............\"\n}\n",
        ["circuit"] = "drums d at 1 for 2 {\n  pattern \"kick:x...x...x...x... clap:....x.......x... hat:..x...x...x...x.\"\n}\n",
        ["synthkit"] = "drum-voice pad at 1 for 2 {\n  kit 909\n  voice kick { preset 909-kick  level 6 dB }\n  pattern \"kick:x...............\"\n}\n"
            + "drums d at 1 for 2 {\n  kit synth:pad\n  pattern \"kick:x...x...x...x... snare:....x.......x...\"\n}\n",
        ["fallback"] = "drums d at 1 for 2 {\n  kit builtin\n  pattern \"kick:x...x...x...x... snare:....x.......x...\"\n}\n",
        ["notes"] = "midi-clip n at 1 for 2 {\n  notes 1:0:1:36:127 1:1:1:39:110 1:2:1:38:127 2:0:1:36:90\n}\n"
            + "drum-voice d at 1 for 2 {\n  kit 909\n  voice kick { preset 909-kick  level 3 dB }\n  from n.notes -> notes\n}\n",
        ["both"] = "midi-clip n at 1 for 2 {\n  notes 1:0:1:36:127 1:1:1:39:110 1:2:1:38:127 2:0:1:36:90\n}\n"
            + "drum-voice d at 1 for 2 {\n  kit 909\n  pattern \"kick:x...x...x...x... snare:....x.......x...@p10\"\n  from n.notes -> notes\n}\n",
        ["soft"] = "drum-voice d at 1 for 2 {\n  voice kick { preset 909-kick  level -6 dB }\n  voice clap { preset 909-clap  level 0 dB }\n"
            + "  pattern \"kick:x...x...x...x... clap:....x.......x...\"\n}\n",
    };

    /// <summary>A song and its hashes: ample 1, 2, 3 and 4 with 16-bit takes, then ample 3 and 4 with float takes.</summary>
    public static TheoryData<string, string> Before() => new()
    {
        { "voices", "0F4DA86782625EEE 0F4DA86782625EEE 0F4DA86782625EEE 0F4DA86782625EEE 4D01B9AA8375EEB4 4D01B9AA8375EEB4" },
        { "kit909", "DC74B51A5117326F 27E00E7C18625F5A 27E00E7C18625F5A 27E00E7C18625F5A 2982E02359670651 2982E02359670651" },
        { "circuit", "6EECF108D96DCC0C A788B9D90843ED79 A788B9D90843ED79 A788B9D90843ED79 3DF4CA56AAA7B1D3 3DF4CA56AAA7B1D3" },
        { "synthkit", "6ABF626D8BA7526D 6ABF626D8BA7526D 6ABF626D8BA7526D 6ABF626D8BA7526D C646143FDC9EB5C6 C646143FDC9EB5C6" },
        { "fallback", "AA61630881310857 AA61630881310857 AA61630881310857 AA61630881310857 4F84D58756EAB110 4F84D58756EAB110" },
        { "notes", "7785FE75A922855D 7785FE75A922855D 7785FE75A922855D 7785FE75A922855D 33C97AA4B7AD02E2 33C97AA4B7AD02E2" },
        { "both", "FBB85E6839771FF6 FBB85E6839771FF6 FBB85E6839771FF6 FBB85E6839771FF6 D264098A2F80022B D264098A2F80022B" },
        { "soft", "81321B8356F342D0 81321B8356F342D0 81321B8356F342D0 81321B8356F342D0 1FD147BC6EEC3667 1FD147BC6EEC3667" },
    };

    [Theory]
    [MemberData(nameof(Before))]
    public async Task A_song_of_ample_1_to_3_keeps_its_bytes_also_migrated_and_the_word_gives_them_in_ample_4(string name, string hashes)
    {
        string[] was = hashes.Split(' ');
        for (int i = 0; i < was.Length; i++)
        {
            int ample = i > 3 ? i - 1 : i + 1;
            string song = Song(ample, Songs[name], i > 3);
            if (ample == 4)
            {
                song = song.Replace("kit 909\n", "kit 909 modern\n", StringComparison.Ordinal);   // ample 4 has another 909 without a name (KitDefaultTests)
                if (name is "fallback" or "circuit" or "soft") Assert.Equal((i, was[i]), (i, await HashOf(song)));   // no voice of it is over full scale
                else Assert.NotEqual(was[i], await HashOf(song));
                song = song.Replace("d at 1 for 2 {\n", "d at 1 for 2 {\n  " + Old + "\n", StringComparison.Ordinal);
                Assert.Equal((i, was[i]), (i, await HashOf(song)));
                continue;
            }

            Assert.Equal((i, was[i]), (i, await HashOf(song)));
            string migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
            Assert.Contains("ample 4", migrated, StringComparison.Ordinal);
            Assert.Equal((i, was[i]), (i, await HashOf(migrated)));
        }
    }

    [Theory]
    [InlineData("voices")]
    [InlineData("kit909")]
    [InlineData("synthkit")]
    [Trait("Speed", "Slow")]
    public async Task Pulse_plays_the_take_of_a_song_without_the_word_in_every_ample(string name)
    {
        for (int ample = 1; ample <= 4; ample++)
        {
            string song = Song(ample, Songs[name], false);
            Assert.DoesNotContain(VoicePeaks.Parameter, song, StringComparison.Ordinal);
            using EngineRig rig = await EngineRig.CreateAsync();
            BuildReport built = await BuildAsync(rig, song);
            short[][] take = PulseSegmentPlannerTests.Take(rig, built, "d");
            const long Length = 2L * PulseSegmentPlannerTests.Bar;
            Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
            // the song as it is read: the planner itself carries it to the current version
            SegmentPlanner planner = new(EngineRig.Spec, EngineRig.Parse(song), none, 2, PulseSegmentPlannerTests.FromStart) { ProjectRoot = rig.ProjectRoot };
            Assert.Equal((ample, 0), (ample, PulseSegmentPlannerTests.Differ(planner.Range("d", 0, Length), take, 0, Length)));
        }
    }

    [Theory]
    [InlineData("909-kick", "level 6 dB")]
    [InlineData("909-kick", "gain 6 dB")]
    [InlineData("909-clap", "gain 6 dB")]
    [InlineData("909-snare", "gain 6 dB")]
    public async Task Six_dB_more_is_six_dB_more_in_ample_4_and_less_than_that_before_it(string preset, string more)
    {
        double[] rise = new double[2];
        foreach (int ample in new[] { 3, 4 })
        {
            float[] plain = await FloatsOf(One(ample, "preset " + preset)), loud = await FloatsOf(One(ample, "preset " + preset + "  " + more));
            Assert.Equal(plain.Length, loud.Length);
            rise[ample - 3] = 20 * Math.Log10(Rms(loud) / Rms(plain));
        }

        Assert.InRange(rise[1], 5.99, 6.01);
        Assert.True(rise[0] < 5.9, $"ample 3 cuts the voice: {rise[0]:0.00} dB");
    }

    [Theory]
    [InlineData("909-clap", 9)]
    [InlineData("909-kick", 0)]
    [InlineData("ride-bow", 3)]
    public async Task Gain_adds_to_the_level_of_the_preset_and_level_replaces_it(string preset, int own)
    {
        float[] plain = await FloatsOf(One(4, "preset " + preset)), gain = await FloatsOf(One(4, "preset " + preset + "  gain -4 dB"));
        Assert.Equal(gain, await FloatsOf(One(4, $"preset {preset}  level {own - 4} dB")));
        Assert.Equal(plain, await FloatsOf(One(4, $"preset {preset}  gain 0 dB")));
        Assert.InRange(20 * Math.Log10(Rms(gain) / Rms(plain)), -4.01, -3.99);
        Assert.Equal(await FloatsOf(One(4, $"preset {preset}  level -8 dB  gain 3 dB")), await FloatsOf(One(4, $"preset {preset}  level -5 dB")));
    }

    [Fact]
    public void The_shared_corpus_of_loud_voices_and_blocks()
    {
        // web/lib/test/voice-peaks.test.mjs reads the same file; AMPLE_UPDATE_VOICE_PEAKS=1 writes the results again
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "drum-voice", "peaks.json");
        Corpus corpus = JsonSerializer.Deserialize<Corpus>(File.ReadAllText(file), Json)!;
        List<Row> made = [];
        foreach (Row row in corpus.Cases)
        {
            List<SectionProblem> problems = [];
            (SectionNode section, _) = Sections.Read(["voice x { " + row.Options + " }"], 0, 0, problems);
            Assert.Empty(problems);
            VoiceSound sound = VoiceSound.Of(DrumVoice.Render(DrumVoiceRenderer.Of(section), 127, corpus.Rate, corpus.Seed), row.Keep);
            made.Add(row with { Headroom = sound.Headroom, Sha256 = Sha(MemoryMarshal.AsBytes(sound.Samples.AsSpan())) });
        }

        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_VOICE_PEAKS") == "1") File.WriteAllText(file, JsonSerializer.Serialize(corpus with { Cases = made }, Json) + "\n");
        else Assert.Equal(corpus.Cases, made);
        Assert.Contains(made, r => r.Headroom > 1);
    }

    [Fact]
    public async Task The_shared_blocks_of_loud_voices_are_those_of_the_browser()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "drum-voice", "peaks-blocks.json");
        List<BlockRow> rows = JsonSerializer.Deserialize<List<BlockRow>>(File.ReadAllText(file), Json)!, made = [];
        // math exact: the older maths of ample 1 and 2 are those of the machine, which no browser has to the bit
        foreach (BlockRow row in rows)
        {
            string song = Song(row.Ample, $"drums d at 1 for 1 {{\n  kit {row.Kit}\n  humanize 0\n  math exact\n  pattern \"{row.Pattern}\"\n}}\n", true);
            AmpleDocument doc = EngineRig.Parse(song);
            ulong seed = BuildEngine.SongSeed(doc, doc.Blocks.Single(b => b.Name == "d"));
            made.Add(row with { Seed = seed.ToString(System.Globalization.CultureInfo.InvariantCulture), Sha256 = await LeftHashOf(song) });
        }

        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_VOICE_PEAKS") == "1") File.WriteAllText(file, JsonSerializer.Serialize(made, Json) + "\n");
        else Assert.Equal(rows, made);
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Corpus(int Rate, ulong Seed, List<Row> Cases);

    private sealed record Row(string Options, bool Keep, int Headroom, string Sha256);

    private sealed record BlockRow(string Kit, int Ample, string Pattern, string Seed, string Sha256);

    private static string Song(int ample, string blocks, bool floating) =>
        $"composition \"x\" {{ ample {ample}{(floating ? string.Empty : "  takes 16")}  tempo 120  master-seed 7 }}\n{blocks}";

    private static string One(int ample, string voice) => Song(ample, "drum-voice d at 1 for 1 {\n  voice kick { " + voice + " }\n  pattern \"kick:X...............\"\n}\n", true);

    private static async Task<string> HashOf(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport built = await BuildAsync(rig, song);
        return Sha([.. PulseSegmentPlannerTests.Take(rig, built, "d").SelectMany(c => MemoryMarshal.AsBytes(c.AsSpan()).ToArray())])[..16];
    }

    // the samples of the left side: 16-bit in ample 1 and 2, float from ample 3 on
    internal static async Task<string> LeftHashOf(string song)
    {
        if (!song.Contains("ample 1", StringComparison.Ordinal) && !song.Contains("ample 2", StringComparison.Ordinal)) return Sha(MemoryMarshal.AsBytes((await FloatsOf(song)).AsSpan()));
        using EngineRig rig = await EngineRig.CreateAsync();
        return Sha(MemoryMarshal.AsBytes(PulseSegmentPlannerTests.Take(rig, await BuildAsync(rig, song), "d")[0].AsSpan()));
    }

    private static async Task<float[]> FloatsOf(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport built = await BuildAsync(rig, song);
        using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(built.Blocks.Single(b => b.Block == "d").TakeId!).Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream bytes = new();
        data.CopyTo(bytes);
        return FloatTake.Decode(bytes.ToArray()).Left;
    }

    private static async Task<BuildReport> BuildAsync(EngineRig rig, string song)
    {
        BuildReport built = await rig.Engine.BuildAsync(Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true }));
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}\n{song}");
        return built;
    }

    private static double Rms(float[] x) => Math.Sqrt(x.Sum(v => (double)v * v) / x.Length);

    private static string Sha(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
