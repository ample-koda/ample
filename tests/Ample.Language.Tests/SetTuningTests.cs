namespace Ample.Language.Tests;

/// <summary>The tuning of the sample sets whose note names are an octave off the sound (SetTuning, issue 2484): the word or the version decides, the step from ample 2 keeps the sound.</summary>
[CollectionDefinition("Set tuning fingerprints", DisableParallelization = true)]
public sealed class SetTuningFingerprintRun;

[Collection("Set tuning fingerprints")]
public sealed class SetTuningTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";
    private const string Clip = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:60:100\n}\n\n";

    private static readonly string[] Types = ["bass", "piano", "guitar"];

    private static string Block(string type, string name, string set, string extra = "") => $"{type} {name} at 1 for 1 {{\n  set {set}\n{extra}  from n.notes -> notes\n}}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string? Tuning(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name).Parameters.SingleOrDefault(p => p.Name == "tuning")?.Value;

    [Theory]
    [InlineData("pack:free/growlybass/sustain", -12)]
    [InlineData("\"pack:free/growlybass/sustain\"", -12)]
    [InlineData("pack:free/black-and-blue-basses/babyblue", -12)]
    [InlineData("pack:free/black-and-blue-basses/darkblack", -12)]
    [InlineData("pack:free/black-and-green-guitars/green-electric", -12)]
    [InlineData("pack:free/osiris-piano/upright", 12)]
    [InlineData("pack:free/vsco-2-ce/violin-pizzicato", 0)]   // ample 3: as written; shifted from ample 4 (below)
    [InlineData("pack:free/vsco-2-ce/upright-piano", 0)]
    [InlineData("pack:free/meatbass/pizzicato", 0)]
    [InlineData("pack:free/shinyguitar/electric", 0)]
    [InlineData("pack:free/emilyguitar/emily", 0)]
    [InlineData("samples/own", 0)]
    [InlineData(@"pack:free\growlybass\sustain", -12)]
    [InlineData("pack:Free/GrowlyBass/Sustain/", -12)]
    [InlineData("pack:free/growlybass/sustain  # bass", -12)]
    public void The_shift_of_a_set_is_a_table_of_the_measured_packs(string set, int shift) => Assert.Equal(shift, SetTuning.ShiftOf(set, SetTuning.ExactSince));

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 0)]   // released ample 3 never changes: the names as written
    [InlineData(AmpleVersions.PizzicatoOctaveFrom, 12)]
    [InlineData(AmpleVersions.PizzicatoOctaveFrom + 1, 12)]
    public void The_violin_pizzicato_moves_one_octave_up_only_from_its_version(int version, int shift)
    {
        Assert.Equal(shift, SetTuning.ShiftOf("pack:free/vsco-2-ce/violin-pizzicato", version));
        Assert.Equal(version >= SetTuning.ExactSince ? -12 : 0, SetTuning.ShiftOf("pack:free/growlybass/sustain", version));   // the sets of ample 3 keep theirs
    }

    [Fact]
    public void A_copy_of_the_violin_pizzicato_is_known_by_its_files_from_its_version()
    {
        string print = "443f7664ca4da88ee3c6b38847a988c802817f6885702233feac9e6165cc63aa";
        Assert.Equal(0, SetTuning.ShiftOf("samples/pizz", SetTuning.ExactSince, () => print));
        Assert.Equal(12, SetTuning.ShiftOf("samples/pizz", AmpleVersions.PizzicatoOctaveFrom, () => print));
    }

    [Theory]
    [InlineData(null, 3, 3)]
    [InlineData(null, 4, 4)]
    [InlineData(null, 2, 0)]
    [InlineData("exact", 2, 3)]
    [InlineData("exact", 4, 4)]
    [InlineData("ample-legacy-v0.3.0", 4, 3)]
    [InlineData("Ample-Legacy-V0.3.0  # as 0.3.0", 4, 3)]
    [InlineData("ample-legacy-v0.2.2", 4, 0)]
    public void A_tuning_word_reads_the_table_of_a_version(string? written, int blockVersion, int table) => Assert.Equal(table, SetTuning.TableVersion(written, blockVersion));

    [Theory]
    [InlineData(null, 4, 0)]   // a channel without its own word keeps the names as written, whatever the song
    [InlineData("exact", 3, 3)]
    [InlineData("exact", 4, 4)]
    [InlineData("ample-legacy-v0.3.0", 4, 3)]
    public void A_sequencer_channel_reads_its_own_word_and_the_songs_table(string? written, int songVersion, int table) =>
        Assert.Equal(table, SetTuning.ChannelTableVersion(written, songVersion));

    [Fact]
    public void A_block_of_ample_3_never_plays_a_shift_measured_after_0_3_0()
    {
        BlockNode piano = Parse(Head3 + Clip + Block("piano", "pz", "pack:free/vsco-2-ce/violin-pizzicato")).Blocks.Single(b => b.Name == "pz");
        Assert.Equal(0, SetTuning.RootShift(piano, 3, "pack:free/vsco-2-ce/violin-pizzicato"));
        Assert.Equal(12, SetTuning.RootShift(piano, AmpleVersions.PizzicatoOctaveFrom, "pack:free/vsco-2-ce/violin-pizzicato"));
        BlockNode kept = AmpleVersions.WithParameters(piano, [.. piano.Parameters, new Parameter("tuning", SetTuning.Legacy030, piano.Line)]);
        Assert.Equal(0, SetTuning.RootShift(kept, AmpleVersions.PizzicatoOctaveFrom, "pack:free/vsco-2-ce/violin-pizzicato"));
        BlockNode growly = Parse(Head3 + Clip + Block("bass", "b", "pack:free/growlybass/sustain")).Blocks.Single(b => b.Name == "b");
        BlockNode growlyKept = AmpleVersions.WithParameters(growly, [.. growly.Parameters, new Parameter("tuning", SetTuning.Legacy030, growly.Line)]);
        Assert.Equal(-12, SetTuning.RootShift(growlyKept, AmpleVersions.PizzicatoOctaveFrom, "pack:free/growlybass/sustain"));   // 0.3.0's own table stays
    }

    [Fact]
    public void Only_the_pizzicato_is_a_set_whose_shift_starts_at_ample_4() =>
        Assert.Equal(["pack:free/vsco-2-ce/violin-pizzicato"], SetTuning.PacksShiftedFrom(AmpleVersions.PizzicatoOctaveFrom));

    [Fact]
    public void An_ample_2_block_reads_the_names_as_written_and_an_ample_3_block_at_the_pitch()
    {
        string body = Clip + Block("bass", "b", "pack:free/growlybass/sustain");
        AmpleDocument two = Parse(Head2 + body), three = Parse(Head3 + body);
        Assert.Equal(0, SetTuning.RootShift(two.Blocks.Single(b => b.Name == "b"), 2, "pack:free/growlybass/sustain"));
        Assert.Equal(-12, SetTuning.RootShift(three.Blocks.Single(b => b.Name == "b"), 3, "pack:free/growlybass/sustain"));
        Assert.Equal(SetTuning.Legacy, Tuning(AmpleVersions.ForBuild(two), "b"));
    }

    [Fact]
    public void Migrating_writes_the_legacy_word_into_blocks_of_a_shifted_set_only_and_keeps_a_written_tuning()
    {
        string text = Head2 + Clip
            + Block("bass", "gb", "pack:free/growlybass/sustain")
            + Block("piano", "bl", "pack:free/black-and-blue-basses/darkblack")
            + Block("guitar", "gg", "pack:free/black-and-green-guitars/green-electric")
            + Block("bass", "ok", "pack:free/meatbass/pizzicato")
            + Block("bass", "own", "samples/own")
            + Block("bass", "sfz", "samples/keys.sfz")
            + Block("bass", "builtin", "analog-808")
            + Block("bass", "set", "pack:free/growlybass/sustain", "  tuning exact\n");
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(3, plan.To);
        foreach (string n in (string[])["gb", "bl", "gg"]) Assert.Equal(SetTuning.Legacy, Tuning(after, n));
        Assert.Null(Tuning(after, "ok"));
        Assert.Equal(SetTuning.Legacy, Tuning(after, "own"));   // a folder of the project may be a copy of a pack: only its files tell
        Assert.Null(Tuning(after, "sfz"));
        Assert.Null(Tuning(after, "builtin"));
        Assert.Equal("exact", Tuning(after, "set"));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void An_ample_2_song_with_a_growlybass_block_gets_the_migration_note_and_one_without_does_not()
    {
        Diagnostic note = Assert.Single(Parse(Head2 + Clip + Block("bass", "b", "pack:free/growlybass/sustain")).Diagnostics, d => d.Code == "AMP1150");
        Assert.Contains("tuning " + SetTuning.Legacy, note.Fix!.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(Head2 + Clip + Block("bass", "b", "pack:free/meatbass/pizzicato")).Diagnostics, d => d.Code == "AMP1150");
        Assert.DoesNotContain(Parse(Head3 + Clip + Block("bass", "b", "pack:free/growlybass/sustain")).Diagnostics, d => d.Code == "AMP1150");
    }

    [Fact]
    public void A_folder_copy_is_known_by_its_files_and_only_when_the_folder_is_not_a_pack()
    {
        string print = SetTuning.Fingerprint([("a2", "sha256:aa"), ("e2", "sha256:bb")]);
        IDisposable taught = SetTuning.Learn(print, -12);
        try
        {
            Assert.Equal(-12, SetTuning.ShiftOf("samples/growly", SetTuning.ExactSince, () => print));
            Assert.Equal(-12, SetTuning.ShiftOf(@"samples\growly", SetTuning.ExactSince, () => print));
            Assert.Equal(0, SetTuning.ShiftOf("samples/growly", SetTuning.ExactSince, () => SetTuning.Fingerprint([("a2", "sha256:aa"), ("e2", "sha256:changed")])));
            Assert.Equal(0, SetTuning.ShiftOf("samples/growly", SetTuning.ExactSince, () => SetTuning.Fingerprint([("a2", "sha256:aa")])));
            Assert.Equal(0, SetTuning.ShiftOf("pack:free/meatbass/pizzicato", SetTuning.ExactSince, () => print));   // a pack is known by its name only
            Assert.Equal(0, SetTuning.ShiftOf("samples/growly", SetTuning.ExactSince));
        }
        finally
        {
            taught.Dispose();
        }
    }

    [Fact]
    public void The_fingerprint_does_not_depend_on_the_order_or_the_case_of_the_names() =>
        Assert.Equal(SetTuning.Fingerprint([("a2", "sha256:aa"), ("E2", "sha256:bb")]), SetTuning.Fingerprint([("e2", "sha256:bb"), ("A2", "sha256:aa")]));

    private static string Folder(string name) => Block("bass", name, "samples/" + name);

    [Fact]
    public void A_host_that_knows_the_files_gets_the_word_only_where_the_set_is_shifted()
    {
        string text = Head2 + Clip + Folder("copy") + Folder("other") + Block("bass", "pack", "pack:free/growlybass/sustain");
        AmpleDocument after = Parse(AmpleMigration.Plan(text, Corpus.Spec, setShift: (set, v) => set.Trim() == "samples/copy" ? -12 : SetTuning.ShiftOf(set, v)).Text);
        Assert.Equal(SetTuning.Legacy, Tuning(after, "copy"));
        Assert.Null(Tuning(after, "other"));
        Assert.Equal(SetTuning.Legacy, Tuning(after, "pack"));
        // without a host that knows the files every project folder gets it: the old reading, the same sound for a folder that is no copy
        AmpleDocument unknown = Parse(AmpleMigration.Plan(text, Corpus.Spec).Text);
        Assert.Equal(SetTuning.Legacy, Tuning(unknown, "other"));
    }

    [Fact]
    public void AMP1150_names_a_project_folder_only_when_a_host_knows_it_is_a_copy()
    {
        string folder = Head2 + Clip + Folder("other");
        Assert.DoesNotContain(Parse(folder).Diagnostics, d => d.Code == "AMP1150");   // no host: a folder alone is no change of sound
        Assert.DoesNotContain(Parser.Parse(folder, Corpus.Spec, new ParseOptions { SetShift = (_, _) => 0 }).Diagnostics, d => d.Code == "AMP1150");
        Assert.Single(Parser.Parse(folder, Corpus.Spec, new ParseOptions { SetShift = (_, _) => -12 }).Diagnostics, d => d.Code == "AMP1150");
        // a pack by its name, or another change in the same song, still shows it
        Assert.Single(Parse(Head2 + Clip + Block("bass", "p", "pack:free/growlybass/sustain")).Diagnostics, d => d.Code == "AMP1150");
        Assert.Single(Parse(folder + "physical ph at 1 for 1 {\n  model plucked\n  from n.notes -> notes\n}\n").Diagnostics, d => d.Code == "AMP1150");
    }

    [Theory]
    [InlineData(null, 2, false)]
    [InlineData(null, 3, true)]
    [InlineData("exact", 2, true)]
    [InlineData("\"Exact\"", 1, true)]
    [InlineData("ample-legacy-v0.2.2", 3, false)]
    [InlineData("Ample-Legacy-V0.2.2  # old", 3, false)]
    [InlineData("ample-legacy-v0.3.0", 4, true)]
    public void One_reader_of_the_tuning_word_for_blocks_and_channels(string? written, int version, bool exact) => Assert.Equal(exact, SetTuning.IsExactWord(written, version));

    [Theory]
    [InlineData(null, true)]
    [InlineData("exact", true)]
    [InlineData("\"exact\"", true)]
    [InlineData("ample-legacy-v0.2.2", true)]
    [InlineData("ample-legacy-v0.3.0", true)]
    [InlineData("exakt", false)]
    public void A_channel_word_is_known_or_not(string? written, bool known) => Assert.Equal(known, SetTuning.IsKnownWord(written));

    [Fact]
    public void The_template_default_is_the_exact_word() =>
        Assert.All(Types, t => Assert.Equal(SetTuning.Exact, Corpus.Spec.Templates[t].Parameters["tuning"]));
}
