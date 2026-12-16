namespace Ample.Language.Tests;

public class Ample1WarningTests
{
    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private const string Plain = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ndrums d at 1 for 1 {\n  kit ample-circuit classic\n  pattern \"kick:x...x...\"\n}\n";

    [Fact]
    public void An_ample_1_song_always_gets_the_warning_with_two_fixes()
    {
        Diagnostic w = Assert.Single(Parse(Plain).Diagnostics, d => d.Code == "AMP1133");
        Assert.Equal(Severity.Warning, w.Severity);
        Assert.Contains("most likely not on purpose", w.Message, StringComparison.Ordinal);
        Assert.Equal($"Migrate to {AmpleVersions.Stated}", w.Fix!.Label);
        Fix quiet = Assert.Single(w.Alternatives!);
        Assert.Equal("# ample-ignore AMP1133\n", quiet.Text);
        Assert.Equal(1, quiet.Line);
    }

    [Fact]
    public void A_song_without_a_version_is_an_error_and_has_no_ignore_fix()
    {
        // owner 2026-12-14: the version is required, so the ignore comment is not offered (it cannot silence an error)
        Diagnostic e = Assert.Single(Parse("composition \"x\" { tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal(Severity.Error, e.Severity);
        Assert.DoesNotContain(e.Alternatives!, f => f.Text.Contains("ample-ignore", StringComparison.Ordinal));
        // an ignore comment written by hand (or kept from before) does not silence it either
        Assert.Contains(Parse("# ample-ignore AMP1118\ncomposition \"x\" { tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code == "AMP1118" && d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("ample 1  ", "AMP1133")]
    public void The_ignore_comment_above_the_composition_line_silences_it(string version, string code)
    {
        string line = $"composition \"x\" {{ {version}tempo 100  master-seed 1 }}\n";
        Assert.Contains(Parse(line).Diagnostics, d => d.Code == code);
        AmpleDocument quiet = Parse($"# ample-ignore {code}\n{line}");
        Assert.DoesNotContain(quiet.Diagnostics, d => d.Code == code);
        Assert.DoesNotContain(quiet.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Applying_the_silence_fix_removes_the_warning()
    {
        string text = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";
        string applied = "# ample-ignore AMP1133\n" + text;
        Assert.DoesNotContain(Parse(applied).Diagnostics, d => d.Code == "AMP1133");
    }

    [Fact]
    public void Strict_does_not_turn_the_ample_1_warning_into_an_error()
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 1  tempo 100  master-seed 1  strict on }\n");
        Assert.Equal(Severity.Warning, Assert.Single(doc.Diagnostics, d => d.Code == "AMP1133").Severity);
    }
}
