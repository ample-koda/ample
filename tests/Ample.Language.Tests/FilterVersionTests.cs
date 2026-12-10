namespace Ample.Language.Tests;

/// <summary>The filter 2.0 (plan instrument-depth ID03): a model picks the voice-engine filters; its words without a model, a model in a block pinned to 1.x,
/// a type the model cannot do and a model while the switch is off are errors; a 1.x filter has no new diagnostic.</summary>
public sealed class FilterVersionTests
{
    private static IReadOnlyList<Diagnostic> Check(string body, string header = "filter f", SyntaxFeatures features = SyntaxGate.Implemented)
    {
        using IDisposable gate = SyntaxGate.Use(features);
        return Parser.Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n" + header + " {\n" + body + "}\n\nmaster out {\n  from f.audio -> audio\n}\n", Corpus.Spec).Diagnostics;
    }

    private static string[] Codes(IReadOnlyList<Diagnostic> diagnostics) => [.. diagnostics.Where(d => d.Code is "AMP2106" or "AMP2107" or "AMP6020").Select(d => d.Code)];

    [Theory]
    [InlineData("  type lowpass\n  slope 24\n  cutoff 800 Hz\n  resonance 40 %\n")]
    [InlineData("  type bandpass\n  slope 12\n  cutoff 1000 Hz\n")]
    [InlineData("  type lowpas\n  cutoff 1000 Hz\n")]   // a typing error stays what it was in 1.x (read as lowpass), it is not a 2.0 word
    [InlineData("  model clean\n  type peak\n  gain 6 dB\n  cutoff 1000 Hz\n")]
    [InlineData("  model ladder\n  type highpass\n  slope 18\n  drive 30 %\n")]
    [InlineData("  model diode\n  type lowpass\n  resonance 80 %\n")]
    [InlineData("  model clean\n  type formant\n  vowel 2.5\n")]
    public void A_1x_filter_and_a_valid_2_0_filter_have_no_version_error(string body) => Assert.Empty(Codes(Check(body)));

    [Theory]
    [InlineData("  type peak\n  cutoff 1000 Hz\n", "type")]
    [InlineData("  type comb+\n", "type")]
    [InlineData("  slope 6\n", "slope")]
    [InlineData("  drive 20 %\n", "drive")]
    [InlineData("  gain 6 dB\n", "gain")]
    [InlineData("  vowel 1\n", "vowel")]
    public void A_2_0_word_without_a_model_is_ignored_with_a_warning(string body, string word)
    {
        Diagnostic d = Assert.Single(Check(body), d => d.Code == "AMP2106");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("ignored", d.Message, StringComparison.Ordinal);
        Assert.StartsWith(word + " ", d.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  model diode\n  type highpass\n")]
    [InlineData("  model ladder\n  type notch\n")]
    [InlineData("  model moog\n")]
    public void A_model_with_a_type_it_cannot_do_or_an_unknown_model_is_an_error(string body) => Assert.Equal(["AMP2107"], Codes(Check(body)));

    [Fact]
    public void A_model_in_a_block_pinned_to_1_x_is_ignored_with_a_warning()
    {
        IReadOnlyList<Diagnostic> found = Check("  model clean\n", "filter f pinned@1.1");
        Assert.Contains(found, d => d.Code == "AMP2106" && d.Severity == Severity.Warning);
        Assert.DoesNotContain(found, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_model_while_the_sections_switch_is_off_is_not_supported_yet() =>
        Assert.Equal(["AMP6020"], Codes(Check("  model clean\n", features: SyntaxGate.Shipped & ~SyntaxFeatures.Sections)));
}
