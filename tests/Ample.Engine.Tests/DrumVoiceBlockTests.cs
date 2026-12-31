using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The drum-voice block (NT9): its voices come from presets and options, its pattern plays them as drums plays a kit, and the checker knows its rules.</summary>
public sealed class DrumVoiceBlockTests
{
    private const int Rate = 16000;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n" + body + "}\n\nmaster out {\n  from kit.audio -> audio\n}\n";

    private const string Kit = "  voice kick  { preset 808-kick  pitch 110Hz..45Hz  decay 700ms }\n  voice snare { preset 909-snare  noise-decay 160ms }\n"
        + "  voice hat   { preset 808-hat }\n  pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\n";

    private static AmpleDocument Parse(string text, SyntaxFeatures features)
    {
        using IDisposable gate = SyntaxGate.Use(features);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static string[] Errors(string body, SyntaxFeatures features = SyntaxGate.Implemented) =>
        [.. Parse(Song(body), features).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];

    [Fact]
    public void A_kit_has_no_error_and_its_mistakes_are_named()
    {
        Assert.Empty(Errors(Kit));
        Assert.Equal(["AMP2109"], Errors(Kit.Replace("hat:x.x.", "tom:x.x.", StringComparison.Ordinal)));
        Assert.Equal(["AMP1125"], Errors(Kit.Replace("preset 808-hat", "preset 808-hatt", StringComparison.Ordinal)));
        Assert.Equal(["AMP1125"], Errors(Kit.Replace("decay 700ms", "decai 700ms", StringComparison.Ordinal)));
        Assert.Contains("AMP6020", Errors(Kit, SyntaxGate.Shipped & ~SyntaxFeatures.Sections));   // a gate without sections
    }

    [Theory]
    [InlineData("  kit 909\n  pattern kick:x... snare:..x.\n", "")]
    [InlineData("  kit \"909 classic\"\n  pattern kick:x... crash:..x.\n", "")]
    [InlineData("  kit 808\n  voice bell { preset 808-cowbell }\n  pattern kick:x... bell:..x.\n", "")]
    [InlineData("  kit synth:base\n  pattern kick:x... ping:..x.\n", "")]
    [InlineData("  kit synth:above\n  pattern snare:x... ping:..x.\n", "")]   // through another block, which adds to an 808
    [InlineData("  kit drums/mine.ampledrum\n  pattern zap:x...\n", "")]   // a file: only the build reads it, as with file
    [InlineData("  kit synth:drums/mine.ampledrum\n  pattern zap:x...\n", "")]
    [InlineData("  kit synth:filed\n  pattern zap:x...\n", "")]
    [InlineData("  kit 909\n  pattern kick:x... bell:..x.\n", "bell")]
    [InlineData("  kit 909\n  pattern kick:x... oh:..x.\n", "oh")]   // a drum-voice block has no other names for its voices
    [InlineData("  kit synth:base\n  pattern kick:x... snare:..x.\n", "snare")]
    [InlineData("  kit synth:nobody\n  pattern kick:x...\n", "kick")]
    [InlineData("  kit synth:kit\n  voice kick { preset 808-kick }\n  pattern kick:x... snare:..x.\n", "snare")]   // a loop ends
    [InlineData("  kit samples/mine\n  pattern kick:x...\n", "kick")]
    public async Task A_lane_may_play_a_voice_of_the_kit_the_block_starts_from(string body, string missing)
    {
        const string Others = "\ndrum-voice base {\n  voice kick { preset 808-kick }\n  voice ping { preset 808-cowbell }\n}\n"
            + "\ndrum-voice above {\n  kit 808\n  voice ping { preset 808-cowbell }\n}\n\ndrum-voice filed {\n  file drums/mine.ampledrum\n}\n";
        AmpleDocument doc = Parse(Song(body) + Others, SyntaxGate.Implemented);
        string[] refused = [.. doc.Diagnostics.Where(d => d.Code == "AMP2109").Select(d => d.Message)];
        string[] expected = missing.Length == 0 ? [] : [$"The pattern plays {missing}, and this drum-voice has no voice {missing}."];
        Assert.Equal(expected, refused);

        // and what passes is heard: every lane of the pattern has a sound (a file is not there in this test, its voices are the build's)
        bool ofFile = body.Contains(".ampledrum", StringComparison.Ordinal) || body.Contains("synth:filed", StringComparison.Ordinal);
        if (missing.Length == 0 && !ofFile) await EveryLaneSoundsAsync(Song(body) + Others, doc);
    }

    private static async Task EveryLaneSoundsAsync(string song, AmpleDocument doc)
    {
        BlockNode block = doc.Blocks.Single(b => b.Name == "kit");
        IReadOnlyDictionary<string, DrumVoiceSpec> voices = DrumKitSources.VoicesOfBlock(block, null, DrumKitSources.VoiceBlocks(doc.Blocks)).Voices;
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport built = await rig.Engine.BuildAsync(Parser.Parse(song, EngineRig.Spec));
        Assert.True(built.Blocks.Single(b => b.Block == "kit").TakeId is not null);
        string pattern = block.Parameters.Single(p => p.Name == "pattern").Value;
        Assert.All(pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries), lane => Assert.Contains(lane[..lane.IndexOf(':', StringComparison.Ordinal)], voices.Keys));
    }

    [Fact]
    public void A_voice_is_its_preset_changed_by_its_options()
    {
        BlockNode block = Parse(Song(Kit), SyntaxGate.Implemented).Blocks.Single(b => b.Name == "kit");
        IReadOnlyDictionary<string, DrumVoiceSpec> voices = DrumVoiceRenderer.Voices(block);
        Assert.Equal(["hat", "kick", "snare"], voices.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(DrumVoice.Presets["808-kick"] with { PitchStart = 110, PitchEnd = 45, DecayMs = 700 }, voices["kick"]);
        Assert.Equal(DrumVoice.Presets["909-snare"] with { NoiseDecayMs = 160 }, voices["snare"]);
        Assert.Equal(DrumVoice.Presets["808-hat"], voices["hat"]);
        AmpleDocument oddSong = Parse(Song("  voice x { tone 50 %  cutoff 2.5 kHz  pitch 560Hz  bursts 3 }\n  pattern x:x...\n"), SyntaxGate.Implemented);
        DrumVoiceSpec odd = DrumVoiceRenderer.Voices(oddSong.Blocks.Single(b => b.Name == "kit"))["x"];
        Assert.Equal((0.5, 2500.0, 560.0, 560.0, 3), (odd.ToneLevel, odd.NoiseCutoff, odd.PitchStart, odd.PitchEnd, odd.Bursts));
    }

    private static async Task<short[]> Render(string body)
    {
        BlockNode block = AmpleVersions.ForBuild(Parse(Song(body), SyntaxGate.Implemented)).Blocks.Single(b => b.Name == "kit");
        RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new DrumVoiceRenderer().RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples;
    }

    [Fact]
    public async Task The_pattern_plays_the_voices_on_its_steps_and_the_same_text_gives_the_same_bytes()
    {
        short[] kick = await Render("  voice kick { preset 808-kick  decay 100ms }\n  pattern kick:x.......x.......\n");
        int step = 2 * Rate / 16;
        Assert.True(kick[..(step / 2)].Max(s => Math.Abs((int)s)) > 1000, "the kick sounds on step 1");
        Assert.True(kick[(4 * step)..(8 * step)].All(s => Math.Abs((int)s) < 50), "nothing between the kick and its next hit");
        Assert.True(kick[(8 * step)..(9 * step)].Max(s => Math.Abs((int)s)) > 1000, "the kick sounds on step 9");
        Assert.Equal(kick, await Render("  voice kick { preset 808-kick  decay 100ms }\n  pattern kick:x.......x.......\n"));
        Assert.NotEqual(kick, await Render("  voice kick { preset 808-kick  decay 100ms  pitch 200Hz..60Hz }\n  pattern kick:x.......x.......\n"));
    }

    [Fact]
    public async Task A_kit_without_the_newer_layers_renders_byte_for_byte_as_before()
    {
        short[] audio = await Render(Kit);
        byte[] bytes = new byte[audio.Length * 2];
        Buffer.BlockCopy(audio, 0, bytes, 0, bytes.Length);
        Assert.Equal("F15F6CBE4E02CB413084069D6F078A25E6730C2D68BC03C7CFB3F74ABF940DEE", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
    }

    [Fact]
    public void The_options_corpus_gives_the_voices_of_the_twin()
    {
        string file = Path.Combine(EngineRigRoot(), "spec-tests", "drum-voice", "options.json");
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        System.Text.Json.JsonSerializerOptions names = new() { PropertyNameCaseInsensitive = true };
        foreach (System.Text.Json.JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string options = c.GetProperty("options").GetString()!;
            List<SectionProblem> problems = [];
            (SectionNode section, _) = Sections.Read(["voice x { " + options + " }"], 0, 0, problems);
            Assert.Empty(problems);
            if (c.TryGetProperty("error", out _))
            {
                Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => DrumVoiceRenderer.Of(section));
                continue;
            }

            DrumVoiceSpec expected = System.Text.Json.JsonSerializer.Deserialize<DrumVoiceSpec>(c.GetProperty("voice").GetRawText(), names)!;
            // the lists of modes and ratios are compared as written out (a record compares lists by reference)
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(expected), System.Text.Json.JsonSerializer.Serialize(DrumVoiceRenderer.Of(section)));
        }
    }

    private static string EngineRigRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Fact]
    public async Task A_change_inside_a_voice_section_makes_a_new_take_and_a_unit_spelling_does_not()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string> Take(string voice)
        {
            string song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\ndrum-voice kit at 1 for 1 {\n  voice kick { " + voice + " }\n  pattern kick:x...x...\n}\n";
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(song);
            return (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "kit").TakeId!;
        }

        string first = await Take("preset 808-kick  decay 300ms  cutoff 2500 Hz");
        Assert.NotEqual(first, await Take("preset 808-kick  decay 400ms  cutoff 2500 Hz"));   // the sections are part of the take
        Assert.Equal(first, await Take("preset 808-kick  decay 300  cutoff 2.5 kHz"));        // the unit rule of flat parameters: the same values
    }

    private const string NL = "\n", Q = "\"";

    [Fact]
    public async Task The_newer_layers_are_written_as_sections_and_checked()
    {
        string layers = "  voice tom { tone 100 %  pitch 120Hz..100Hz  cutoff 2200Hz..190Hz  cutoff-decay 80 ms  noise 30 %" + NL
            + "    mode 2 { ratio 1.59  level 60 %  decay 160 ms }" + NL
            + "    metal { base 349Hz  ratios " + Q + "1 1.5" + Q + "  highpass 7 kHz }" + NL + "  }" + NL + "  pattern tom:x..." + NL;
        Assert.Empty(Errors(layers));
        Assert.Equal(["AMP1125"], Errors(layers.Replace("ratio 1.59", "ration 1.59", StringComparison.Ordinal)));
        Assert.Equal(["AMP1125"], Errors(layers.Replace("metal {", "shiny {", StringComparison.Ordinal)));
        DrumVoiceSpec v = DrumVoiceRenderer.Voices(Parse(Song(layers), SyntaxGate.Implemented).Blocks.Single(b => b.Name == "kit"))["tom"];
        Assert.Equal((2200.0, 190.0, 80.0), (v.NoiseCutoff, v.NoiseCutoffEnd, v.NoiseCutoffDecayMs));
        Assert.Equal(new DrumMode(1.59, 0.6, 160), Assert.Single(v.Modes!));
        Assert.Equal((349.0, 7000.0), (v.Metal!.BaseHz, v.Metal.HighpassHz));
        Assert.Equal([1.0, 1.5], v.Metal.Ratios);
        short[] audio = await Render(layers);
        Assert.Equal(audio, await Render(layers));
        Assert.True(audio.Max(s => Math.Abs((int)s)) > 500);
        Assert.NotEqual(audio, await Render(layers.Replace("level 60 %", "level 20 %", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_counts_of_the_newer_layers_are_capped_before_any_work()
    {
        static DrumVoiceSpec Voice(string text)
        {
            List<SectionProblem> problems = [];
            (SectionNode s, _) = Sections.Read(["voice x { " + text + " }"], 0, 0, problems);
            return DrumVoiceRenderer.Of(s);
        }

        Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Voice("mode 7 { ratio 2 }"));
        Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Voice("metal { ratios \"1 2 3 4 5 6 7 8 9\" }"));
        Assert.Equal(6, Voice("mode 1 { }  mode 2 { }  mode 3 { }  mode 4 { }  mode 5 { }  mode 6 { }").Modes!.Count);
        DrumMode[] seven = [.. Enumerable.Repeat(new DrumMode(), 7)];
        Assert.Throws<ArgumentException>(() => DrumVoice.Render(new DrumVoiceSpec(Modes: seven), 100, 8000, 1));
        Assert.Throws<ArgumentException>(() => DrumVoice.Render(new DrumVoiceSpec(Metal: new DrumMetal(Ratios: [.. Enumerable.Repeat(1.0, 9)])), 100, 8000, 1));
    }

    [Fact]
    public void The_units_of_a_voice_are_the_units_of_the_template_and_a_wrong_unit_is_refused()
    {
        Dictionary<string, string> template = EngineRig.Spec.Templates["drum-voice"].Sections.Single(s => s.Kind == "voice").Options!
            .Where(o => o.Unit is not null).ToDictionary(o => o.Name, o => o.Unit!);
        Assert.Equal(template.OrderBy(x => x.Key), DrumVoiceRenderer.Units.OrderBy(x => x.Key));
        IReadOnlyList<SectionSpec> inner = EngineRig.Spec.Templates["drum-voice"].Sections.Single(s => s.Kind == "voice").Sections;
        Dictionary<string, string> Units(string kind) => inner.Single(s => s.Kind == kind).Options!.Where(o => o.Unit is not null).ToDictionary(o => o.Name, o => o.Unit!);
        Assert.Equal(Units("mode").OrderBy(x => x.Key), DrumVoiceRenderer.ModeUnits.OrderBy(x => x.Key));
        Assert.Equal(Units("metal").OrderBy(x => x.Key), DrumVoiceRenderer.MetalUnits.OrderBy(x => x.Key));
        List<SectionProblem> problems = [];
        (SectionNode wrong, _) = Sections.Read(["voice x { decay 700 Hz }"], 0, 0, problems);
        Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => DrumVoiceRenderer.Of(wrong));   // it was read as 700 ms without a word
        (SectionNode seconds, _) = Sections.Read(["voice x { decay 0.7 s }"], 0, 0, problems);
        Assert.Equal(700, DrumVoiceRenderer.Of(seconds).DecayMs);
    }

    [Fact]
    public async Task A_change_of_the_file_makes_a_new_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string file = Path.Combine(rig.ProjectRoot, "drums", "kit.ampledrum");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "voice kick { preset 808-kick  decay 300ms }\n");
        string song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\ndrum-voice kit at 1 for 1 {\n  file drums/kit.ampledrum\n  pattern kick:x...x...\n}\n";
        async Task<string> Take()
        {
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(song);
            BuildReport report = await rig.Engine.BuildAsync(doc);
            return report.Blocks.Single(b => b.Block == "kit").TakeId!;
        }

        string first = await Take();
        Assert.Equal(first, await Take());
        File.WriteAllText(file, "voice kick { preset 808-kick  decay 400ms }\n");
        Assert.NotEqual(first, await Take());
    }

    [Fact]
    public void A_file_gives_voices_a_song_voice_wins_and_a_path_out_of_the_project_is_refused()
    {
        string root = Directory.CreateTempSubdirectory("ample-drumvoice-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "drums"));
            File.WriteAllText(Path.Combine(root, "drums", "kit.ampledrum"), "# two voices\nvoice kick { preset 808-kick }\nvoice hat { preset 808-hat  level -3 dB }\n");
            BlockNode Block(string file) =>
                Parse(Song("  file " + file + "\n  voice kick { preset 909-kick }\n  pattern kick:x... hat:x.x.\n"), SyntaxGate.Implemented).Blocks.Single(b => b.Name == "kit");
            IReadOnlyDictionary<string, DrumVoiceSpec> voices = DrumVoiceRenderer.Voices(Block("drums/kit.ampledrum"), root);
            Assert.Equal(DrumVoice.Presets["909-kick"], voices["kick"]);
            AmpleDocument song = Parse(Song("  file drums/kit.ampledrum\n  pattern kick:x...\n"), SyntaxGate.Implemented);
            string listed = Assert.Single(BlockFiles.Of(root, null, song, song.Blocks.Single(b => b.Name == "kit")));   // a change of the file is a new take
            Assert.Equal(Path.GetFullPath(Path.Combine(root, "drums", "kit.ampledrum")), Path.GetFullPath(listed));
            Assert.Equal(DrumVoice.Presets["808-hat"] with { LevelDb = -3 }, voices["hat"]);
            Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => DrumVoiceRenderer.Voices(Block("../kit.ampledrum"), root));
            Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => DrumVoiceRenderer.Voices(Block("drums/none.ampledrum"), root));
            Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => DrumVoiceRenderer.Voices(Block("drums/kit.wav"), root));
            Assert.DoesNotContain(Parse(Song("  file drums/kit.ampledrum\n  pattern kick:x... hat:x.x.\n"), SyntaxGate.Implemented).Diagnostics, d => d.Severity == Severity.Error);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
