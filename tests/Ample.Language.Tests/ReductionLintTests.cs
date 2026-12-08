namespace Ample.Language.Tests;

/// <summary>L014: a wire from the reduction output of a compressor without sections has no value; the fix adds an empty section, which makes it a compressor 2.0.</summary>
public sealed class ReductionLintTests
{
    private static string Song(string compressorBody) =>
        "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "gm lead at 1 for 1 {\n  file pack:musescore-general\n  from tune.notes -> notes\n}\n\n"
        + "compressor squeeze {\n" + compressorBody + "  from lead.audio -> audio\n}\n\n"
        + "volume follow {\n  from lead.audio -> audio\n  from squeeze.reduction -> gain\n}\n\n"
        + "master out {\n  from follow.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Corpus.Spec);
    }

    [Fact]
    public void A_compressor_without_sections_warns_and_the_fix_adds_an_empty_section()
    {
        string text = Song("  ratio 4\n");
        Diagnostic warning = Assert.Single(Parse(text).Diagnostics, d => d.Code == "L014");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("no sections", warning.Message, StringComparison.Ordinal);
        Fix fix = warning.Fix ?? throw new InvalidOperationException("no fix");
        Assert.Equal("Add an empty curve section", fix.Label);
        string[] lines = text.Split('\n');
        lines[fix.Line - 1] = lines[fix.Line - 1][..(fix.Col - 1)] + fix.Text + lines[fix.Line - 1][(fix.EndCol - 1)..];
        AmpleDocument fixedDoc = Parse(string.Join('\n', lines));
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Code == "L014");
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(fixedDoc.Blocks.Single(b => b.Name == "squeeze").Sections);
    }

    [Fact]
    public void A_limiter_without_sections_warns_and_the_fix_adds_an_input_section()
    {
        string text = Song("  ceiling -3 dB\n").Replace("compressor squeeze", "limiter squeeze", StringComparison.Ordinal);
        Diagnostic warning = Assert.Single(Parse(text).Diagnostics, d => d.Code == "L014");
        Assert.Contains("limiter", warning.Message + warning.Hint, StringComparison.Ordinal);
        Fix fix = warning.Fix ?? throw new InvalidOperationException("no fix");
        Assert.Equal("Add an empty input section", fix.Label);
        string[] lines = text.Split('\n');
        lines[fix.Line - 1] = lines[fix.Line - 1][..(fix.Col - 1)] + fix.Text + lines[fix.Line - 1][(fix.EndCol - 1)..];
        AmpleDocument fixedDoc = Parse(string.Join('\n', lines));
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Code == "L014");
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_gate_without_sections_warns_and_the_fix_adds_a_curve_section()
    {
        string text = Song("  threshold -30 dB\n").Replace("compressor squeeze", "gate squeeze", StringComparison.Ordinal);
        Diagnostic warning = Assert.Single(Parse(text).Diagnostics, d => d.Code == "L014");
        Assert.Contains("gate", warning.Message + warning.Hint, StringComparison.Ordinal);
        Fix fix = warning.Fix ?? throw new InvalidOperationException("no fix");
        Assert.Equal("Add an empty curve section", fix.Label);
        string[] lines = text.Split('\n');
        lines[fix.Line - 1] = lines[fix.Line - 1][..(fix.Col - 1)] + fix.Text + lines[fix.Line - 1][(fix.EndCol - 1)..];
        AmpleDocument fixedDoc = Parse(string.Join('\n', lines));
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Code == "L014");
        Assert.DoesNotContain(fixedDoc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_compressor_with_sections_or_without_the_wire_does_not_warn()
    {
        Assert.DoesNotContain(Parse(Song("  curve { type clean }\n")).Diagnostics, d => d.Code == "L014");
        Assert.DoesNotContain(Parse(Song("  ratio 4\n").Replace("  from squeeze.reduction -> gain\n", string.Empty, StringComparison.Ordinal)).Diagnostics, d => d.Code == "L014");
    }
}
