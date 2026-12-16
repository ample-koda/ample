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
        // the editor offers the fix only where the song reads differently (AMP1133); the fix itself must exist for every song
        Assert.NotNull(AmpleMigration.MigrateFix(lf.Split('\n'), before.Project!, before.Blocks, Corpus.Spec, before));
        Assert.Equal(AmpleVersions.Current, after.Project!.Ample);
        Assert.Empty(Errors(after).Except(Errors(before)));
        Dictionary<string, Dictionary<string, string>> want = Read(AmpleVersions.ForBuild(before)), got = Read(after);
        Assert.Equal(want.Keys.Order(), got.Keys.Order());
        foreach ((string block, Dictionary<string, string> ps) in want) Assert.Equal(ps.OrderBy(k => k.Key), got[block].OrderBy(k => k.Key));
    }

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

    // review of #2024 with #2031: a header must end with "{" in 0.1.32 and in every version since (AMP1100, checked with the 0.1.32 release),
    // so a synth, piano or sampler written on one line is no block and gets no notes; the migration keeps the line and its error as they are
    [Theory]
    [InlineData("ample 1", "synth lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("ample 1", "synth lead { from m.notes -> notes }")]
    [InlineData("ample 1", "synth lead at 1 for 4 { from m.notes -> notes; wave saw }")]
    [InlineData("ample 1", "piano lead at 1 for 4 { from m.notes -> notes }   # one line")]
    [InlineData("ample 1", "sampler lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("ample 1", "synth lead at 1 for 4 { from m.notes -> notes\n  wave saw\n}")]
    [InlineData("ample 2", "synth lead at 1 for 4 { from m.notes -> notes }")]
    [InlineData("", "synth lead at 1 for 4 { from m.notes -> notes }")]
    public void A_block_written_on_one_line_is_no_block_in_any_version_and_migrates_as_it_is(string version, string block)
    {
        string head = $"composition \"x\" {{ {version}  tempo 100  master-seed 1 }}\n\n".Replace("{   ", "{ ", StringComparison.Ordinal);
        foreach (string text in new[] { head + Arpeggio + block + "\n", (head + Arpeggio + block + "\n").Replace("\n", "\r\n", StringComparison.Ordinal) })
        {
            AmpleDocument doc = Parse(text.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.DoesNotContain(doc.Blocks, b => b.Name == "lead");
            Assert.Contains("AMP1100", Errors(doc));
            if (version == "ample 2") continue;
            SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
            Assert.Contains(block.Split('\n')[0], plan.Text, StringComparison.Ordinal);
            Assert.Empty(Errors(Parse(plan.Text.Replace("\r\n", "\n", StringComparison.Ordinal))).Except(Errors(doc)));
        }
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
