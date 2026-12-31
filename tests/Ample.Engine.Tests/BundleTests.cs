using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Library;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

// Plan bundles BU01 to BU03: saving blocks as a bundle, placing it under new names and handing the saved audio to the build.
[Trait("Category", "Bundles")]
public sealed class BundleTests
{
    private const string Seq = "sequencer 1\nchannel kick drum sample=samples/kick.wav\npattern p bars=1\n  kick x...x...x...x...\nplaylist\n  clip p track=1 at=1 for=2\n";
    private const string SongText = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nsequencer groove at 1 for 2 {\n  file sequences/a.seq\n}\n";

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "sequences"));
        short[] hit = new short[300];
        hit[0] = 30000;
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", "kick.wav"), Wav.Encode(hit, 44100));
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "sequences", "a.seq"), Seq);
        return rig;
    }

    private static List<(string Role, byte[] Data)>? TakeOf(EngineRig rig, BuildReport report, string block)
    {
        string? id = report.Blocks.FirstOrDefault(b => b.Block == block)?.TakeId;
        if (id is null) return null;
        List<(string Role, byte[] Data)> outputs = [];
        foreach (TakeDataRef data in rig.Bank.GetTake(id).Data)
        {
            using Stream stream = rig.Bank.OpenData(data.DataId);
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            outputs.Add((data.Role, copy.ToArray()));
        }

        return outputs;
    }

    private static string Home() => Directory.CreateTempSubdirectory("ample-bundles-").FullName;

    private static async Task<(EngineRig Rig, string Home, BundleInfo Info, byte[] Audio)> SavedAsync()
    {
        EngineRig rig = await RigAsync();
        AmpleDocument doc = EngineRig.Parse(SongText);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, doc, EngineRig.Spec, ["groove"], "Groove loop", "a kick", _ => 7UL, b => TakeOf(rig, report, b), "2026-10-08T10:00:00Z");
        return (rig, home, info, rig.Master(report));
    }

    [Fact]
    public async Task A_saved_bundle_is_a_folder_with_the_text_the_files_and_the_audio()
    {
        (EngineRig rig, string home, BundleInfo info, _) = await SavedAsync();
        using (rig)
        {
            Assert.Equal("groove-loop", info.Id);
            Assert.Equal(["groove"], info.Blocks);
            Assert.Equal(["samples/kick.wav", "sequences/a.seq"], info.Files.Select(f => f.Path));
            Assert.Contains(info.Slots, s => s.Block == "groove" && s.Param == "file" && s.Value == "sequences/a.seq");
            Assert.Contains(info.Takes, t => t.Role == "mix");
            Assert.True(File.Exists(Path.Combine(home, "bundles", "groove-loop", "files", "samples", "kick.wav")));
            Assert.Contains("sequencer groove", File.ReadAllText(Path.Combine(home, "bundles", "groove-loop", "blocks.amplet")), StringComparison.Ordinal);
            Assert.Equal(["groove-loop"], Bundles.List(home).Select(b => b.Id));
            BundleInfo second = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(SongText), EngineRig.Spec, ["groove"], "Groove loop", string.Empty, _ => 7UL, _ => null, "2026-10-08T10:01:00Z");
            Assert.Equal("groove-loop-2", second.Id);
            Assert.Empty(second.Takes);   // a block without a take is saved without audio
            Bundles.Delete(home, "groove-loop-2");
            Assert.Single(Bundles.List(home));
        }
    }

    [Fact]
    public async Task A_block_that_is_not_seed_free_keeps_the_seed_it_had()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(EngineRig.Hello);
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, doc, EngineRig.Spec, ["drums", "chords"], "Beat", string.Empty, _ => 42UL, _ => null, "2026-10-08T10:00:00Z");
        Assert.Equal(42UL, info.Seeds["drums"]);   // the seed is kept next to the text: most blocks take no seed line
        Assert.DoesNotContain("seed", File.ReadAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet")), StringComparison.Ordinal);
        Assert.Equal(42UL, Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, false).Seeds["z-drums"]);
        Assert.Equal(["chords", "drums"], info.Blocks.Order());
    }

    [Theory]
    [InlineData(".vscode/tasks.json")]
    [InlineData(".claude/settings.json")]
    [InlineData("x/.git/config")]
    public async Task A_bundle_that_was_received_never_places_a_file_that_steers_another_program(string place)
    {
        (EngineRig source, string home, BundleInfo info, _) = await SavedAsync();
        using (source)
        using (EngineRig target = await EngineRig.CreateAsync())
        {
            string folder = Path.Combine(home, "bundles", info.Id), json = Path.Combine(folder, "bundle.json");
            string text = File.ReadAllText(json);
            Assert.Contains("samples/kick.wav", text, StringComparison.Ordinal);
            File.WriteAllText(json, text.Replace("samples/kick.wav", place, StringComparison.Ordinal));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, "files", place))!);
            File.Move(Path.Combine(folder, "files", "samples", "kick.wav"), Path.Combine(folder, "files", place));
            AmpleException refused = Assert.Throws<AmpleException>(() => Bundles.Place(home, info.Id, target.ProjectRoot, EngineRig.Spec, [], "in-", null, null, useExisting: false));
            Assert.Equal("AMP5201", refused.DiagnosticCode);
            Assert.False(Path.Exists(Path.Combine(target.ProjectRoot, place)));
        }
    }

    [Fact]
    public async Task Placing_under_new_names_copies_the_files_and_the_build_gives_the_block_its_saved_audio()
    {
        (EngineRig source, string home, BundleInfo info, byte[] saved) = await SavedAsync();
        using (source)
        using (EngineRig target = await EngineRig.CreateAsync())
        {
            BundlePlacement placement = Bundles.Place(home, info.Id, target.ProjectRoot, EngineRig.Spec, [], "intro-", null, null, useExisting: false);
            Assert.Equal("intro-groove", placement.Names["groove"]);
            Assert.Contains("sequencer intro-groove", placement.Text, StringComparison.Ordinal);
            Assert.Equal(["samples/kick.wav", "sequences/a.seq"], placement.Files.Select(f => f.Path));
            Assert.Equal(["intro-groove"], placement.Adoptable);
            foreach (BundleFileWrite file in placement.Files)
            {
                string path = Path.Combine(target.ProjectRoot, file.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Data);
            }

            AmpleDocument doc = EngineRig.Parse("composition \"t\" { ample 1  tempo 120  master-seed 9 }\n" + placement.Text);
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            IReadOnlyDictionary<string, IReadOnlyList<RenderOutput>> audio = Bundles.LoadTakes(home, info.Id, placement.Names);
            BuildReport report = await target.Engine.BuildAsync(doc, new BuildOptions { Adopt = block => audio.GetValueOrDefault(block) });
            Assert.Equal("adopted", report.Blocks.Single(b => b.Block == "intro-groove").Status);
            Assert.Equal(saved.Length, target.Master(report).Length);
            // a build again finds the take in the cache
            Assert.Equal("cached", (await target.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "intro-groove").Status);
        }
    }

    [Fact]
    public async Task A_name_the_song_already_has_is_refused_and_the_names_can_be_chosen_one_by_one()
    {
        (EngineRig rig, string home, BundleInfo info, _) = await SavedAsync();
        using (rig)
        {
            Assert.Equal("AMP5392", Assert.Throws<AmpleException>(() => Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, ["groove"], string.Empty, null, null, false)).DiagnosticCode);
            BundlePlacement named = Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, ["groove"], string.Empty, new Dictionary<string, string> { ["groove"] = "drop" }, null, true);
            Assert.Equal("drop", named.Names["groove"]);
            Assert.Equal("AMP5391", Assert.Throws<AmpleException>(() => Bundles.Place(home, "nope", rig.ProjectRoot, EngineRig.Spec, [], string.Empty, null, null, false)).DiagnosticCode);
        }
    }

    [Fact]
    public async Task A_project_file_with_other_content_is_a_conflict_that_the_user_may_accept_but_then_the_audio_is_not_handed_over()
    {
        (EngineRig source, string home, BundleInfo info, _) = await SavedAsync();
        using (source)
        using (EngineRig target = await EngineRig.CreateAsync())
        {
            Directory.CreateDirectory(Path.Combine(target.ProjectRoot, "samples"));
            File.WriteAllBytes(Path.Combine(target.ProjectRoot, "samples", "kick.wav"), Wav.Encode(new short[100], 44100));
            Assert.Equal("AMP5393", Assert.Throws<AmpleException>(() => Bundles.Place(home, info.Id, target.ProjectRoot, EngineRig.Spec, [], "x-", null, null, false)).DiagnosticCode);
            BundlePlacement kept = Bundles.Place(home, info.Id, target.ProjectRoot, EngineRig.Spec, [], "x-", null, null, true);
            Assert.Equal(["samples/kick.wav"], kept.Conflicts);
            Assert.DoesNotContain(kept.Files, f => f.Path == "samples/kick.wav");   // the project's file stays
            Assert.Contains(kept.Files, f => f.Path == "sequences/a.seq");
        }
    }

    [Fact]
    public async Task A_changed_slot_is_written_into_the_text_and_that_block_renders_instead_of_being_handed_the_audio()
    {
        (EngineRig source, string home, BundleInfo info, _) = await SavedAsync();
        using (source)
        using (EngineRig target = await EngineRig.CreateAsync())
        {
            BundlePlacement placement = Bundles.Place(home, info.Id, target.ProjectRoot, EngineRig.Spec, [], "b-", null, new Dictionary<string, string> { ["groove.file"] = "sequences/other.seq" }, false);
            Assert.Contains("file sequences/other.seq", placement.Text, StringComparison.Ordinal);
            Assert.Empty(placement.Adoptable);
        }
    }

    [Fact]
    public async Task A_block_called_like_its_type_keeps_its_type_when_it_is_renamed_and_inner_connections_follow()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(EngineRig.Hello), EngineRig.Spec, ["drums", "mix"], "Beat", string.Empty, _ => 5UL, _ => null, "2026-10-08T10:00:00Z");
        BundlePlacement placement = Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, [], "x-", null, null, false);
        Assert.Contains("drums x-drums at ", placement.Text, StringComparison.Ordinal);
        Assert.Contains("from x-drums.audio -> audio1", placement.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(EngineRig.Parse("composition \"t\" { ample 1  tempo 120  master-seed 9 }\n" + placement.Text).Diagnostics, d => d.Severity == Severity.Error && d.Message.Contains("unknown", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Connections_from_outside_the_bundle_are_left_out_and_listed()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(EngineRig.Hello);
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, doc, EngineRig.Spec, ["bass"], "Bass", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        Assert.Equal(["bass.notes"], info.OpenInputs);
        Assert.DoesNotContain("from chords", File.ReadAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet")), StringComparison.Ordinal);
    }

    // the cables that lead out were dropped by their lines, and a block on one line is one line: the whole block was gone from the bundle
    [Fact]
    public async Task A_block_on_one_line_keeps_its_settings_when_its_cable_from_outside_is_left_out()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = EngineRig.Hello.Replace("ample 1", "ample 4", StringComparison.Ordinal)
            .Replace(
                "bass bass at 1 for 4 {\n  from chords.notes -> notes\n}",
                "bass bass at 1 for 4 { gain -3 dB; from chords.notes -> notes; from drums.audio -> sidechain }",
                StringComparison.Ordinal);
        Assert.Contains("gain -3 dB", song, StringComparison.Ordinal);
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(song), EngineRig.Spec, ["bass"], "Bass", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        string kept = File.ReadAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet"));
        Assert.Contains("bass.notes", info.OpenInputs);
        Assert.Contains("bass bass", kept, StringComparison.Ordinal);
        Assert.Contains("gain -3 dB", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("from chords", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("from drums", kept, StringComparison.Ordinal);
    }

    // a block on one line that keeps all it has is in the bundle as it is written
    [Fact]
    public async Task A_block_on_one_line_that_loses_nothing_stays_on_its_line_in_the_bundle()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const string bass = "bass bass at 1 for 4 { gain -3 dB; from chords.notes -> notes }", drums = "drums drums at 1 for 4 { pattern beat-A }";
        string song = EngineRig.Hello.Replace("ample 1", "ample 4", StringComparison.Ordinal)
            .Replace("bass bass at 1 for 4 {\n  from chords.notes -> notes\n}", bass, StringComparison.Ordinal)
            .Replace("drums drums at 1 for 4 {\n  pattern beat-A\n}", drums, StringComparison.Ordinal);
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(song), EngineRig.Spec, ["bass", "drums"], "Two", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        string kept = File.ReadAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet"));
        Assert.Contains(drums + "\n", kept, StringComparison.Ordinal);            // nothing left out: its line
        Assert.Contains("bass bass at 1 for 4 {\n  gain -3 dB\n}", kept, StringComparison.Ordinal);   // the cable to the chords is left out: over several lines
    }

    // a bundle with a block on one line that holds two cables, one from a block whose name starts the name of the other: placed with a prefix, each cable gets its own new name
    [Fact]
    public async Task A_bundle_with_two_cables_on_one_line_is_placed_with_each_name_renamed()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const string song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nsynth pad at 1 for 4 { gain -3 dB }\nsynth pad2 at 1 for 4 { gain -6 dB }\n"
            + "bus mix { gains \"0 -3\"; from pad2.audio -> audio2; from pad.audio -> audio1 }\nmaster out { from mix.audio -> audio }\n";
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(song), EngineRig.Spec, ["pad", "pad2", "mix"], "Pads", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        string kept = File.ReadAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet"));
        Assert.Contains("bus mix { gains \"0 -3\"; from pad2.audio -> audio2; from pad.audio -> audio1 }", kept, StringComparison.Ordinal);
        BundlePlacement placed = Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
        AmpleDocument doc = EngineRig.Parse("composition \"x\" { ample 4  tempo 120  master-seed 1 }\n" + placed.Text);
        BlockNode mix = doc.Blocks.Single(b => b.Name == "z-mix");
        Assert.Equal(["z-pad.in1", "z-pad2.in2"], mix.Froms.Select(f => f.Block + "." + f.Input).Order(StringComparer.Ordinal));
        Assert.Contains(mix.Parameters, p => p.Name == "gains");
        Assert.Equal(["z-mix", "z-pad", "z-pad2"], doc.Blocks.Select(b => b.Name).Order(StringComparer.Ordinal));
    }

    private static async Task<(EngineRig Rig, string Home, string Id)> PadsAsync(string blocks, string second = "pad2")
    {
        EngineRig rig = await EngineRig.CreateAsync();
        string song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nsynth pad at 1 for 4 { gain -3 dB }\nsynth " + second + " at 1 for 4 { gain -6 dB }\n"
            + "bus mix { from " + second + ".audio -> audio2; from pad.audio -> audio1 }\nmaster out { from mix.audio -> audio }\n";
        string home = Home();
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(song), EngineRig.Spec, ["pad", second, "mix"], "Pads", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        File.WriteAllText(Path.Combine(home, "bundles", info.Id, "blocks.amplet"), blocks);   // a bundle can come from somebody else: its text is what stands there
        return (rig, home, info.Id);
    }

    // a cable the parser did not read (no output) is not counted as one: the good cable beside it gets its new name, and the name that only starts the same is left alone
    [Fact]
    public async Task A_cable_that_was_not_read_does_not_take_the_new_name_of_the_one_beside_it()
    {
        (EngineRig rig, string home, string id) = await PadsAsync("synth pad at 1 for 4 { gain -3 dB }\nsynth pad2 at 1 for 4 { gain -6 dB }\nbus mix { from pad2 -> x; from pad.audio -> audio1 }\n");
        using (rig)
        {
            BundlePlacement placed = Bundles.Place(home, id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
            Assert.Contains("bus z-mix { from pad2 -> x; from z-pad.audio -> audio1 }", placed.Text, StringComparison.Ordinal);
        }
    }

    // two cables from one block on a line both get the new name; a setting that holds the same letters does not
    [Fact]
    public async Task Every_cable_from_a_renamed_block_on_a_line_gets_its_new_name()
    {
        (EngineRig rig, string home, string id) = await PadsAsync("synth pad at 1 for 4 { gain -3 dB }\nsynth pad2 at 1 for 4 { gain -6 dB }\n"
            + "bus mix { gains \"0 0 0\"; from pad.audio -> audio1; from pad2.audio -> audio2; from pad.audio -> audio3 }\n");
        using (rig)
        {
            BundlePlacement placed = Bundles.Place(home, id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
            Assert.Contains("bus z-mix { gains \"0 0 0\"; from z-pad.audio -> audio1; from z-pad2.audio -> audio2; from z-pad.audio -> audio3 }", placed.Text, StringComparison.Ordinal);
        }
    }

    // in an older song a pattern takes the rest of its line: what looks like a cable in it is text, and stays as it is written
    [Fact]
    public async Task A_block_over_several_lines_gets_each_name_and_free_text_that_looks_like_a_cable_is_left()
    {
        (EngineRig rig, string home, string id) = await PadsAsync("synth pad at 1 for 4 {\n  gain -3 dB\n}\nsynth pad2 at 1 for 4 {\n  gain -6 dB\n}\n"
            + "drums beat at 1 for 4 {\n  pattern x---; from pad.audio -> y\n}\nbus mix {\n  from pad2.audio -> audio2\n  from pad.audio -> audio1\n}\n");
        using (rig)
        {
            BundlePlacement placed = Bundles.Place(home, id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
            Assert.Contains("bus z-mix {\n  from z-pad2.audio -> audio2\n  from z-pad.audio -> audio1\n}", placed.Text, StringComparison.Ordinal);
            Assert.Contains("  pattern x---; from pad.audio -> y\n", placed.Text, StringComparison.Ordinal);
        }
    }

    // a block name may hold a hyphen: behind the name of a cable's block only its dot can come, so `pad` is not found in `pad-2`, in either order
    [Theory]
    [InlineData("from pad-2.audio -> audio2; from pad.audio -> audio1", "from z-pad-2.audio -> audio2; from z-pad.audio -> audio1")]
    [InlineData("from pad.audio -> audio1; from pad-2.audio -> audio2", "from z-pad.audio -> audio1; from z-pad-2.audio -> audio2")]
    public async Task A_name_with_a_hyphen_that_starts_as_another_name_keeps_its_own(string cables, string placedCables)
    {
        (EngineRig rig, string home, string id) = await PadsAsync("synth pad at 1 for 4 { gain -3 dB }\nsynth pad-2 at 1 for 4 { gain -6 dB }\nbus mix { " + cables + " }\n", "pad-2");
        using (rig)
        {
            BundlePlacement placed = Bundles.Place(home, id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
            Assert.Contains("bus z-mix { " + placedCables + " }", placed.Text, StringComparison.Ordinal);
        }
    }

    // two blocks that swap names: every place is found before one is written, so no cable is changed twice
    [Fact]
    public async Task Two_blocks_that_swap_names_each_get_the_other_name_once()
    {
        const string blocks = "synth pad at 1 for 4 { gain -3 dB }\nsynth pad2 at 1 for 4 { gain -6 dB }\nbus mix { from pad2.audio -> audio2; from pad.audio -> audio1 }\n";
        (EngineRig rig, string home, string id) = await PadsAsync(blocks);
        using (rig)
        {
            Dictionary<string, string> names = new() { ["pad"] = "pad2", ["pad2"] = "pad", ["mix"] = "mix" };
            BundlePlacement placed = Bundles.Place(home, id, rig.ProjectRoot, EngineRig.Spec, [], string.Empty, names, null, useExisting: false);
            Assert.Contains("bus mix { from pad.audio -> audio2; from pad2.audio -> audio1 }", placed.Text, StringComparison.Ordinal);
        }
    }

    // what is not written as it was read is refused, with the block and the line, in a statement and in the header alike; Place writes nothing, so the project stays as it was
    [Fact]
    public void A_name_or_a_value_that_is_not_found_as_read_is_refused()
    {
        BlockNode mix = EngineRig.Parse("composition \"x\" { ample 4  tempo 120  master-seed 1 }\nsynth pad at 1 for 4 { gain -3 dB }\nbus mix { from pad.audio -> audio1 }\n").Blocks[1];
        AmpleException cable = Assert.Throws<AmpleException>(() => Bundles.Places("bus mix { from pad2.audio -> audio1 }", 2, mix, 4, null, "from", "pad", cable: true));
        Assert.Equal("AMP5391", cable.DiagnosticCode);
        Assert.Contains("the cable from pad of 'mix' is not written on line 3", cable.Message, StringComparison.Ordinal);
        AmpleException header = Assert.Throws<AmpleException>(() => Bundles.Places("bus mix at 1 for 4 { from pad.audio -> audio1 }", 2, mix, 4, null, "for", "8", cable: false));
        Assert.Contains("the value of for of 'mix'", header.Message, StringComparison.Ordinal);
        Assert.Equal([17], Bundles.Places("bus mix at 1 for 4 { from pad.audio -> audio1 }", 2, mix, 4, null, "for", "4", cable: false));
        // the word is looked for as a word: `at` is not found in the name
        Assert.Equal([13], Bundles.Places("bus beat1 at 1 for 4 { from pad.audio -> audio1 }", 2, mix, 4, null, "at", "1", cable: false));
    }

    // a value that reads another block of the bundle follows its new name, as a cable does: else the placed clip reads a block of the song that has the old name
    [Theory]
    [InlineData("midi-clip echo at 1 for 4 { notes theme.notes |> transpose(+7) }\n", "midi-clip z-echo at 1 for 4 { notes z-theme.notes |> transpose(+7) }")]
    [InlineData("midi-clip echo at 1 for 4 {\n  notes theme.notes |> transpose(+7)\n}\n", "midi-clip z-echo at 1 for 4 {\n  notes z-theme.notes |> transpose(+7)\n}")]
    public async Task A_value_that_reads_a_block_of_the_bundle_follows_its_new_name(string echo, string placedEcho)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\n" + echo
            + "synth pad at 1 for 4 { from echo.notes -> notes }\nmaster out { from pad.audio -> audio }\n";
        Assert.DoesNotContain(EngineRig.Parse(song).Diagnostics, d => d.Severity == Severity.Error);
        string home = Home();
        string[] blocks = ["theme", "echo", "pad"];
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, EngineRig.Parse(song), EngineRig.Spec, blocks, "Clips", string.Empty, _ => 1UL, _ => null, "2026-10-08T10:00:00Z");
        BundlePlacement placed = Bundles.Place(home, info.Id, rig.ProjectRoot, EngineRig.Spec, [], "z-", null, null, useExisting: false);
        Assert.Contains(placedEcho, placed.Text, StringComparison.Ordinal);
        Assert.Contains("midi-clip z-theme at 1 for 4 { notes 1:0:1:60:100 }", placed.Text, StringComparison.Ordinal);
        Assert.Contains("synth z-pad at 1 for 4 { from z-echo.notes -> notes }", placed.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(" theme.notes", placed.Text, StringComparison.Ordinal);
    }

    // a bundle folder can be copied in by hand: the paths its bundle.json names are refused when they lead out of the bundle (CLAUDE.md security rule 1)
    [Theory]
    [InlineData("../outside.bin")]
    [InlineData("takes/../../outside.bin")]
    [InlineData("..\\outside.bin")]
    [InlineData("{0}")]
    [Trait("Speed", "Slow")]
    public async Task A_path_in_bundle_json_that_leads_out_of_the_bundle_is_refused(string spelling)
    {
        (EngineRig rig, string home, BundleInfo info, _) = await SavedAsync();
        using (rig)
        {
            string folder = Path.Combine(home, "bundles", info.Id);
            byte[] secret = "outside the bundle"u8.ToArray();
            string outside = Path.Combine(home, "bundles", "outside.bin");
            File.WriteAllBytes(outside, secret);
            string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(secret));
            string path = string.Format(System.Globalization.CultureInfo.InvariantCulture, spelling, outside.Replace('\\', '/'));
            System.Text.Json.Nodes.JsonNode json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "bundle.json")))!;
            json["takes"]![0]!["file"] = path;
            json["takes"]![0]!["sha256"] = hash;
            File.WriteAllText(Path.Combine(folder, "bundle.json"), json.ToJsonString());
            Assert.Equal(hash, Bundles.Get(home, info.Id).Takes[0].Sha256);   // the hash fits: only the path check stands between the bundle and the file
            AmpleException ex = Assert.Throws<AmpleException>(() => Bundles.LoadTakes(home, info.Id, new Dictionary<string, string> { ["groove"] = "groove" }));
            Assert.StartsWith("AMP520", ex.DiagnosticCode, StringComparison.Ordinal);
        }
    }
}
