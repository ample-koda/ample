namespace Ample.Language.Tests;

/// <summary>
/// The decimals of the volume and expression of a midi-clip (issue 3136): ample 3 skipped such a number for a gm and a midi-render, ample 4 plays it, and the migration
/// asks per clip. Without an answer it keeps the sound.
/// </summary>
public sealed class ClipLevelsTests
{
    private const string Gm = "gm keys at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Piano = "piano grand at 1 for 1 {\n  from tune.notes -> notes\n}\n\n";
    private const string Key = "ClipLevels.ExactFrom";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Clip(string lines, string name = "tune") => $"midi-clip {name} at 1 for 1 {{\n  notes \"1:0:4:60:100\"\n{lines}}}\n\n";

    private static string Song(string lines, string players, int version = 3, string composition = "") =>
        $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1{composition} }}\n\n" + Clip(lines) + players;

    private static BlockNode Tune(string text) => Parse(text).Blocks.Single(b => b.Name == "tune");

    private static string? Param(BlockNode b, string name) => b.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim();

    private static SongMigrationPlan Plan(string text, bool asWritten = false) => AmpleMigration.Plan(text, Corpus.Spec, newSound: asWritten ? _ => true : null);

    private static IReadOnlyList<SoundChoice> Asked(SongMigrationPlan plan) => [.. plan.Choices.Where(c => c.Step.Key == Key)];

    [Theory]
    [InlineData("-3.5", true)]
    [InlineData("-3.0", true)]
    [InlineData("-.5", true)]
    [InlineData("-3.5dB", true)]
    [InlineData("\"-3.5\"", true)]
    [InlineData("-3.5  # soft", true)]
    [InlineData("auto(1:-3.5, 2:0)", true)]
    [InlineData("auto(1:-3.5 exp 40, 2:0)", true)]
    [InlineData("lfo(2, -6.5, 0)", true)]
    [InlineData("env(1, 1, 1, 1, -6.5, 0)", true)]
    [InlineData("-3", false)]
    [InlineData("0", false)]
    [InlineData("-3dB", false)]
    [InlineData("auto(1:-3, 2:0)", false)]
    [InlineData("auto(1.5:-3, 2.25:0)", false)]   // the bar has the decimals, the level does not: that was read before
    [InlineData("lfo(2, -6, 0)", false)]
    [InlineData("random(0.25, -12, 0, seed=3)", false)]
    [InlineData(".5", false)]                     // above 0 dB: refused (AMP5506)
    [InlineData("-96.5", false)]
    [InlineData("loud", false)]
    public void A_level_has_decimals_when_a_level_is_written_with_a_point(string value, bool expected) => Assert.Equal(expected, ClipLevels.HasDecimals(value));

    [Fact]
    public void Every_block_that_takes_notes_has_a_known_way_to_read_the_levels()
    {
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values.Where(t => !t.Component && t.Inputs.Any(i => i.Type == "midi")))
        {
            ClipLevelReader kind = ClipLevels.KindOf(new BlockNode { Type = t.Id, Name = "x" });
            ClipLevelReader expected = !t.Outputs.Any(o => o.Type == "audio") ? ClipLevelReader.PassesOn
                : t.Id is "gm" or "midi-render" ? ClipLevelReader.Controllers : t.Id == "tracker" ? ClipLevelReader.None : ClipLevelReader.Sound;
            Assert.True(kind == expected, $"{t.Id} is {kind}, not {expected}: put it in ClipLevels.NoteBlocks or ClipLevels.SoundBlocks");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Without_an_answer_the_migration_writes_the_level_that_sounded(int version)
    {
        string old = Song("  volume -3.5   # not too loud\n  expression -6\n", Gm, version);
        SongMigrationPlan plan = Plan(old);
        Assert.Contains("  volume 0   # not too loud\n  expression -6\n", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(ClipLevels.Parameter, plan.Text, StringComparison.Ordinal);
        SoundChoice choice = Assert.Single(Asked(plan));
        Assert.Equal("tune", choice.Block);
        Assert.False(choice.NewSound);
    }

    [Fact]
    public void As_written_keeps_the_number_and_the_question_has_both_levels_and_the_line()
    {
        SongMigrationPlan plan = Plan(Song("  volume -3.5\n  expression -2.25\n", Gm), asWritten: true);
        Assert.Contains("  volume -3.5\n  expression -2.25\n", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(ClipLevels.Parameter, plan.Text, StringComparison.Ordinal);
        SoundChoice choice = Assert.Single(Asked(plan));
        Assert.True(choice.NewSound);
        // -3.5 and -2.25 dB together are -5.75 dB
        Assert.Equal(
            "\"keys\" (gm) skipped volume -3.5 (line 5) and expression -2.25 (line 6): 0 dB in ample 3, -5.75 dB as written, so 5.75 dB softer.", choice.Question);
    }

    [Fact]
    public void The_text_change_of_both_answers_is_exact()
    {
        ChoiceDiff edit = Assert.Single(AmpleMigration.ChoiceDiffs(Song("  volume -3.5\n", Gm), Corpus.Spec), e => e.Step.Key == Key);
        Assert.Equal(["   5 -   volume -3.5", "   5 +   volume 0"], edit.Lines(false));
        Assert.Equal(["the text stays as it is"], edit.Lines(true));
    }

    [Fact]
    public void Each_clip_has_its_own_answer()
    {
        string old = Song("  volume -3.5\n", Gm) + Clip("  volume -7.5\n", "bassline") + "midi-render low at 1 for 1 {\n  from bassline.notes -> notes\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(old, Corpus.Spec, newSound: b => b.Name == "bassline");
        Assert.Equal("0", Param(Tune(plan.Text), "volume"));
        Assert.Equal("-7.5", Param(Parse(plan.Text).Blocks.Single(b => b.Name == "bassline"), "volume"));
        Assert.Equal([("tune", false), ("bassline", true)], Asked(plan).Select(c => (c.Block, c.NewSound)));
    }

    [Fact]
    public void A_clip_that_another_instrument_follows_keeps_both_sounds_with_the_word()
    {
        SongMigrationPlan plan = Plan(Song("  volume -3.5\n", Gm + Piano));
        Assert.Equal("-3.5", Param(Tune(plan.Text), "volume"));   // 0 would make the piano louder
        Assert.Equal(ClipLevels.Legacy, Param(Tune(plan.Text), ClipLevels.Parameter));
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("  volume -3.5\n", Piano)]                                  // the piano followed it already
    [InlineData("  volume -3\n  expression auto(1:-3, 2:0)\n", Gm)]          // whole numbers
    [InlineData("  volume -0.0\n", Gm)]                                     // 0 dB either way
    [InlineData("  volume auto(1:-3.5, 2:0)\n", Gm)]                        // it stopped the build: no sound to keep
    [InlineData("  volume -3.5\n", "")]                                     // nobody plays it
    [InlineData("  volume -3.5\n  level-decimals exact\n", Gm)]              // the author said which reading
    [InlineData("  volume -3.5\n  level-decimals ample-legacy-v0.3.1\n", Gm)]
    public void A_clip_that_sounds_the_same_is_not_asked_about_and_keeps_its_text(string lines, string players)
    {
        SongMigrationPlan plan = Plan(Song(lines, players));
        Assert.Empty(Asked(plan));
        Assert.Contains(lines, plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_reaches_the_gm_through_note_blocks_and_a_note_pipeline_stays_as_written()
    {
        const string Notes = "  notes \"1:0:1:60:100\" |> transpose(12)\n  volume -3.5\n";
        string old = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\nmidi-clip tune at 1 for 1 {\n" + Notes + "}\n\n"
            + "transpose up {\n  from tune.notes -> notes\n}\n\nchord wide {\n  from up.notes -> notes\n}\n\ngm keys at 1 for 1 {\n  from wide.notes -> notes\n}\n";
        SongMigrationPlan plan = Plan(old);
        Assert.Contains("|> transpose(12)\n  volume 0\n", plan.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("volume", "cc7", true)]
    [InlineData("expression", "cc11", true)]
    [InlineData("volume", "cc11", false)]   // the other controller
    [InlineData("volume", "cc74", false)]
    public void A_synth_whose_source_is_the_controller_keeps_the_reading_with_the_word(string level, string source, bool asked)
    {
        string synth = $"synth lead at 1 for 1 {{\n  osc 1 {{ wave saw }}\n  mod 1 {{ from {source}  to filter1.cutoff  amount 50 }}\n  from tune.notes -> notes\n}}\n";
        SongMigrationPlan plan = Plan(Song($"  {level} -3.5\n", synth));
        Assert.Equal(asked ? ClipLevels.Legacy : null, Param(Tune(plan.Text), ClipLevels.Parameter));
        Assert.Equal("-3.5", Param(Tune(plan.Text), level));
    }

    [Theory]
    [InlineData("use groove@1.0 as part {\n  from tune.notes -> notes\n}\n")]
    [InlineData("koda.test.player part {\n  from tune.notes -> notes\n}\n")]
    public void What_a_module_or_a_component_does_is_not_known_so_the_word_keeps_it(string player)
    {
        string old = Song("  volume -3.5\n", Gm + player);
        BlockNode clip = Tune(old);
        AmpleDocument doc = Parse(old);
        SongFacts facts = SongFacts.Of(doc.Project, doc.Blocks).With(doc.Uses) with { WritesText = true };
        Assert.Contains(ClipLevels.Readers(clip, facts), r => r.Kind == ClipLevelReader.Unknown);
        BlockNode kept = ClipLevels.KeepLegacy(clip, facts);
        Assert.Equal(ClipLevels.Legacy, Param(kept, ClipLevels.Parameter));
        Assert.Equal("-3.5", Param(kept, "volume"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Migrating_twice_changes_nothing(bool asWritten)
    {
        foreach (string players in new[] { Gm, Gm + Piano, Piano })
        {
            string once = Plan(Song("  volume -3.5\n", players), asWritten).Text;
            SongMigrationPlan twice = Plan(once, asWritten);
            Assert.Equal(once, twice.Text);
            Assert.False(twice.Changed);
        }
    }

    [Fact]
    public void The_quick_fix_of_the_editors_keeps_the_sound()
    {
        (Fix? fix, string? reason) = AmpleMigration.CheckFix(Song("  volume -3.5\n", Gm), Corpus.Spec);
        Assert.True(fix is not null, reason);
        Assert.Contains("  volume 0\n", fix!.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "", true)]
    [InlineData(3, "", true)]
    [InlineData(3, "  level-decimals exact\n", false)]
    [InlineData(4, "", false)]
    [InlineData(4, "  level-decimals ample-legacy-v0.3.1\n", true)]
    public void A_clip_has_the_reading_of_its_word_or_its_version(int version, string line, bool legacy) =>
        Assert.Equal(legacy, ClipLevels.IsLegacy(Tune(Song("  volume -3.5\n" + line, Gm, version)), version));

    [Fact]
    public void A_build_keeps_the_text_of_the_level_and_adds_the_word_only_where_decimals_are()
    {
        static BlockNode Built(string lines) => AmpleVersions.ForBuild(Parse(Song(lines, Gm))).Blocks.Single(b => b.Name == "tune");
        Assert.Equal("-3.5", Param(Built("  volume -3.5\n"), "volume"));
        Assert.True(ClipLevels.IsLegacy(Built("  volume -3.5\n"), 3));
        Assert.Null(Param(Built("  volume -3\n"), ClipLevels.Parameter));
        // the identity of the take of an older clip has no word; a clip whose decimals count has one
        Assert.DoesNotContain(ClipLevels.Identity(Built("  volume -3.5\n"), Built("  volume -3.5\n").Parameters), p => p.Name == ClipLevels.Parameter);
        BlockNode four = Tune(Song("  volume -3.5\n", Gm, 4)), whole = Tune(Song("  volume -3\n", Gm, 4));
        Assert.Contains(ClipLevels.Identity(four, four.Parameters), p => p.Name == ClipLevels.Parameter && p.Value == ClipLevels.Exact);
        Assert.DoesNotContain(ClipLevels.Identity(whole, whole.Parameters), p => p.Name == ClipLevels.Parameter);
    }

    [Theory]
    [InlineData(3, 4, true)]    // a module file of ample 3 in a song of ample 4 keeps its reading
    [InlineData(4, 3, false)]   // a module file of ample 4 in a song of ample 3 has the new one
    public void A_clip_of_a_module_has_the_reading_of_its_file(int file, int song, bool legacy)
    {
        AmpleDocument doc = Parse(Song("  volume -3.5\n", Gm, song));
        foreach (BlockNode b in doc.Blocks) b.AmpleVersion = file;
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "tune");
        Assert.Equal(legacy, ClipLevels.IsLegacy(built, song));
        Assert.Equal("-3.5", Param(built, "volume"));
    }

    [Fact]
    public void The_note_names_the_clip_the_block_and_the_line_and_stops_no_strict_song()
    {
        AmpleDocument doc = Parse(Song("  volume -3.5\n", Gm, 3, "  strict on"));
        Diagnostic note = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1157");
        Assert.Equal(Severity.Info, note.Severity);
        Assert.Equal(5, note.Line);
        Assert.Equal("\"keys\" (gm) skips volume -3.5 of \"tune\": it plays at 0 dB.", note.Message);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("-3.5", true)]
    [InlineData("-3", false)]
    public void An_ample_3_song_gets_the_offer_to_migrate_only_for_a_level_with_decimals(string value, bool expected)
    {
        // silent: no other step touches the song (a gm is touched from ample 2 only)
        string song = Song($"  volume {value}\n", Gm);
        Assert.Equal(expected, ClipLevels.MayHaveDecimals(song.Split('\n')));
        Assert.Equal(expected, Parse(song).Diagnostics.Any(d => d.Code == "AMP1150"));
    }

    [Theory]
    [InlineData(4, "-3.5", Gm, false)]
    [InlineData(3, "-3", Gm, false)]
    [InlineData(3, "-3.5", Piano, false)]
    [InlineData(4, "random(0.25, -12, 0, seed=3)", Gm, false)]
    [InlineData(4, "random(0.25, -12, 0, seed=3)", Piano, false)]
    [InlineData(3, "random(0.25, -12, 0, seed=3)", Piano, true)]
    [InlineData(3, "random(0.25, -12, 0, seed=3)", Gm, false)]
    [InlineData(3, "wobble(2)", Gm, true)]
    [InlineData(3, "wobble(2)", Piano, true)]
    public void The_note_is_there_exactly_when_a_level_plays_at_0_dB(int version, string value, string players, bool expected) =>
        Assert.Equal(expected, Parse(Song($"  volume {value}\n", players, version)).Diagnostics.Any(d => d.Code == "AMP1157"));
}
