namespace Ample.Language.Tests;

/// <summary>
/// Review of #2021 (ample 2): a migration writes a valid song that the build reads as the old one; a song for a version this AMPLE does not know is never moved down.
/// </summary>
public sealed class AmpleMigrationReviewTests
{
    private const string Head1 = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    // what the build reads, block by block: name -> parameters; quotes that only group words are taken off, as the renderers do (an ample 2 song has none left)
    private static Dictionary<string, Dictionary<string, string>> Read(AmpleDocument doc) =>
        doc.Blocks.ToDictionary(b => b.Name, b => b.Parameters.ToDictionary(p => p.Name, Value, StringComparer.Ordinal), StringComparer.Ordinal);

    private static string Value(Parameter p) => Statements.Unquoted(p with { Value = p.Value.Trim() }).Value;

    private static HashSet<string> Errors(AmpleDocument doc) => [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];

    // the contract (owner, 2026-12-07): a song ample 1 reads migrates, to a text that parses with no new error and that the build reads exactly as the old song,
    // and the quick fix of the editor offers the same migration
    private static void Same(string old)
    {
        SongMigrationPlan plan = AmpleMigration.Plan(old, Corpus.Spec);
        string lf = old.Replace("\r\n", "\n", StringComparison.Ordinal);
        AmpleDocument before = Parse(lf), after = Parse(plan.Text);
        // the editor offers the fix only where the song reads differently (AMP1133); the fix itself must exist for every song, and applied it gives the song of the plan
        Fix? offered = AmpleMigration.MigrateFix(lf.Split('\n'), before.Project!, before.Blocks, Corpus.Spec, before);
        (Fix? asked, string? reason) = AmpleMigration.CheckFix(old, Corpus.Spec);
        Assert.Null(reason);
        Assert.Equal(plan.Text, Applied(lf, offered!));
        Assert.Equal(plan.Text, Applied(lf, asked!));
        if (Migration(before) is { } shown) Assert.Equal(plan.Text, Applied(lf, shown));
        if (Migration(Parser.Parse(old, Corpus.Spec, new ParseOptions { MigrationCheck = false })) is { } typed) Assert.Equal(plan.Text, Applied(lf, typed));
        Assert.Equal(plan.Text, AmpleMigration.Plan(plan.Text, Corpus.Spec).Text);
        Assert.Equal(AmpleVersions.Current, after.Project!.Ample);
        Assert.Empty(Errors(after).Except(Errors(before)));
        Dictionary<string, Dictionary<string, string>> want = Read(AmpleVersions.ForBuild(before)), got = Read(after);
        foreach (BlockNode gone in before.Blocks.Where(b => b.Type == "variants")) want.Remove(gone.Name);   // it makes no sound and goes
        Assert.Equal(want.Keys.Order(), got.Keys.Order());
        foreach ((string block, Dictionary<string, string> ps) in want) Assert.Equal(ps.OrderBy(k => k.Key), got[block].OrderBy(k => k.Key));
    }

    // the migration that the problems of a song offer, or null
    private static Fix? Migration(AmpleDocument doc) =>
        doc.Diagnostics.SelectMany(d => (d.Alternatives ?? []).Prepend(d.Fix)).FirstOrDefault(f => f?.Label.StartsWith("Migrate", StringComparison.Ordinal) == true);

    // a replacement as an editor applies it (columns are code points; the lines of these songs up to the change are plain, or the change ends at the end of a line)
    private static string Applied(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        int last = (fix.EndLine == 0 ? fix.Line : fix.EndLine) - 1;
        Assert.Equal(("replace", 1, lines[last].EnumerateRunes().Count() + 1), (fix.Kind, fix.Col, fix.EndCol));
        return string.Join('\n', [.. lines.Take(fix.Line - 1), fix.Text, .. lines.Skip(last + 1)]);
    }

