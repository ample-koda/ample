namespace Ample.Language.Tests;

/// <summary>The AMPLE version a song says it was written for, the registry of upgrade steps, the in-memory upgrade and the migration (issue 1837: ample 2).</summary>
public sealed class AmpleVersionTests
{
    private const string Drums1 = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x7..X9..o3.. snare:....x...\"\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static HashSet<string> Types(params string[] names) => new(names, StringComparer.Ordinal);

    // a step that writes a kit into a drums block without one (the shape of a future step)
    private static BlockNode WithKit(BlockNode b, string kit) =>
        b.Parameters.Any(p => p.Name == "kit") ? b : AmpleVersions.WithParameters(b, [.. b.Parameters, new Parameter("kit", kit, b.Line)]);

    [Fact]
    public void A_song_without_a_version_is_an_error_whose_first_fix_migrates_and_keeps_the_sound()
    {
        AmpleDocument doc = Parse("composition \"x\" { tempo 100  master-seed 1 }\n");
        Assert.Null(doc.Project!.Ample);
        Assert.Equal(1, AmpleVersions.Of(doc));
        Diagnostic hint = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1118");
        // owner 2026-12-14: the version is required; the first fix writes the current version, the hint names ample 1 for a very old file
        Assert.Equal(Severity.Error, hint.Severity);
        Assert.Equal($"No ample version: write it in the composition line ({AmpleVersions.Stated}).", hint.Message);
        Assert.Contains("very old .amplet file", hint.Hint, StringComparison.Ordinal);
        Assert.Contains("ample 1.", hint.Hint, StringComparison.Ordinal);
        Assert.Equal($"Migrate to {AmpleVersions.Stated} (sound stays)", hint.Fix!.Label);
        Fix add = Assert.Single(hint.Alternatives!);
        Assert.Equal($"Add {AmpleVersions.Stated} (sound may change)", add.Label);
        Assert.Equal($"composition \"x\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}", Apply("composition \"x\" { tempo 100  master-seed 1 }", add));
        Assert.DoesNotContain(hint.Alternatives!, f => f.Text.Contains("ample-ignore", StringComparison.Ordinal));
        Assert.Equal(["AMP1118"], doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code));
        Assert.Equal($"composition \"x\" {{ {AmpleVersions.Stated} }}", Apply("composition \"x\" { }", Assert.Single(Parse("composition \"x\" { }\n").Diagnostics, d => d.Code == "AMP1118").Fix!));
    }

    private static string Apply(string line, Fix fix) => line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];

    [Fact]
    public void A_song_without_a_version_fails_under_strict_too()
    {
        Assert.Contains(Parse("strict on\ncomposition \"x\" { tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code == "AMP1118" && d.Severity == Severity.Error);
    }

    [Fact]
    public void A_song_that_states_a_version_that_reads_the_same_has_no_hint_unless_it_is_ample_1()
    {
        Assert.DoesNotContain(Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code is "AMP1118" or "AMP1119" or "AMP1133");
        AmpleDocument one = Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  kit ample-circuit classic\n  pattern \"kick:x...x...\"\n}\n");
        Assert.Equal(1, one.Project!.Ample);
        Assert.DoesNotContain(one.Diagnostics, d => d.Code is "AMP1118" or "AMP1119");
        Assert.Equal(Severity.Warning, Assert.Single(one.Diagnostics, d => d.Code == "AMP1133").Severity);   // ample 1 always gets the warning
    }

    [Fact]
    public void An_ample_1_song_whose_grid_reads_differently_now_is_offered_the_migration()
    {
        AmpleDocument doc = Parse(Drums1);
        Diagnostic offer = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1133");
        Assert.Equal(Severity.Warning, offer.Severity);
        Assert.Equal(1, offer.Line);
        Assert.Equal($"Migrate to {AmpleVersions.Stated}", offer.Fix!.Label);
        Assert.True(offer.Fix.Risky);   // it spans the song, so "Fix all" leaves it out
        Assert.Equal(7, offer.Fix.EndLine);   // to the end of the text: line 7 is the empty line after the last newline
        Assert.Contains("pattern \"kick:xx7..Xx9..ox3.. snare:....x...\"", offer.Fix.Text, StringComparison.Ordinal);
        Assert.StartsWith($"composition \"x\" {{ {AmpleVersions.Stated}  takes 16  tempo 100", offer.Fix.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("999")]
    [InlineData("0")]
    public void A_version_this_AMPLE_does_not_know_is_an_error(string stated)
    {
        AmpleDocument doc = Parse($"composition \"x\" {{ ample {stated}  tempo 100  master-seed 1 }}\n");
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1119" && d.Severity == Severity.Error);
    }

    [Fact]
    public void The_old_word_project_still_reads_the_same_with_an_error_and_a_quick_fix()
    {
        AmpleDocument doc = Parse("project \"x\" { ample 1  tempo 100  master-seed 1 }\n");
        Assert.Equal("x", doc.Project!.Name);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1117");
        Assert.Equal(Severity.Error, error.Severity);   // an error since v1; the quick fix writes the new word
        Assert.Equal("composition", error.Fix!.Text);
    }

    [Fact]
    public void A_block_in_a_song_cannot_claim_a_version_only_its_definition_says_since_when_it_is_stable()
    {
        const string head = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";
        AmpleDocument doc = Parse(head + "midi-clip a at 1 for 1 {\n  ample 1\n  notes \"1:0:1:60:100\"\n}\n");
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2003");   // "ample" is not a parameter of the block
    }

    [Fact]
    public void The_definitions_of_the_built_in_blocks_say_since_which_version_they_are_stable()
    {
        Assert.All(Corpus.Spec.Templates.Values, t => Assert.True(t.StableSince is >= 1 and <= AmpleVersions.Current, t.Id));
        Assert.Empty(AmpleVersions.StaleTypes(Corpus.Spec, AmpleVersions.Current));
        // a definition that changed after a song's version makes its blocks stale
        UpgradeStep step = new(1, "x", Types("synth"), b => b);
        Assert.Contains("synth", AmpleVersions.StaleTypes(Corpus.Spec, 1, [step]));
        Assert.DoesNotContain("synth", AmpleVersions.StaleTypes(Corpus.Spec, 2, [step]));
        Assert.Contains("drums", AmpleVersions.StaleTypes(Corpus.Spec, 1));   // the drum grid step of ample 2
    }

    [Fact]
    public void The_format_keeps_the_version_and_the_word_the_author_wrote()
    {
        string once = Formatter.Format("composition   \"x\"{tempo 100 master-seed 1}\n", Corpus.Spec);
        Assert.Equal("composition \"x\" { tempo 100  master-seed 1 }\n", once);
        string stated = Formatter.Format("composition \"x\" {ample 1 tempo 100 master-seed 1}\n", Corpus.Spec);
        Assert.Equal("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n", stated);
        Assert.StartsWith("project ", Formatter.Format("project \"x\" { tempo 100  master-seed 1 }\n", Corpus.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void The_build_reads_the_blocks_of_an_ample_1_song_carried_to_ample_2_and_the_text_stays()
    {
        AmpleDocument doc = Parse(Drums1);
        Assert.Equal("\"kick:x7..X9..o3.. snare:....x...\"", doc.Blocks.Single().Parameters.Single(p => p.Name == "pattern").Value);
        AmpleDocument built = AmpleVersions.ForBuild(doc);
        Assert.Equal("\"kick:xx7..Xx9..ox3.. snare:....x...\"", built.Blocks.Single().Parameters.Single(p => p.Name == "pattern").Value);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.Of(built));
        Assert.Same(built, AmpleVersions.ForBuild(built));   // never twice: x7 would become xxx7
        Assert.Equal(doc.Text, built.Text);
        Assert.Equal(doc.Diagnostics, built.Diagnostics);
        AmpleDocument current = Parse(Drums1.Replace("ample 1", AmpleVersions.Stated, StringComparison.Ordinal));
        Assert.Same(current, AmpleVersions.ForBuild(current));
    }

    [Fact]
    public void The_steps_run_in_order_on_the_block_types_they_name()
    {
        UpgradeStep one = new(1, "level is gain", Types("synth"), b => AmpleVersions.WithValues(b, p => p.Name == "level" ? p.Value + "dB" : p.Value));
        UpgradeStep two = new(2, "drums keep their kit", Types("drums"), b => WithKit(b, "old"));
        UpgradeStep[] steps = [two, one];
        BlockNode synth = new() { Type = "synth", Name = "s", Line = 2 };
        synth.Parameters.Add(new Parameter("level", "3", 3));
        BlockNode drums = new() { Type = "drums", Name = "d", Line = 5 };
        Assert.Equal("3dB", AmpleVersions.UpgradeBlock(synth, 1, steps).Parameters.Single().Value);
        Assert.Same(synth, AmpleVersions.UpgradeBlock(synth, 2, steps));
        Assert.Equal("old", AmpleVersions.UpgradeBlock(drums, 1, steps).Parameters.Single(p => p.Name == "kit").Value);
        Assert.Equal(["drums", "synth"], AmpleVersions.TouchedTypes(1, steps).Order());
        Assert.Equal(["drums"], AmpleVersions.TouchedTypes(2, steps).Order());
        Assert.Empty(AmpleVersions.TouchedTypes(3, steps));
    }

    [Fact]
    public void A_migration_stamps_the_current_version_and_shows_what_changes_before_anything_is_written()
    {
        const string old = "composition \"x\" { tempo 100  master-seed 1 }\n# keep me\n";
        SongMigrationPlan plan = AmpleMigration.Plan(old, Corpus.Spec);
        Assert.Equal(1, plan.From);
        Assert.Equal(AmpleVersions.Current, plan.To);
        Assert.Equal($"composition \"x\" {{ {AmpleVersions.Stated}  takes 16  tempo 100  master-seed 1 }}\n# keep me\n", plan.Text);
        LineChange change = Assert.Single(plan.Changes);
        Assert.Equal(1, change.Line);

        SongMigrationPlan again = AmpleMigration.Plan(plan.Text, Corpus.Spec);
        Assert.False(again.Changed);
    }

    [Fact]
    public void A_migration_writes_the_drum_grids_of_an_ample_1_song_for_ample_2_and_reads_the_same()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Drums1, Corpus.Spec, to: 2);
        Assert.Equal([1], plan.Steps.Select(s => s.From).Distinct());
        Assert.Equal(Drums1.Replace("ample 1", "ample 2", StringComparison.Ordinal).Replace("kick:x7..X9..o3..", "kick:xx7..Xx9..ox3..", StringComparison.Ordinal), plan.Text);
        Assert.Equal(2, plan.Changes.Count);
        // the migrated song is read by the build exactly as the old one
        Parameter Built(string text) => AmpleVersions.ForBuild(Parse(text)).Blocks.Single().Parameters.Single(p => p.Name == "pattern");
        // ample 2 takes the quotes off a value (ample 1 keeps them, and the grid reader trims them)
        Assert.Equal(Built(Drums1).Value.Trim('"'), Built(plan.Text).Value);
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Code is "AMP1118" or "AMP1133");
        // the quick fix writes the same text as `ample migrate`
        Fix fix = Parse(Drums1).Diagnostics.Single(d => d.Code == "AMP1133").Fix!;
        Assert.Equal(AmpleMigration.Plan(Drums1, Corpus.Spec).Text, fix.Text);
    }

    [Fact]
    public void A_migration_adds_a_parameter_on_a_line_of_its_own_after_the_header()
    {
        UpgradeStep kit = new(1, "drums keep their kit", Types("drums"), b => WithKit(b, "ample-legacy-v0.1.32"));
        const string old = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n    pattern \"kick:x...\"\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(old, Corpus.Spec, [kit], to: 2);
        Assert.Equal("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n    kit ample-legacy-v0.1.32\n    pattern \"kick:x...\"\n}\n", plan.Text);
    }

    [Fact]
    public void The_notes_of_a_clip_written_as_a_melody_or_chords_come_from_one_reader()
    {
        string head = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n";
        BlockNode melody = Parse(head + "midi-clip hook at 1 for 2 {\n  melody \"a4:2 c5:1 e5:1 r:2 d5:2\"\n}\n").Blocks.Single();
        (string Text, int? Bars)? made = NoteFlow.ShorthandOf(melody, 2, ClipBars.Of(4.0));
        Assert.Equal("1:0:2:69:96 1:2:1:72:96 1:3:1:76:96 2:2:2:74:96", made?.Text);
        Assert.Equal(2, made?.Bars);
        BlockNode chords = Parse(head + "midi-clip c at 1 for 2 {\n  chords Am F\n}\n").Blocks.Single();
        Assert.StartsWith("1:0:4:", NoteFlow.ShorthandOf(chords, 2, ClipBars.Of(4.0))?.Text, StringComparison.Ordinal);
        BlockNode none = Parse(head + "midi-clip e at 1 for 1 {\n}\n").Blocks.Single();
        Assert.Null(NoteFlow.ShorthandOf(none, 2, ClipBars.Of(4.0)));
    }

    [Theory]
    [InlineData(1, "meter 3/4", "", "16")]            // ample 1 read the template default of 16 in every meter: the build writes it
    [InlineData(1, "meter 3/4", "  steps 8\n", "8")]  // a steps of the song stays
    [InlineData(1, "", "", null)]                      // 4/4: both readings are the same
    [InlineData(2, "meter 3/4", "", null)]             // ample 2: four steps for every beat, nothing written
    public void An_ample_1_drums_block_without_steps_keeps_16_steps_in_other_meters(int version, string meter, string steps, string? expected)
    {
        string song = "composition \"x\" { ample " + version + "  tempo 100  " + meter + "  master-seed 1 }\ndrums d at 1 for 1 {\n  pattern kick:x...\n" + steps + "}\n";
        BlockNode built = AmpleVersions.ForBuild(Parse(song)).Blocks.Single();
        Assert.Equal(expected, built.Parameters.LastOrDefault(p => p.Name == "steps")?.Value);
    }
}
