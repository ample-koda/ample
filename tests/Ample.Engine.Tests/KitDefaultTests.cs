using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// From ample 4 <c>kit 909</c> without a name plays <c>balanced</c>. A song of ample 1 to 3 keeps the kit it played, wherever it names one: the same samples and the same identity of
/// its takes, so nothing renders again. The hashes below are of the code before the change (a529b1a2e).
/// </summary>
public sealed class KitDefaultTests
{
    private const string Beat = "  pattern \"kick:x...x...x...x... snare:....x.......x... clap:....x...x....... hat:x.x.x.x.x.x.x.x. crash:x...............\"\n}\n";

    private static readonly Dictionary<string, string> Songs = new(StringComparer.Ordinal)
    {
        ["kit"] = "drums d at 1 for 1 {\n  kit 909\n" + Beat,
        ["comment"] = "drums d at 1 for 1 {\n  kit 909  # the machine\n" + Beat,
        ["quotes"] = "drums d at 1 for 1 {\n  kit \"909\"\n" + Beat,
        ["unknown"] = "drums d at 1 for 1 {\n  kit 909 vintage\n" + Beat,
        ["voices"] = "drums d at 1 for 1 {\n  kit 909 { crash classic }\n" + Beat,
        ["fallback"] = "drum-voice pad {\n  voice kick { preset 808-kick }\n}\ndrums d at 1 for 1 {\n  kit synth:pad\n  fallback 909\n" + Beat,
        ["map"] = "drums d at 1 for 1 {\n  kit 808\n  map kick:909/kick;snare:909/snare\n" + Beat,
        ["source"] = "drums d at 1 for 1 {\n  kit 808\n  voice snare { source 909 }\n  voice clap { source 909.clap  gain -2 dB }\n" + Beat,
        ["synth"] = "drum-voice pad {\n  kit 909\n  voice hat { preset 808-hat }\n}\ndrums d at 1 for 1 {\n  kit synth:pad\n" + Beat,
        ["plainsynth"] = "drum-voice pad {\n  kit 909\n}\ndrums d at 1 for 1 {\n  kit 808\n  voice snare { source synth:pad.snare }\n" + Beat,
        ["voice"] = "drum-voice d at 1 for 1 {\n  kit 909\n" + Beat,
    };

    /// <summary>A song, and per ample 1, 2 and 3 the hash of its samples and of the identity of its take.</summary>
    public static TheoryData<string, string> Before() => new()
    {
        { "kit", "E3FF6D9CA63E E86373E36862 0CC726F9096C 16289FBC12DC E8CCAF7FE4AB 6A042B5B2047" },
        { "comment", "E3FF6D9CA63E E86373E36862 0CC726F9096C 16289FBC12DC E8CCAF7FE4AB 6A042B5B2047" },
        { "quotes", "E3FF6D9CA63E 1A76DCB93448 0CC726F9096C 16289FBC12DC E8CCAF7FE4AB 6A042B5B2047" },
        { "unknown", "0CC726F9096C 5ACED0D9132F 0CC726F9096C 9AC63456C294 E8CCAF7FE4AB CBBC226BF7FA" },
        { "voices", "E3FF6D9CA63E CCEA6BF3C279 E3FF6D9CA63E 907078B14AEE 6C3F958E6EFB BF0B8EC185EC" },
        { "fallback", "39A43314A572 70B561540ABF 9A99F682F879 3A2B170187B3 D3A36E981101 33CEA79869AA" },
        { "map", "A9989D5BEA3B 38C41018B8E9 CCCC07B148D2 A10EAE65B50E 308BF3D0B9E6 3E0B354346DC" },
        { "source", "B8EBF93BF3EC 43A5A0E6C7C5 B8EBF93BF3EC 87A02F4B3AD5 693BE0AA2A6F EC60D2821AAF" },
        { "synth", "8583BB26F1AF 5C0CF8F90D1D 8583BB26F1AF 1FA0613B56E5 7C0924BF51B4 273A8DADC10F" },
        { "plainsynth", "52AEFCA7ACD7 56A08D7FFFCE 52AEFCA7ACD7 2657ADCC4213 D8DEE15D505F B09CFDB107F4" },
        { "voice", "E3FF6D9CA63E 341A81B06A93 0CC726F9096C 12E390423FD5 E8CCAF7FE4AB 953A18A3D7A8" },
    };

    [Theory]
    [MemberData(nameof(Before))]
    public async Task A_song_of_ample_1_to_3_keeps_its_samples_and_the_identity_of_its_take(string name, string was)
    {
        List<string> now = [];
        for (int ample = 1; ample <= 3; ample++)
        {
            (string sound, string identity) = await TakeOf(Song(ample, Songs[name]));
            now.Add(sound + " " + identity);
        }

        Assert.Equal(was, string.Join(" ", now));
    }

