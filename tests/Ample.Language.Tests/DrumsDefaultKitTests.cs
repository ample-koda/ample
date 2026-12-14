namespace Ample.Language.Tests;

/// <summary>A drums block without kit gets a suggestion with two fixes that write the kit line (AMP1127).</summary>
public sealed class DrumsDefaultKitTests
{
    private const string Head = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Song = Head + "drums d at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        lines[fix.Line - 1] = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        return string.Join('\n', lines);
    }

    [Fact]
    public void A_drums_block_without_kit_gets_an_info_with_two_fixes()
    {
        Diagnostic d = Assert.Single(Parse(Song).Diagnostics, x => x.Code == "AMP1127");
        Assert.Equal(Severity.Info, d.Severity);
        Assert.Equal("Default kit: ample-circuit. AMPLE 0.1.32 and ample 1 songs play kit ample-legacy-v0.1.32 when they name no kit.", d.Message);
        Assert.Equal("Write kit ample-circuit", d.Fix!.Label);
        Assert.Equal("Write kit ample-legacy-v0.1.32", Assert.Single(d.Alternatives!).Label);
    }

    [Theory]
    [InlineData(false, "ample-circuit")]
    [InlineData(true, "ample-legacy-v0.1.32")]
    public void Each_fix_writes_its_kit_and_the_suggestion_goes_away(bool alternative, string kit)
    {
        Diagnostic d = Assert.Single(Parse(Song).Diagnostics, x => x.Code == "AMP1127");
        string fixedText = Apply(Song, alternative ? d.Alternatives![0] : d.Fix!);
        Assert.Contains("  kit " + kit + "\n  pattern kick", fixedText);
        AmpleDocument again = Parse(fixedText);
        Assert.DoesNotContain(again.Diagnostics, x => x.Code == "AMP1127");
        Assert.Equal(kit, again.Blocks.Single(b => b.Name == "d").Parameters.Single(p => p.Name == "kit").Value);
    }

    [Fact]
    public void An_ample_1_song_plays_the_old_kit_and_its_migration_writes_it()
    {
        // ample 1 played the sound of 0.1.32 when no kit was named; no suggestion, the migration (AMP1133) writes the kit line
        string old = Song.Replace("{ ample 2  ", "{ ample 1  ", StringComparison.Ordinal);
        AmpleDocument doc = Parse(old);
        Assert.DoesNotContain(doc.Diagnostics, x => x.Code == "AMP1127");
        Assert.Contains(doc.Diagnostics, x => x.Code == "AMP1133");
        Parameter kit = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "d").Parameters.Single(p => p.Name == "kit");
        Assert.Equal("ample-legacy-v0.1.32", kit.Value);
        string migrated = AmpleMigration.Plan(old, Corpus.Spec, to: 2).Text;
        Assert.Equal(Song.Replace("{\n  pattern", "{\n  kit ample-legacy-v0.1.32\n  pattern", StringComparison.Ordinal), migrated);
        Assert.DoesNotContain(Parse(migrated).Diagnostics, x => x.Code is "AMP1127" or "AMP1133");
    }

    [Theory]
    [InlineData("  kit 808\n")]
    [InlineData("  set samples/x\n")]
    public void A_block_that_names_a_kit_or_a_set_has_no_suggestion(string line)
    {
        Assert.DoesNotContain(Parse(Head + "drums d at 1 for 4 {\n" + line + "  pattern kick:x...\n}\n").Diagnostics, x => x.Code == "AMP1127");
    }
}

/// <summary>The completion of a kit value lists the built-in kits first, each with its one-line description; the hover of kit names them.</summary>
public sealed class DrumKitCompletionTests
{
    private static IReadOnlyList<CompletionItem> Complete(string linePrefix)
    {
        string song = "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\ndrums d at 1 for 1 {\n" + linePrefix;
        AmpleDocument doc = Parser.Parse(song + "\n}\n", Corpus.Spec);
        string[] lines = song.Split('\n');
        return Queries.CompletionAt(doc, Corpus.Spec, lines.Length, lines[^1].Length + 1);
    }

    [Fact]
    public void A_kit_value_lists_the_built_in_kits_with_a_description()
    {
        IReadOnlyList<CompletionItem> items = Complete("  kit ");
        Assert.Equal(DrumKitCatalog.All.Select(k => k.Name), items.Take(DrumKitCatalog.All.Count).Select(i => i.Label));
        Assert.All(items.Take(DrumKitCatalog.All.Count), i => Assert.False(string.IsNullOrWhiteSpace(i.Detail)));
        Assert.Equal(["ample-circuit", "ample-legacy-v0.1.32"], Complete("  kit ample-").Take(2).Select(i => i.Label));
    }

    [Fact]
    public void The_hover_of_kit_names_the_kits()
    {
        Assert.Contains("ample-legacy-v0.1.32", Corpus.Spec.Templates["drums"].ParameterSpecs["kit"].Documentation);
        Assert.Contains("pack:big-rusty", Corpus.Spec.Templates["drums"].ParameterSpecs["kit"].Documentation);
    }
}
