namespace Ample.Language.Tests;

/// <summary>
/// A composition line that only lacks tempo or master-seed (owner, 2026-12-09): one error on that line that names what is missing, a quick fix that adds the
/// value of the start line, no "Missing the composition line." (AMP1001), and the rest of the line (the ample version) is read.
/// </summary>
public sealed class CompositionLineMissingTests
{
    private static AmpleDocument Parse(string line) => Parser.Parse(line + "\nclick a at 1 for 1 {\n  per_beat 1\n}\n", Corpus.Spec);

    private static string Applied(string line, Fix fix)
    {
        Assert.Equal(1, fix.Line);
        Assert.Equal("replace", fix.Kind);
        return line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
    }

    [Theory]
    [InlineData("composition \"x\" { ample 2  tempo 120 }", "The composition line has no master-seed.", "composition \"x\" { ample 2  tempo 120  master-seed 424242 }")]
    [InlineData("composition \"x\" { ample 2  tempo 120}", "The composition line has no master-seed.", "composition \"x\" { ample 2  tempo 120  master-seed 424242 }")]
    [InlineData("composition \"x\" { ample 2  master-seed 7 }", "The composition line has no tempo.", "composition \"x\" { ample 2  master-seed 7  tempo 92 }")]
    [InlineData("composition \"x\" { ample 2 }", "The composition line has no tempo and no master-seed.", "composition \"x\" { ample 2  tempo 92  master-seed 424242 }")]
    public void A_missing_tempo_or_master_seed_is_one_error_with_a_fix_that_adds_it(string line, string message, string fixedLine)
    {
        AmpleDocument doc = Parse(line);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1003");
        Assert.Equal(message, error.Message);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.Equal(1, error.Line);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1001");
        Assert.Equal(2, doc.Project?.Ample);   // the rest of the line is read: the song is not taken for ample 1

        string repaired = Applied(line, error.Fix!);
        Assert.Equal(fixedLine, repaired);
        Assert.DoesNotContain(Parse(repaired).Diagnostics, d => d.Code is "AMP1003" or "AMP1001");
    }

    [Fact]
    public void The_written_tempo_is_kept_while_the_seed_is_missing()
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 2  tempo 120  meter 3/4 }");
        Assert.Equal(120, doc.Project!.Tempo);
        Assert.Equal(3.0, doc.Project.BeatsPerBar);
        Assert.Equal("Add master-seed 424242", Assert.Single(doc.Diagnostics, d => d.Code == "AMP1003").Fix!.Label);
    }

    [Theory]
    [InlineData("composition \"x\" { tempo 120  tempo 90  master-seed 7 }")]
    [InlineData("composition \"x\" { tempo 120  master-seed 7  swing 50 }")]
    [InlineData("composition \"x\" { tempo 120master-seed 7 }")]
    [InlineData("composition \"x\" { tempo 120  swing 50 }")]
    public void Any_other_fault_keeps_the_expected_form(string line)
    {
        Diagnostic error = Assert.Single(Parse(line).Diagnostics, d => d.Code == "AMP1003");
        Assert.StartsWith("Expected: composition", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("composition \"x\" { ample 2  tempo 120 }", new[] { "master-seed" })]
    [InlineData("composition \"x\" { ample 2 }", new[] { "tempo", "master-seed" })]
    [InlineData("composition \"x\" { tempo 120  master-seed 7 }", new string[0])]
    public void Missing_names_the_required_settings_in_order(string line, string[] expected)
    {
        Assert.Equal(expected, CompositionLine.Missing(line));
        Assert.Null(CompositionLine.Missing("composition \"x\" { tempo 120  swing 50 }"));
    }
}
