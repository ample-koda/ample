namespace Ample.Language.Tests;

/// <summary>Humanize on the built-in beat-A and beat-B (DrumFeel, #2601): the word or the version decides, the step from ample 2 keeps the sound.</summary>
public sealed class DrumFeelTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";

    private static string Drums(string name, string lines) => $"drums {name} at 1 for 2 {{\n  pattern beat-A\n{lines}}}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string? Feel(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name).Parameters.SingleOrDefault(p => p.Name == "feel")?.Value;

    [Fact]
    public void An_ample_2_block_keeps_the_beats_on_the_step_and_an_ample_3_block_moves_them()
    {
        string body = Drums("d", "  kit ample-legacy-v0.1.32\n  humanize 40\n");
        AmpleDocument two = Parse(Head2 + body), three = Parse(Head3 + body);
        Assert.False(DrumFeel.Moves(two.Blocks.Single(b => b.Name == "d"), 2));
        Assert.True(DrumFeel.Moves(three.Blocks.Single(b => b.Name == "d"), 3));
        Assert.Equal(DrumFeel.Legacy, Feel(AmpleVersions.ForBuild(two), "d"));
        Assert.Null(Feel(AmpleVersions.ForBuild(three), "d"));
    }

    [Fact]
    public void Migrating_writes_the_legacy_word_only_where_humanize_moves_a_built_in_beat()
    {
        string text = Head2
            + Drums("legacy", "  kit ample-legacy-v0.1.32\n  humanize 40\n")
            + Drums("spelled", "  kit builtin\n  humanize 40 %\n")
            + Drums("circuit", "  humanize 40\n")
            + Drums("eight", "  kit 909\n  humanize 40\n")
            + Drums("folder", "  kit samples/kit\n  humanize 40\n")
            + Drums("tape", "  kit kit/tape\n  humanize 40\n")
            + Drums("still", "  kit ample-legacy-v0.1.32\n  humanize 0\n")
            + Drums("swung", "  kit ample-legacy-v0.1.32\n  swing 50\n")
            + Drums("said", "  kit ample-legacy-v0.1.32\n  humanize 40\n  feel all\n");
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(3, plan.To);
        Assert.Equal(DrumFeel.Legacy, Feel(after, "legacy"));
        Assert.Equal(DrumFeel.Legacy, Feel(after, "spelled"));
        Assert.Equal(DrumFeel.Legacy, Feel(after, "tape"));
        foreach (string n in (string[])["circuit", "eight", "folder", "still", "swung"]) Assert.Null(Feel(after, n));
        Assert.Equal("all", Feel(after, "said"));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void An_ample_1_block_without_kit_gets_the_old_kit_first_and_then_the_word()
    {
        string text = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + Drums("d", "  humanize 40\n");
        AmpleDocument after = Parse(AmpleMigration.Plan(text, Corpus.Spec).Text);
        Assert.Equal(DrumFeel.Legacy, Feel(after, "d"));
    }

    [Fact]
    public void A_wrong_feel_word_is_refused()
    {
        Assert.Contains(Parse(Head3 + Drums("d", "  kit ample-legacy-v0.1.32\n  feel some\n")).Diagnostics, d => d.Code == "AMP2104");
    }
}