    [Theory]
    [InlineData("kit", "kit 909 modern\n")]
    [InlineData("comment", "kit 909 modern  # the machine\n")]
    [InlineData("quotes", "kit \"909 modern\"\n")]
    [InlineData("unknown", "kit 909 modern\n")]
    [InlineData("voices", "kit 909 modern { crash classic }\n")]
    [InlineData("fallback", "fallback 909 modern\n")]
    [InlineData("map", "map kick:909 modern/kick;snare:909 modern/snare\n")]
    [InlineData("source", "{ source 909 modern }\n  voice clap { source 909 modern.clap  gain -2 dB }\n")]
    [InlineData("synth", "kit 909 modern\n")]
    [InlineData("plainsynth", "kit 909 modern\n")]
    [InlineData("voice", "kit 909 modern\n")]
    public async Task Migrating_writes_the_name_and_ample_4_plays_another_kit(string name, string written)
    {
        for (int ample = 2; ample <= 3; ample++)
        {
            string song = Song(ample, Songs[name]), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
            Assert.Contains("ample 4", migrated, StringComparison.Ordinal);
            Assert.Contains(written, migrated, StringComparison.Ordinal);
            Assert.Equal((await TakeOf(song)).Sound, (await TakeOf(migrated)).Sound);
        }

        string text = Songs[name].Replace(" vintage", string.Empty, StringComparison.Ordinal);
        (string plain, string plainIdentity) = await TakeOf(Song(4, Songs[name]));
        (string modern, string modernIdentity) = await TakeOf(Song(4, text.Replace("909", "909 modern", StringComparison.Ordinal)));
        Assert.NotEqual(modern, plain);
        Assert.NotEqual(modernIdentity, plainIdentity);
        Assert.Equal((await TakeOf(Song(4, text.Replace("909", "909 balanced", StringComparison.Ordinal)))).Sound, plain);
        // the take of the plain text is not the one an older song with the same text has
        Assert.NotEqual((await TakeOf(Song(3, Songs[name]))).Identity, plainIdentity);
    }

    /// <summary>
    /// One block that three changes of ample 4 touch: its kit, the peaks of its voices and a note in a bar without a clip. Each has a word of its own.
    /// </summary>
    [Fact]
    public async Task A_loud_kit_with_a_note_in_a_gap_keeps_its_sound_by_three_words()
    {
        string song = Song(3, "midi-clip n at 1 for 3 {\n  notes 1:0:1:36:127 1:2:1:38:110 2:0:1:36:127 2:2:1:49:120 3:0:1:36:127 3:2:1:38:127\n}\n"
            + "drum-voice d at 1 for 1, 3 for 1 {\n  kit 909\n  voice kick { preset 909-kick  level 6 dB }\n  from n.notes -> notes\n}\n");
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        string was = (await TakeOf(song)).Sound;
        Assert.Equal(was, (await TakeOf(migrated)).Sound);
        foreach ((string word, string without) in new[]
        {
            ("kit 909 modern", "kit 909"), ("  " + VoicePeaks.Parameter + " " + VoicePeaks.Legacy + "\n", string.Empty), ("  " + GapNotes.Parameter + " " + GapNotes.Legacy + "\n", string.Empty),
        })
        {
            Assert.Contains(word, migrated, StringComparison.Ordinal);
            Assert.False(was == (await TakeOf(migrated.Replace(word, without, StringComparison.Ordinal))).Sound, word);
        }
    }

    [Fact]
    public async Task A_song_that_wrote_the_name_keeps_its_take_beside_one_that_did_not()
    {
        (string plain, _) = await TakeOf(Song(3, Songs["kit"]));
        (string named, _) = await TakeOf(Song(3, Songs["kit"].Replace("909", "909 modern", StringComparison.Ordinal)));
        Assert.Equal(plain, named);
        BlockNode kept = KitDefaults.Keep(EngineRig.Parse(Song(3, Songs["fallback"])).Blocks[1]);
        Assert.Equal(kept.Parameters.Single(p => p.Name == "fallback"), new Parameter("fallback", "909 modern", 6) { Before = "909" });
    }

