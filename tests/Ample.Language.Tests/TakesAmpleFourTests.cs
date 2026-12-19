namespace Ample.Language.Tests;

/// <summary>
/// Float takes in ample 3 (plan/float-ample4): nothing written is float everywhere, takes 16 is 16-bit, takes float ample-legacy-v0.2.2 is the four blocks of
/// ample 2; older versions keep what they had. The step 2 to 3 writes the old reading, so a migrated song reads as before.
/// </summary>
public class TakesAmpleFourTests
{
    private static AmpleDocument Parse(string line) => Parser.Parse(line + "\n", Corpus.Spec);

    private static string Song(int version, string takes) =>
        $"composition \"x\" {{ ample {version}  {takes}  tempo 100  master-seed 1 }}";

    [Theory]
    [InlineData(1, "", false, false)]
    [InlineData(2, "", false, false)]
    [InlineData(3, "", true, true)]
    [InlineData(1, "takes 16", false, false)]
    [InlineData(2, "takes 16", false, false)]
    [InlineData(3, "takes 16", false, false)]
    [InlineData(2, "takes float", true, false)]
    [InlineData(3, "takes float", true, true)]
    [InlineData(2, "takes float ample-legacy-v0.2.2", true, false)]
    [InlineData(3, "takes float ample-legacy-v0.2.2", true, false)]
    public void The_words_give_the_take_mode_per_version(int version, string takes, bool floatTakes, bool floatAll)
    {
        AmpleDocument doc = Parse(Song(version, takes));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(floatTakes, doc.Project!.FloatTakes);
        Assert.Equal(floatAll, doc.Project.FloatAll);
    }

    [Fact]
    public void A_song_that_says_no_version_is_ample_1_and_stays_16_bit()
    {
        AmpleDocument doc = Parse("composition \"x\" { tempo 100  master-seed 1 }");
        Assert.False(doc.Project!.FloatTakes);
        Assert.False(doc.Project.FloatAll);
    }

    [Theory]
    [InlineData(1, "takes float ample-legacy-v0.2.2", "AMP1143")]   // ample 1 has no float takes, with or without the word
    [InlineData(3, "takes float ample-legacy-v9", "AMP1155")]
    [InlineData(3, "takes float ample-legacy-v0.1.32", "AMP1155")]
    [InlineData(3, "takes 24", "AMP1142")]
    [InlineData(3, "takes 16 ample-legacy-v0.2.2", "AMP1142")]
    public void A_take_word_that_cannot_be_is_an_error_and_the_takes_are_16_bit(int version, string takes, string code)
    {
        AmpleDocument doc = Parse(Song(version, takes));
        Assert.Contains(doc.Diagnostics, d => d.Code == code && d.Severity == Severity.Error);
        Assert.False(doc.Project!.FloatTakes);
        Assert.False(doc.Project.FloatAll);
    }

    [Fact]
    public void The_formatter_keeps_the_legacy_word()
    {
        string formatted = Formatter.Format("composition \"x\" { tempo 100  master-seed 1  takes float ample-legacy-v0.2.2  ample 3 }\n", Corpus.Spec);
        Assert.StartsWith("composition \"x\" { ample 3  takes float ample-legacy-v0.2.2  tempo 100", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void Float_everywhere_starts_at_ample_3()
    {
        Assert.Equal(3, AmpleVersions.FloatAllFrom);
        Assert.True(AmpleVersions.Current >= AmpleVersions.FloatAllFrom);
    }

    [Theory]
    [InlineData("", "takes 16")]
    [InlineData("  takes 16", "takes 16")]
    [InlineData("  takes float", "takes float ample-legacy-v0.2.2")]
    public void The_step_from_2_to_3_writes_the_old_takes_and_no_plugins_line_without_plugin_blocks(string takes, string written)
    {
        string text = $"composition \"x\" {{ ample 2{takes}  tempo 100  master-seed 1 }}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step of ample 3 alone
        Assert.Equal(3, plan.To);
        Assert.Contains("ample 3", plan.Text, StringComparison.Ordinal);
        Assert.Contains(written, plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("plugins", plan.Text, StringComparison.Ordinal);   // no plugin block: nothing is written about plugins
        AmpleDocument before = Parse(text.TrimEnd('\n')), after = Parser.Parse(plan.Text, Corpus.Spec);
        Assert.Equal(before.Project!.FloatTakes, after.Project!.FloatTakes);
        Assert.Equal(before.Project.FloatAll, after.Project.FloatAll);
    }

    [Fact]
    public void A_song_with_a_plugin_block_that_writes_no_plugins_line_gets_plugins_off()
    {
        const string block = "plugin-instrument p at 1 for 1 {\n  plugin \"clap.example.synth\"\n}\n";
        string text = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n" + block;
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        Assert.Contains("plugins off", plan.Text, StringComparison.Ordinal);
        Assert.False(AmpleVersions.PluginsOn(Parser.Parse(plan.Text, Corpus.Spec)));
        Assert.False(AmpleVersions.PluginsOn(Parser.Parse(text, Corpus.Spec)));
    }

    [Fact]
    public void The_step_leaves_plugins_alone_when_the_song_writes_them()
    {
        string text = "composition \"x\" { ample 2  features { plugins on }  tempo 100  master-seed 1 }\n";
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        Assert.DoesNotContain("plugins off", plan.Text, StringComparison.Ordinal);
        Assert.True(AmpleVersions.PluginsOn(Parser.Parse(plan.Text, Corpus.Spec)));
    }

    [Fact]
    public void A_current_song_is_not_migrated_again()
    {
        string text = $"composition \"x\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}\n";
        Assert.False(AmpleMigration.Plan(text, Corpus.Spec).Changed);
    }
}
