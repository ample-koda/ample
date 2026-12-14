namespace Ample.Language.Tests;

/// <summary>
/// Owner 2026-12-14: a component or module file must state its ample version on a line of its own, as a song does (AMP1118). The first fix writes
/// <c>ample 1</c>, the version such a file was read as until now; the second writes the current version.
/// </summary>
public sealed class FileVersionTests
{
    private const string Component = "component koda.t.twice version 1.0.0 current {\n  id \"t.twice\"\n  input Notes notes\n  output Notes notes\n  notes = notes\n}\n";

    private static AmpleDocument Check(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false, ComponentFile = true });

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        lines[fix.Line - 1] = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        return string.Join('\n', lines);
    }

    [Fact]
    public void A_component_file_without_a_version_is_an_error_whose_fixes_write_the_current_version_or_ample_1()
    {
        // as for a song (#2591): the current version first; ample 1, the reading until now, second
        Diagnostic e = Assert.Single(Check(Component).Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal(Severity.Error, e.Severity);
        Assert.Equal($"No ample version: write it on a line of its own ({AmpleVersions.Stated}).", e.Message);
        Assert.Equal($"Add {AmpleVersions.Stated}", e.Fix!.Label);
        Assert.Equal(AmpleVersions.Stated + "\n" + Component, Apply(Component, e.Fix));
        Fix keep = Assert.Single(e.Alternatives!);
        Assert.Equal("Add ample 1 (as it was read until now)", keep.Label);
        Assert.Equal(1, AmpleVersions.OfFile(Apply(Component, keep)));
        Assert.DoesNotContain(Check(Apply(Component, e.Fix)).Diagnostics, d => d.Code == "AMP1118");
        Assert.DoesNotContain(Check(Apply(Component, keep)).Diagnostics, d => d.Code == "AMP1118");
    }

    [Theory]
    [InlineData("ample 1\n")]
    [InlineData("ample 3\n")]
    public void A_component_file_with_a_version_line_is_not_flagged(string head)
    {
        Assert.DoesNotContain(Check(head + Component).Diagnostics, d => d.Code == "AMP1118");
    }

    [Fact]
    public void A_song_or_a_module_body_is_not_checked_as_a_component_file()
    {
        // only the checks of a component file on its own set ComponentFile; a song keeps its own rule (the composition line)
        Assert.DoesNotContain(Parser.Parse(Component, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, d => d.Code == "AMP1118");
    }

    [Fact]
    public void A_module_file_without_a_version_has_the_problem_and_one_with_it_does_not()
    {
        const string module = "module m version 1.0\noutput audio d.audio\ndrums d {\n}\n";
        Assert.Contains(ModuleDefinition.Parse(module).Problems, p => p.StartsWith("No ample version", StringComparison.Ordinal));
        Assert.DoesNotContain(ModuleDefinition.Parse("ample 1\n" + module).Problems, p => p.StartsWith("No ample version", StringComparison.Ordinal));
        Assert.Equal(2, ModuleDefinition.Parse("ample 2\n" + module).Ample);
    }
}
