namespace Ample.Language.Tests;

/// <summary>
/// Ample 4 (owner, 2026-12-19): the step from ample 3 keeps every sound by default with the words of v0.3.0, the author may take the new sound per block,
/// and the variants block is deleted.
/// </summary>
public sealed class AmpleFourMigrationTests
{
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";

    private const string Song3 = Head3
        + "synth s at 1 for 2 {\n  wave saw\n}\n\n"
        + "eq e {\n  from s.audio -> audio\n  low 3\n}\n\n"
        + "bass b at 1 for 2 {\n  set \"pack:free/vsco-2-ce/violin-pizzicato\"\n}\n\n"
        + "piano p at 1 for 2 {\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static BlockNode Block(string text, string name) => Parse(text).Blocks.Single(b => b.Name == name);

    private static string? Param(BlockNode b, string name) => b.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');

    [Fact]
    public void The_current_version_is_ample_4()
    {
        Assert.Equal(4, AmpleVersions.Current);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.FloatByTypeFrom);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.PizzicatoOctaveFrom);
    }

    [Fact]
    public void Migrating_an_ample_3_song_keeps_every_sound_with_the_words_of_v030()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song3, Corpus.Spec);
        Assert.Equal(3, plan.From);
        Assert.Equal(4, plan.To);
        Assert.Equal(AmpleVersions.FloatInputLegacy, Param(Block(plan.Text, "e"), "takes"));
        Assert.Equal(SetTuning.Legacy030, Param(Block(plan.Text, "b"), "tuning"));
        Assert.Null(Param(Block(plan.Text, "p"), "tuning"));   // the built-in piano plays no measured set
        Assert.Null(Param(Block(plan.Text, "s"), "takes"));    // a synth's take rule did not change
        Assert.Equal(4, Parse(plan.Text).Project!.Ample);
        Assert.DoesNotContain(Parse(plan.Text).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["b", "e"], plan.Choices.Select(c => c.Block).Order(StringComparer.Ordinal));
        Assert.All(plan.Choices, c => Assert.False(c.NewSound));
        Assert.All(plan.Choices, c => Assert.True(c.Step.Choice));
    }

    [Fact]
    public void The_author_takes_the_new_sound_of_one_block_and_the_others_keep_theirs()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song3, Corpus.Spec, newSound: b => b.Name == "b");
        Assert.Null(Param(Block(plan.Text, "b"), "tuning"));
        Assert.Equal(AmpleVersions.FloatInputLegacy, Param(Block(plan.Text, "e"), "takes"));
        Assert.True(plan.Choices.Single(c => c.Block == "b").NewSound);
        Assert.False(plan.Choices.Single(c => c.Block == "e").NewSound);
    }

    [Fact]
    public void Taking_the_new_sound_everywhere_writes_no_old_word()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song3, Corpus.Spec, newSound: _ => true);
        Assert.DoesNotContain(SetTuning.Legacy030, plan.Text, StringComparison.Ordinal);
        Assert.All(plan.Choices, c => Assert.True(c.NewSound));
    }

    [Fact]
    public void A_block_with_its_own_word_is_no_choice()
    {
        string song = Head3 + "eq e {\n  takes 16\n  low 3\n}\n\nbass b at 1 for 2 {\n  set \"pack:free/vsco-2-ce/violin-pizzicato\"\n  tuning exact\n}\n";
        Assert.Empty(AmpleMigration.Plan(song, Corpus.Spec).Choices);
    }

    [Fact]
    public void A_sectioned_effect_was_float_by_type_already_and_gets_no_word()
    {
        BlockNode sectioned = new() { Type = "width", Name = "w", Sections = [new SectionNode { Kind = "stage" }] };
        Assert.Same(sectioned, AmpleVersions.UpgradeBlock(sectioned, 3));
    }

    [Fact]
    public void An_ample_2_song_with_pizzicato_gets_the_word_of_ample_3()
    {
        string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nbass b at 1 for 2 {\n  set \"pack:free/vsco-2-ce/violin-pizzicato\"\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Equal(SetTuning.Legacy030, Param(Block(plan.Text, "b"), "tuning"));   // ample 2 and 3 read its names alike
    }

    [Fact]
    public void An_ample_2_song_with_growlybass_keeps_the_word_of_ample_2_only()
    {
        string song = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nbass b at 1 for 2 {\n  set \"pack:free/growlybass/sustain\"\n}\n";
        string text = AmpleMigration.Plan(song, Corpus.Spec).Text;
        Assert.Equal(SetTuning.Legacy, Param(Block(text, "b"), "tuning"));
        Assert.Single(text.Split('\n'), l => l.Trim().StartsWith("tuning", StringComparison.Ordinal));
    }

    [Fact]
    public void The_build_carries_an_ample_3_song_with_the_old_words()
    {
        AmpleDocument carried = AmpleVersions.ForBuild(Parse(Song3));
        Assert.Equal(AmpleVersions.FloatInputLegacy, Param(carried.Blocks.Single(b => b.Name == "e"), "takes"));
        Assert.Equal(SetTuning.Legacy030, Param(carried.Blocks.Single(b => b.Name == "b"), "tuning"));
    }

    [Theory]
    [InlineData("ample-legacy-v0.3.0", 4, 3)]
    [InlineData("\"ample-legacy-v0.3.0\" # keep", 4, 3)]
    [InlineData("AMPLE-LEGACY-V0.3.0", 5, 3)]
    [InlineData("ample-legacy-v0.3.0", 2, 2)]
    [InlineData("float", 4, 4)]
    [InlineData(null, 4, 4)]
    public void The_block_word_sets_the_version_of_the_take_rule(string? takes, int song, int rule) =>
        Assert.Equal(rule, AmpleVersions.FloatRuleVersion(takes, song));

    [Fact]
    public void The_word_is_a_take_rule_of_the_changed_effects_only()
    {
        string head = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";
        AmpleDocument good = Parse(head + "eq e {\n  takes ample-legacy-v0.3.0\n  low 3\n}\n");
        Assert.DoesNotContain(good.Diagnostics, d => d.Code == "AMP1154");
        AmpleDocument bad = Parse(head + "synth s at 1 for 1 {\n  takes ample-legacy-v0.3.0\n  wave saw\n}\n");
        Assert.Contains(bad.Diagnostics, d => d.Code == "AMP1154" && d.Severity == Severity.Error);
    }

    [Fact]
    public void A_variants_block_is_an_error_in_ample_4_and_a_warning_in_ample_3()
    {
        const string Body = "synth s at 1 for 1 {\n  wave saw\n}\n\nvariants v {\n  count 3\n  from s.audio -> block\n}\n";
        Assert.Contains(Parse(Head3 + Body).Diagnostics, d => d.Code == "AMP2117" && d.Severity == Severity.Warning);
        AmpleDocument four = Parse("composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n" + Body);
        Assert.Contains(four.Diagnostics, d => d.Code == "AMP2118" && d.Severity == Severity.Error);
        Assert.DoesNotContain(four.Diagnostics, d => d.Code == "AMP2117");
    }

    [Fact]
    public void Migrating_to_ample_4_deletes_the_variants_block_and_links_past_it()
    {
        string song = Head3 + "synth s at 1 for 1 {\n  wave saw\n}\n\nvariants v {\n  count 3\n  from s.audio -> block\n}\n\n"
            + "volume g {\n  from v.pick -> audio\n  gain -3\n}\n";
        string text = AmpleMigration.Plan(song, Corpus.Spec).Text;
        Assert.DoesNotContain("variants", text, StringComparison.Ordinal);
        Assert.Contains("from s.audio -> audio", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Every_step_from_ample_3_on_is_a_sound_choice()
    {
        Assert.All(AmpleVersions.Steps.Where(s => s.From >= 3), s => Assert.True(s.Choice, s.Title));
        Assert.All(AmpleVersions.Steps.Where(s => s.From < 3), s => Assert.False(s.Choice, s.Title));
    }
}
