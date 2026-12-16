namespace Ample.Language.Tests;

/// <summary>
/// The check of a migration (ample migrate and the quick fix "Migrate to ample 2"): the migrated song reads as the build reads the old one, block for block,
/// or nothing is written. Quotes that only group words and a block or section renamed from default are no difference.
/// </summary>
public sealed class MigrationCheckTests
{
    private const string Head = "composition \"x\" { tempo 100  master-seed 1 }\n\n";

    private static bool Offered(string old) =>
        Parser.Parse(old, Corpus.Spec).Diagnostics
            .SelectMany(d => (d.Fix is null ? Array.Empty<Fix>() : [d.Fix]).Concat(d.Alternatives ?? []))
            .Any(f => f.Label == $"Migrate to {AmpleVersions.Stated} (sound stays)");

    [Fact]
    public void A_migration_that_would_add_a_block_is_refused()
    {
        // ample 1 reads nothing after the closing brace (AMP1140), ample 2 reads the block there
        string old = Head + "midi-clip m at 1 for 1 {\n  melody c4 d4\n} synth s at 1 for 1 {\n  from m.notes -> notes\n}\n";
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(old, Corpus.Spec));
        Assert.Contains("block \"s\"", e.Message, StringComparison.Ordinal);
        Assert.False(Offered(old));
    }

    [Fact]
    public void The_quick_fix_is_not_offered_when_the_migration_would_change_a_value()
    {
        // a block after the } of the one before on its line: ample 1 ignores it, ample 2 reads it
        string old = Head + "midi-clip m at 1 for 1 {\n  notes \"c4 d4\"\n} synth s at 1 for 1 {\n  from m\n}\n";
        Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(old, Corpus.Spec));
        Assert.False(Offered(old));
    }

    [Theory]
    [InlineData("drums d at 1 for 1 {\n  pattern \"kick:x7..x...\"\n}\n")]
    [InlineData("sampler s at 1 for 1 {\n  file \"a.wav\"\n}\n")]
    [InlineData("midi-clip default at 1 for 1 {\n  melody c4 d4\n}\n\nsynth s at 1 for 1 {\n  from default.notes -> notes\n}\n")]
    public void Quotes_and_a_renamed_default_are_no_difference(string body)
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Head + body, Corpus.Spec);
        Assert.Equal(AmpleVersions.Current, Parser.Parse(plan.Text, Corpus.Spec).Project!.Ample);
        Assert.True(Offered(Head + body));
    }
}