    /// <summary>A module keeps the kit of its own version in a host of any version.</summary>
    [Fact]
    public async Task A_module_of_ample_3_keeps_its_kit_in_an_ample_4_song()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "modules"));
        async Task<string> KitOf(int module, int host)
        {
            string text = $"module beat version 1.0\nample {module}\noutput audio d.audio\n\n" + Songs["kit"];
            await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "modules", "beat.module"), text);
            using ModuleService service = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
            AmpleDocument doc = service.ParseExpanded(Song(host, "use beat@1.0 as b {\n}\n\nmaster master {\n  from b.audio -> audio\n}\n"), EngineRig.Spec);
            return AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "b/d").Parameters.Single(p => p.Name == "kit").Value;
        }

        Assert.Equal("909 modern", await KitOf(3, 4));
        Assert.Equal("909 classic", await KitOf(1, 4));
        Assert.Equal("909", await KitOf(4, 3));
    }

    /// <summary>A component of ample 3 that plays the 909 keeps it: in its own file and in a song, both written by the migration.</summary>
    /// <param name="kit">The kit as the call names it.</param>
    [Theory]
    [InlineData("909")]
    [InlineData("\"909\"")]
    public void A_component_keeps_its_kit(string kit)
    {
        string component = "component demo.x.beat version 1.0.0 current {\n  id \"demo.x.beat\"\n  input notes: Notes\n  output audio: Audio\n  process {\n    emit notes |> drum-voice(kit="
            + kit + ")\n  }\n}\n";
        Assert.Contains("kit=\"909 modern\"", ComponentFileMigration.Plan("ample 3\n\n" + component, EngineRig.Spec).Text, StringComparison.Ordinal);
        string song = Song(3, "\n" + component + "\nmidi-clip n at 1 for 1 {\n  notes 1:0:1:36:100\n}\ndemo.x.beat b at 1 for 1 {\n  from n.notes -> notes\n}\n");
        Assert.Contains("kit=\"909 modern\"", AmpleMigration.Plan(song, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    /// <summary>The same songs in the browser (web/lib/test/kit-default.test.mjs): the left side of the take of ample 2, 3 and 4, in the exact maths both have.</summary>
    [Fact]
    public async Task The_shared_songs_are_those_of_the_browser()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "drum-voice", "kit-default.json");
        List<Row> made = [];
        foreach ((string name, string blocks) in Songs.Where(s => s.Key != "voice"))
        {
            for (int ample = 2; ample <= 4; ample++)
            {
                string song = Song(ample, blocks.Replace("drums d at 1 for 1 {\n", "drums d at 1 for 1 {\n  math exact\n", StringComparison.Ordinal)
                    .Replace("preset 808-kick }\n", "preset 808-kick }\n  pattern kick:x...\n", StringComparison.Ordinal));   // a pad with one voice builds too
                AmpleDocument doc = EngineRig.Parse(song);
                string seed = BuildEngine.SongSeed(doc, doc.Blocks.Single(b => b.Name == "d")).ToString(System.Globalization.CultureInfo.InvariantCulture);
                made.Add(new Row(name, ample, song, seed, await VoicePeaksTests.LeftHashOf(song)));
            }
        }

        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_KIT_DEFAULT") == "1") await File.WriteAllTextAsync(file, JsonSerializer.Serialize(made, Json) + "\n");
        else Assert.Equal(JsonSerializer.Deserialize<List<Row>>(await File.ReadAllTextAsync(file), Json), made);
    }

    [Theory]
    [InlineData(3, "")]
    [InlineData(1, "")]
    [InlineData(1, "  voice snare { source 808  gain -2 dB }\n")]   // a block with sections reads as ample 2: its 909 is modern, not classic
    public async Task A_variant_with_another_kit_is_named_after_that_kit_and_sounds_as_the_line_in_the_song(int ample, string voice)
    {
        string Text(string kit) => Song(ample, $"drums d at 1 for 1 {{\n  kit {kit}\n{voice}{Beat}");
        (string plain, _, _) = await BuiltOf(Text("909"));
        (string there, _, PlanRecord other) = await BuiltOf(Text("909"), new() { ["kit"] = "808" });
        Assert.NotEqual(plain, there);
        Assert.Equal((await TakeOf(Text("808"))).Sound, there);
        Assert.Contains("{\"Name\":\"kit\",\"Value\":\"808\"}", other.SettingsJson, StringComparison.Ordinal);
        Assert.NotEqual((await BuiltOf(Text("909"))).Plan.SourceHash, other.SourceHash);
        (string back, _, _) = await BuiltOf(Text("808"), new() { ["kit"] = "909" });
        Assert.Equal(plain, back);
    }

    [Theory]
    [InlineData(4, 3)]
    [InlineData(4, 2)]
    [InlineData(4, 1)]
    [InlineData(3, 4)]
    public async Task A_variant_of_a_block_of_a_module_reads_as_the_file_of_that_module(int song, int file)
    {
        string Text(string kit) => Song(song, $"drums d at 1 for 1 {{\n  kit {kit}\n{Beat}");
        string written = (await BuiltOf(Text("909"), file: file)).Sound;
        Assert.Equal(written, (await BuiltOf(Text("808"), new() { ["kit"] = "909" }, file)).Sound);
    }

    // an option of ample 4 in the voice section: the build reads the whole block as ample 4, in every song (VoiceOptions)
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_variant_of_a_synth_with_a_voice_option_of_ample_4_has_no_older_word(int ample)
    {
        string Text(string gain) => Song(ample, "midi-clip a at 1 for 1 {\n  notes 1:0:2:45:100\n}\n\n"
            + $"synth d at 1 for 1 {{\n  gain {gain}\n  osc 1 {{ wave pulse  pulse-width 30% }}\n  voice {{ new-note cut }}\n  from a.notes -> notes\n}}\n");
        (string sound, _, PlanRecord plan) = await BuiltOf(Text("-6 dB"), new() { ["gain"] = "-9 dB" });
        Assert.DoesNotContain(PulseOffset.Legacy, plan.SettingsJson, StringComparison.Ordinal);
        Assert.Equal((await BuiltOf(Text("-9 dB"))).Sound, sound);
    }

    [Fact]
    public async Task A_kit_and_a_voice_on_one_line_are_both_written()
    {
        string song = Song(3, "drums d at 1 for 1 {\n  kit 909; voice snare { source 909 }; voice clap { source 909.clap  gain -2 dB }\n" + Beat);
        SongMigrationPlan plan = AmpleMigration.Plan(song, EngineRig.Spec);
        const string Written = "  kit 909 modern; voice snare { source 909 modern }; voice clap { source 909 modern.clap  gain -2 dB }";
        Assert.Contains(Written, plan.Text.Split('\n'));
        Assert.Equal((await TakeOf(song)).Sound, (await TakeOf(plan.Text)).Sound);
        LineChange shown = Assert.Single(AmpleMigration.ChoiceDiffs(song, EngineRig.Spec).SelectMany(d => d.Keep), c => c.After.Contains("909 modern", StringComparison.Ordinal));
        Assert.Equal(Written, shown.After);   // the preview shows the line once, as it is written
    }

    [Fact]
    public void A_step_that_adds_or_removes_an_option_of_a_section_is_refused()
    {
        BlockNode was = EngineRig.Parse(Song(3, Songs["source"])).Blocks.Single(b => b.Name == "d");
        static SectionNode With(SectionNode s, IEnumerable<Parameter> options)
        {
            SectionNode copy = new() { Kind = s.Kind, Label = s.Label, Path = s.Path, Line = s.Line, CloseLine = s.CloseLine };
            copy.Parameters.AddRange(options);
            return copy;
        }

        BlockNode fewer = AmpleVersions.WithParameters(was, was.Parameters, [.. was.Sections.Select(s => With(s, s.Parameters.Skip(1)))]);
        BlockNode more = AmpleVersions.WithParameters(was, was.Parameters, [.. was.Sections.Select(s => With(s, s.Parameters.Append(new Parameter("tune", "1", s.Line))))]);
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.SectionChanges(was, fewer).ToList());
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.SectionChanges(was, more).ToList());
        Assert.Equal(["909 modern.clap", "909 modern"], AmpleMigration.SectionChanges(was, KitDefaults.Keep(was, 3)).Select(c => c.Value));
    }

    private sealed record Row(string Name, int Ample, string Song, string Seed, string Sha256);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string Song(int ample, string blocks) => $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\n{blocks}";

    // the identity: everything the id of the take is made of but the build of the engine, which every change of the code renews
    private static async Task<(string Sound, string Identity)> TakeOf(string song)
    {
        (string sound, string identity, _) = await BuiltOf(song);
        return (sound, identity);
    }

    private static async Task<(string Sound, string Identity, PlanRecord Plan)> BuiltOf(string song, Dictionary<string, string>? variant = null, int? file = null)
    {
        ParseOptions options = new() { ApplyNoteFlow = true };
        if (file is { } own) options.BlockVersions = new Dictionary<string, int> { ["d"] = own };   // as a module of ample N writes it
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport built = await rig.Engine.BuildAsync(Parser.Parse(song, EngineRig.Spec, options),
            variant is null ? null : new BuildOptions(Only: "d", Override: new BlockOverride("d", null, "variant", false, null, variant)));
        BlockResult d = built.Blocks.Single(b => b.Block == "d");
        Assert.True(d.TakeId is not null, d.Message);
        TakeRecord take = rig.Bank.GetTake(d.TakeId!);
        PlanRecord plan = rig.Bank.GetPlan(take.PlanId).Plan;
        JsonObject settings = JsonNode.Parse(plan.SettingsJson)!.AsObject();
        Assert.True(settings.Remove("codeBuild"));
        string identity = string.Join('\n', plan.Inputs.Select(i => i.ToString()).Order(StringComparer.Ordinal).Append(plan.SourceHash).Append(settings.ToJsonString()));
        using Stream data = rig.Bank.OpenData(take.Data.First(x => x.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream bytes = new();
        data.CopyTo(bytes);
        return (Sha(bytes.ToArray()), Sha(Encoding.UTF8.GetBytes(identity)), plan);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..12];
}
