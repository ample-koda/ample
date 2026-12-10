namespace Ample.Language.Tests;

/// <summary>AMP2266: the flat detector option of the compressor 1.x is gone; rms is mode nectar, another detector is compressor 2.0.</summary>
public sealed class CompressorDetectorGoneTests
{
    private static IReadOnlyList<Diagnostic> Check(string body) =>
        Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\ncompressor c {\n" + body + "}\n", Corpus.Spec).Diagnostics;

    [Fact]
    public void Detector_rms_with_reduction_db_and_a_knee_of_3_db_gets_the_fix_mode_nectar()
    {
        Diagnostic d = Assert.Single(Check("  threshold -18 dB\n  detector rms\n  reduction db\n  knee 3 dB\n"), x => x.Code == "AMP2266");
        Assert.NotNull(d.Fix);
        Assert.Equal("mode nectar", d.Fix!.Text);
        Assert.True(d.Fix.Risky);   // nectar also lowers the threshold and shortens the attack: not preferred, not in Fix all
        Assert.Equal(5, d.Fix.Line);
        Assert.Equal(3, d.Fix.Col);
        Assert.Equal(15, d.Fix.EndCol);
    }

    [Fact]
    public void Detector_peak_gets_the_fix_mode_standard()
    {
        Diagnostic d = Assert.Single(Check("  detector peak\n"), x => x.Code == "AMP2266");
        Assert.Equal("mode standard", d.Fix!.Text);
        Assert.False(d.Fix.Risky);
    }

    [Theory]
    [InlineData("  detector rms\n")]
    [InlineData("  detector rms\n  reduction db\n  knee 6 dB\n")]
    [InlineData("  detector rms\n  knee 3 dB\n")]
    public void Another_rms_has_no_fix_and_points_to_compressor_2_0(string body)
    {
        Diagnostic d = Assert.Single(Check(body), x => x.Code == "AMP2266");
        Assert.Null(d.Fix);
        Assert.Contains("detector { mode rms", d.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void No_other_diagnostic_says_unknown_parameter_for_the_detector()
    {
        Assert.DoesNotContain(Check("  detector rms\n"), x => x.Code == "AMP2003" && x.Message.Contains("detector", StringComparison.Ordinal));
    }

    [Fact]
    public void The_options_that_stay_are_accepted()
    {
        Assert.DoesNotContain(Check("  mode nectar\n  reduction db\n  knee 3 dB\n"), x => x.Severity == Severity.Error);
    }
}