    // every entry point refuses, and no migration is offered as checked
    private static void Refused(string old, string because)
    {
        Assert.Contains(because, Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(old, Corpus.Spec)).Message, StringComparison.Ordinal);
        (Fix? asked, string? reason) = AmpleMigration.CheckFix(old, Corpus.Spec);
        Assert.Null(asked);
        Assert.Contains(because, reason, StringComparison.Ordinal);
        Assert.Null(Migration(Parse(old)));
    }

    private const string Synth = "synth s at 1 for 1 {\n  wave saw\n}\n\n";
    private const string Reader = "volume g {\n  from v.pick -> audio   # what was picked\n  gain -3\n}\n";
    private const string Pass = "component koda.fx.t version 1.0.0 current {\n  input audio: Audio\n  output audio: Audio\n  property hard: Bool = false\n  process {\n";
    private const string EndPass = "  }\n}\n\n";
    private const string Uses = Synth + "koda.fx.t g {\n  from s.audio -> audio\n}\n\nkoda.fx.t h {\n  hard true\n  from s.audio -> audio\n}\n";

    public static TheoryData<string, string> Forms => new()
    {
        { "a variants block", Synth + "variants v {\n  count 3\n  from s.audio -> block   # take one\n}\n\n" + Reader },
        { "a variants block with a quoted name", Synth + "variants \"my v\" {\n  from s.audio -> block\n}\n\n" + Reader.Replace("v.pick", "\"my v\".pick", StringComparison.Ordinal) },
        { "a variants block in a comment", "/* later\nvariants v {\n}\n*/\n" + Synth + Reader.Replace("v.pick", "s.audio", StringComparison.Ordinal) },
        { "internal port names", Synth + "volume g {\n  from s.out -> in\n  gain -3\n}\n" },
        { "a header with its class and number", "synth s stable@1.0 at 1 for 1 {\n  wave saw\n}\n\neq e {\n  from s.audio -> audio\n  low 3\n}\n" },
        { "a fail that is caught", Pass + "    try {\n      fail \"boom\"\n    } catch (e) {\n      emit audio\n    }\n" + EndPass + Uses },
        { "a component of the song", Pass + "    emit audio\n      |> eq(low=3dB)   # warm\n" + EndPass + Uses },
        { "a component with a branch", Pass + "    if hard {\n      emit audio |> compressor(ratio=4)\n    } else {\n      emit audio |> eq(low=3dB)\n    }\n" + EndPass + Uses },
        { "an error the song has", "midi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\neq e {\n  from nosuch.audio -> audio\n  low 3\n}\n" },
        { "strict", Synth + "eq e {\n  from s.audio -> audio\n  low 3\n}\n" },
    };

    [Theory]
    [MemberData(nameof(Forms))]
    public void Every_entry_point_gives_the_same_migration(string form, string body)
    {
        string strict = form == "strict" ? "  strict on" : string.Empty;
        for (int from = 1; from < AmpleVersions.Current; from++) Same($"composition \"x\" {{ ample {from}  tempo 100  master-seed 1{strict} }}\n\n{body}");
        if (strict.Length == 0) Same("project \"x\" { tempo 100  master-seed 1 }\n\n" + body);
    }

    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";

    [Theory]
    [InlineData("variants v {\n  count 3\n}\n\n", "AMP2004")]                       // nothing feeds the block: the link has no place to go
    [InlineData("variants v {\n  count 3; from s.audio -> block\n}\n\n", "AMP2004")]
    [InlineData("variants v {\n  count 3; from nosuch.audio -> block\n}\n\n", "named \"v\"")]   // the old song has an AMP2004 too, about another block
    public void A_link_that_a_migration_would_leave_without_its_block_is_refused_everywhere(string variants, string because) =>
        Refused(Head3 + Synth + variants + Reader, because);

    [Fact]
    public void A_caught_fail_whose_code_is_read_is_refused_everywhere() =>
        Refused(Head3 + Pass + "    try {\n      fail \"boom\"\n    } catch (e) {\n      warn e.code\n    }\n    emit audio\n" + EndPass + Uses, "reads e.code");

    [Fact]
    public void A_component_of_the_song_keeps_its_old_reading_in_its_process()
    {
        string old = Head3 + Pass + "    emit audio |> eq(low=3dB)\n" + EndPass + Uses;
        Assert.Contains($"eq(low=3dB, takes=\"{AmpleVersions.FloatInputLegacy}\")", AmpleMigration.Plan(old, Corpus.Spec).Text, StringComparison.Ordinal);
    }

    // the clip a Notes component makes has no place for the old word: a step whose reading changed is refused, a component without one migrates
    [Theory]
    [InlineData("emit 1:0:4:60:100;tie=1 2:0:4:60:100;tie=1", false)]
    [InlineData("emit \"1:0:4:60:100;tie=1 2:0:4:60:100;tie=1\" |> repeat(2)", true)]
    public void A_notes_component_of_the_song_that_would_read_otherwise_is_refused(string emit, bool refused)
    {
        string old = Head3 + "component demo.x.held version 1.0.0 current {\n  output notes: Notes\n  process {\n    " + emit + "\n  }\n}\n"
            + "demo.x.held held at 1 for 4 {\n}\nsynth s at 1 for 4 {\n  from held.notes -> notes\n}\n";
        if (refused) Refused(old, "a component of this song");
        else Same(old);
    }

    [Fact]
    public void A_component_file_keeps_the_take_rule_of_an_effect_and_only_the_migration_writes_that_word()
    {
        string file = "ample 3\n\n" + Pass + "    emit audio |> eq(low=3dB)\n" + EndPass;
        string migrated = ComponentFileMigration.Plan(file, Corpus.Spec).Text;
        Assert.Contains($"takes=\"{AmpleVersions.FloatInputLegacy}\"", migrated, StringComparison.Ordinal);
        foreach (string other in new[] { "eq(low=3dB, takes=16)", $"reverb(takes=\"{AmpleVersions.FloatInputLegacy}\")" })
        {
            Assert.Contains("AMP2235", Errors(Parse(Head3 + Pass + "    emit audio |> " + other + "\n" + EndPass + Uses)));
        }
    }

    [Fact]
    public void A_comment_after_the_composition_line_stays() =>
        Assert.StartsWith("composition \"x\" { ample 4  takes 16  tempo 100  master-seed 1 }   # the song\n",
            AmpleMigration.Plan("composition \"x\" { ample 2  tempo 100  master-seed 1 }   # the song\n", Corpus.Spec).Text, StringComparison.Ordinal);

    [Theory]
    [InlineData("composition \"x\" { ample 999  tempo 100  master-seed 1 }\n", "AMPLE 999")]
    [InlineData("composition \"x\" { }\n", "version cannot be written")]
    public void A_version_that_cannot_be_moved_is_refused_everywhere(string song, string because) => Refused(song, because);

    // a conversion alone is no other reading: the problems do not say that blocks read differently
    [Fact]
    public void A_song_that_is_only_converted_gets_no_note_about_its_blocks() =>
        Assert.DoesNotContain(Parse(Head3 + "synth s at 1 for 1 {\n  wave saw\n}\n\nvolume g {\n  from s.out -> in\n  gain -3\n}\n").Diagnostics, d => d.Code == "AMP1150");

    // the seed of a block is made from its name: the rename that ample 2 asks for would change what it draws
    [Theory]
    [InlineData("drums default at 1 for 1 {\n  kit 808\n}\n")]
    [InlineData("midi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\nmidi-humanize default {\n  from c.notes -> notes\n}\n")]
    public void A_block_named_default_that_draws_from_its_name_is_not_renamed_without_a_word(string body) => Refused(Head1 + body, "named default");

    // the door of the migration: its rename of a block called default follows a value that reads it
    [Fact]
    public void A_block_named_default_is_renamed_in_a_value_that_reads_it()
    {
        const string body = "midi-clip default at 1 for 1 {\n  notes 1:0:1:60:100\n}\nmidi-clip echo at 1 for 1 {\n  notes default.notes |> transpose(+7)\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(Head1 + body, Corpus.Spec);
        Assert.Contains(" default-1 ", plan.Text, StringComparison.Ordinal);
        Assert.Contains("notes default-1.notes |> transpose(+7)", plan.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("midi-clip default at 1 for 1 {\n  notes 1:0:1:60:100\n}\nsynth s at 1 for 1 {\n  from default.notes -> notes\n}\n")]
    [InlineData("drums default at 1 for 1 {\n  kit 808\n  seed 5\n}\n")]
    public void A_block_named_default_that_draws_nothing_from_its_name_is_renamed_everywhere(string body)
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Head1 + body, Corpus.Spec);
        Assert.Contains(" default-1 ", plan.Text, StringComparison.Ordinal);
        Assert.Equal(plan.Text, Applied(Head1 + body, AmpleMigration.CheckFix(Head1 + body, Corpus.Spec).Fix!));
    }

    [Theory]
    [InlineData("composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\neq e {\n  low 3\n}\n")]
    [InlineData("composition \"x\" { ample 4  tempo 100  master-seed 1 }\n")]   // returns early
    [InlineData("no song")]
    public void The_check_leaves_the_options_of_the_caller_as_they_are(string text)
    {
        int preflights = 0;
        ParseOptions options = new()
        {
            Preflight = (_, _) => { preflights++; return []; },
            ExtraDiagnostics = [new Diagnostic("AMP2004", Severity.Error, 1, 1, 2, "of the host", string.Empty, null, null)],
            NoteFlowCache = new NoteFlowCache(),
        };
        Dictionary<string, object?> before = Values(options);
        _ = AmpleMigration.CheckFix(text, Corpus.Spec, options);
        Assert.Equal(before, Values(options));
        Assert.Equal(0, preflights);   // a check of the host on one parse is no part of how the song reads
        using CancellationTokenSource stop = new();
        stop.Cancel();
        options.Cancel = stop.Token;
        before = Values(options);
        Assert.Throws<OperationCanceledException>(() => AmpleMigration.CheckFix(text, Corpus.Spec, options));
        Assert.Equal(before, Values(options));
    }

    private static Dictionary<string, object?> Values(ParseOptions options) => typeof(ParseOptions).GetProperties().Where(p => p.GetMethod is { IsStatic: false })
        .ToDictionary(p => p.Name, p => p.GetValue(options), StringComparer.Ordinal);

    [Fact]
    public void Probe_a_song_for_a_future_version_is_not_moved_down_by_migrate()
    {
        string future = $"composition \"x\" {{ ample {AmpleVersions.Current + 1}  tempo 100  master-seed 1 }}" + "\n\ndrums d at 1 for 1 {\n  pattern \"kick:x7..\"\n}\n";
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(future, Corpus.Spec));
    }

    [Fact]
    public void Probe_a_song_that_is_current_is_left_as_it_is()
    {
        string two = $"composition \"x\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}" + "\n\ndrums d at 1 for 1 {\n  pattern \"kick:x7..\"\n}\n";
        Assert.False(AmpleMigration.Plan(two, Corpus.Spec).Changed);
    }

    [Theory]
    [InlineData("drums d at 1 for 1 {\n  pattern \"kick:x7..x...\"   # x7: two steps\n}\n")]
    [InlineData("drums d at 1 for 1 {\r\n  pattern \"kick:x7..x...\"\r\n}\r\n")]
    [InlineData("drums d at 1 for 1 {\n  pattern \"kick:x7..x...\"; kit 808\n}\n")]
    [InlineData("drums d at 1 for 1 {\r\n  pattern \"kick:x7..x...\"; kit 808   # one line\r\n}\r\n")]
    [InlineData("arpeggiator a at 1 for 1 {\r\n  sync 1/12   # another name of rate\r\n}\r\n")]
    [InlineData("drums d at 1 for 1 {\n  pattern \"kick:x7..x...\"\n}")]
    [InlineData("drums d at 1 for 1 {\n  pattern \"kick:x7..x...@l-3,p-20 snare:....x7..\"\n}\n")]
    [InlineData("drums d at 1 for 1 {\n  patterns \"A = kick:x7..x... / B = kick:o3o3o3o3\"\n  song \"A B\"\n}\n")]
    [InlineData("drums \"Grüne Trommel\" at 1 for 1 {\n  pattern \"kick:x7..x...\"\n}\n")]
    [InlineData("drums d at 1 for 1 {\n\n  # the old grid\n  pattern \"kick:X9X9\"\n}\n")]
    [InlineData("fade f at 1 for 1 {\n  shape linear   # was linear\n}\n")]
    [InlineData("fade f at 1 for 1 {\n  shape \"linear\"\n}\n")]
    [InlineData("filter f at 1 for 1 {\n  type peak\n}\n")]
    [InlineData("filter f at 1 for 1 {\n  lfo_sync 1/64\n}\n")]
    [InlineData("arpeggiator a at 1 for 1 {\n  sync 1/12\n}\n")]
    [InlineData("chorus c at 1 for 1 {\n  rate 0.01\n}\n")]
    [InlineData("chorus c at 1 for 1 {\n  rate 400\n}\n")]
    [InlineData("compressor c at 1 for 1 {\n  ratio 400\n}\n")]
    [InlineData("sampler s at 1 for 1 {\n  file \"a.wav\"\n}\n")]
    [InlineData("drums d at 1 for 1 { pattern \"kick:x7..x...\" }\n")]
    [InlineData("drums pattern at 1 for 1 { pattern \"kick:x7..x...\" }\n")]
    [InlineData("autotune a at 1 for 1 {\n  vibrato 50\n}\n")]
    [InlineData("tremolo t at 1 for 1 {\n  sync 3/8\n}\n")]
    [InlineData("curve c at 1 for 1 {\n  unit oct\n}\n")]
    [InlineData("midi-clip m at 1 for 1 { melody c4:1/8 d4 }\n")]
    [InlineData("midi-clip m at 1 for 2 {\n  melody c4:1/8 d4\n}\nsynth s at 1 for 2 {\n  from m.notes -> notes\n}\n")]
    public void A_migration_writes_a_song_that_reads_as_the_old_one(string body) => Same(Head1 + body);

    [Fact]
    public void Probe_a_future_version_is_not_offered_the_current_one_as_a_fix()
    {
        Diagnostic unknown = Assert.Single(Parse($"composition \"x\" {{ ample {AmpleVersions.Current + 1}  tempo 100  master-seed 1 }}\n").Diagnostics, d => d.Code == "AMP1119");
        Assert.Null(unknown.Fix);
        Diagnostic zero = Assert.Single(Parse("composition \"x\" { ample 0  tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code == "AMP1119");
        Assert.Equal($"Use {AmpleVersions.Current}", zero.Fix!.Label);
    }

    [Theory]
    [InlineData("type peak")]
    [InlineData("slope 6")]
    public void Probe_an_ample_1_filter_without_model_that_0_1_32_read_has_no_error_and_ample_2_keeps_it(string line)
    {
        string body = "filter f at 1 for 1 {\n  " + line + "\n}\n";
        Assert.DoesNotContain(Parse(Head1 + body).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(Parse(Head1.Replace("ample 1", "ample 2", StringComparison.Ordinal) + body).Diagnostics, d => d.Code == "AMP2106");
        Same(Head1 + body);
    }

    // an arpeggiator: notes that come through a block other than a clip may cross a bar line (SongFacts.MayTie)
    private const string Arpeggio = "midi-clip k at 1 for 4 {\n  chords Am F\n}\narpeggiator m {\n  from k.notes -> notes\n}\n";

    // a synth, piano or sampler on one line (from AMPLE 0.5) gets the same words from the migration as the one over several lines, and the lines are written for it only then
    [Theory]
    [InlineData("ample 1", "synth lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("ample 1", "synth lead { from m.notes -> notes }")]
    [InlineData("ample 1", "synth lead at 1 for 4 { from m.notes -> notes; wave saw }")]
    [InlineData("ample 1", "piano lead at 1 for 4 { from m.notes -> notes }   # one line")]
    [InlineData("ample 1", "sampler lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("", "synth lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("ample 3", "volume lead { gain -3 dB }")]
    public void A_block_on_one_line_migrates_as_the_block_over_several_lines(string version, string block)
    {
        string head = $"composition \"x\" {{ {version}  tempo 100  master-seed 1 }}\n\n".Replace("{   ", "{ ", StringComparison.Ordinal);
        string one = head + Arpeggio + block + "\n", several = SpreadText.Of(one)!.Text;
        SongMigrationPlan plan = AmpleMigration.Plan(one, Corpus.Spec);
        string wanted = AmpleMigration.Plan(several, Corpus.Spec).Text;
        Assert.Equal(wanted, SpreadText.Of(plan.Text)?.Text ?? plan.Text);
        Assert.Equal(version == "ample 3", plan.Text.Contains(block, StringComparison.Ordinal));
        Assert.Equal(plan.Text, AmpleMigration.Plan(one.Replace("\n", "\r\n", StringComparison.Ordinal), Corpus.Spec).Text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    // a line with text after its brace that does not close is no block in any version; the migration keeps the line and its error
    [Fact]
    public void A_header_with_text_after_its_brace_stays_an_error_and_migrates_as_it_is()
    {
        const string Block = "synth lead at 1 for 4 { from m.notes -> notes";
        string text = Head1 + Arpeggio + Block + "\n  wave saw\n}\n";
        AmpleDocument doc = Parse(text);
        Assert.Contains("AMP1100", Errors(doc));
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        Assert.Contains(Block, plan.Text, StringComparison.Ordinal);
        Assert.Empty(Errors(Parse(plan.Text)).Except(Errors(doc)));
    }

    // a block left open at the end of the song (AMP1101, no closing line) took the guard of a one-line block, and the migration refused the song
    [Theory]
    [InlineData("synth", "ample-legacy-v0.1.32")]
    [InlineData("piano", "restrike")]
    [InlineData("sampler", "restrike")]
    public void A_block_left_open_at_the_end_gets_its_tie_setting(string type, string word)
    {
        string text = Head1 + Arpeggio + "master master {\n  from lead.audio -> audio\n}\n" + type + " lead at 1 for 4 {\n  from m.notes -> notes\n";
        AmpleDocument doc = Parse(text);
        Assert.Contains("AMP1101", Errors(doc));
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        AmpleDocument after = Parse(plan.Text);
        // a branch where this instrument has no ties setting yet (synth and piano before the tie join of #2031) writes nothing
        if (Corpus.Spec.Templates[type].ParameterSpecs.ContainsKey("ties")) Assert.Contains(after.Blocks.Single(b => b.Name == "lead").Parameters, p => p.Name == "ties" && p.Value == word);
        else Assert.DoesNotContain(after.Blocks.Single(b => b.Name == "lead").Parameters, p => p.Name == "ties");
        Assert.Empty(Errors(after).Except(Errors(doc)));
    }

    // the word goes into each strum and humanize step that does not name it yet, also with no arguments and inside a nested expression; other steps and text stay
    [Theory]
    [InlineData("c.notes |> strum(0.5beat)", "c.notes |> strum(0.5beat, ties=restrike)")]
    [InlineData("c.notes |> humanize()", "c.notes |> humanize(ties=restrike)")]
    [InlineData("c.notes |> strum(0.5beat, ties=join)", "c.notes |> strum(0.5beat, ties=join)")]
    [InlineData("c.notes |> transpose(2) |> humanize(timing=10ms)", "c.notes |> transpose(2) |> humanize(timing=10ms, ties=restrike)")]
    [InlineData("c.notes |> strum(", "c.notes |> strum(")]
    public void A_step_argument_is_added_only_where_the_step_has_none(string text, string expected) =>
        Assert.Equal(expected, NotePipeline.WithStepArgument(text, ["strum", "humanize"], "ties", "restrike"));
}
