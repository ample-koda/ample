namespace Ample.Language.Tests;

/// <summary>The tuning of the physical block (PhysicalTuning): the word or the version decides, and the step from ample 2 keeps the sound of old songs.</summary>
public sealed class PhysicalTuningTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";
    private const string Clip = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:60:100\n}\n\n";

    private static string Physical(string name, string lines) => $"physical {name} at 1 for 1 {{\n{lines}  from n.notes -> notes\n}}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static BlockNode Block(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name);

    private static string? Tuning(AmpleDocument doc, string name) => Block(doc, name).Parameters.SingleOrDefault(p => p.Name == "tuning")?.Value;

    [Theory]
    [InlineData(null, 1, false)]
    [InlineData(null, 2, false)]
    [InlineData(null, 3, true)]
    [InlineData("exact", 2, true)]
    [InlineData("\"exact\"", 1, true)]
    [InlineData("ample-legacy-v0.2.2", 3, false)]
    [InlineData("ample-legacy-v0.2.2  # the old sound", 3, false)]
    [InlineData("\"ample-legacy-v0.2.2\"", 3, false)]
    [InlineData("exact\t# e", 2, true)]
    public void The_tuning_of_a_physical_block_follows_its_line_else_its_version(string? written, int version, bool exact) =>
        Assert.Equal(exact, PhysicalTuning.IsExact(written, version));

    [Fact]
    public void An_ample_2_block_plays_the_legacy_lengths_and_an_ample_3_block_the_exact_ones()
    {
        string body = Clip + Physical("p", "  model plucked\n");
        AmpleDocument two = Parse(Head2 + body), three = Parse(Head3 + body);
        Assert.False(PhysicalTuning.IsExact(Block(two, "p"), AmpleVersions.Of(two)));
        Assert.True(PhysicalTuning.IsExact(Block(three, "p"), AmpleVersions.Of(three)));
        // carried for the build: the step writes the word, so the reading does not depend on the song line any more
        AmpleDocument built = AmpleVersions.ForBuild(two);
        Assert.Equal(PhysicalTuning.Legacy, Tuning(built, "p"));
        Assert.False(PhysicalTuning.IsExact(Block(built, "p"), AmpleVersions.Current));
    }

    [Fact]
    public void Migrating_an_ample_2_song_writes_the_legacy_word_into_the_models_it_changes_only_and_keeps_a_written_tuning()
    {
        string text = Head2 + Clip
            + Physical("pl", "  model plucked\n")
            + Physical("fl", "  model \"flute\"\n")
            + Physical("pf", "  model percflut\n")
            + Physical("cl", "  model clarinet\n")
            + Physical("none", string.Empty)
            + Physical("set", "  model sitar\n  tuning exact\n");
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3
        Assert.Equal(2, plan.From);
        Assert.Equal(3, plan.To);
        AmpleDocument after = Parse(plan.Text), before = Parse(text);
        Assert.Equal(PhysicalTuning.Legacy, Tuning(after, "pl"));
        Assert.Equal(PhysicalTuning.Legacy, Tuning(after, "fl"));
        Assert.Equal(PhysicalTuning.Legacy, Tuning(after, "pf"));
        Assert.Null(Tuning(after, "cl"));     // the tuning does not change a clarinet
        Assert.Null(Tuning(after, "none"));   // clarinet, the default model
        Assert.Equal("exact", Tuning(after, "set"));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        // the same sound: every block of a model the tuning changes reads the same tuning before and after
        foreach (string name in new[] { "pl", "fl", "pf", "set" })
        {
            Assert.Equal(PhysicalTuning.IsExact(Block(before, name), 2), PhysicalTuning.IsExact(Block(after, name), 3));
        }
    }

    [Fact]
    public void Every_model_the_tuning_changes_is_a_model_of_the_template()
    {
        IEnumerable<string> models = Corpus.Spec.Templates["physical"].ParameterSpecs["model"].Options!;
        Assert.All(PhysicalTuning.Models, m => Assert.Contains(m, models));
        Assert.Equal(PhysicalTuning.Exact, Corpus.Spec.Templates["physical"].Parameters["tuning"]);
    }

    [Fact]
    public void An_ample_2_song_with_a_plucked_string_gets_the_migration_note()
    {
        Diagnostic note = Assert.Single(Parse(Head2 + Clip + Physical("p", "  model plucked\n")).Diagnostics, d => d.Code == "AMP1150");
        Assert.Contains("tuning " + PhysicalTuning.Legacy, note.Fix!.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(Head2 + Clip + Physical("c", "  model clarinet\n")).Diagnostics, d => d.Code == "AMP1150");
    }
}
