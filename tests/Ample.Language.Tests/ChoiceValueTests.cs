namespace Ample.Language.Tests;

/// <summary>A word a choice parameter does not take, and a ring mod frequency of 0 (review finding 3 on NT8).</summary>
public sealed class ChoiceValueTests
{
    private static IReadOnlyList<Diagnostic> Check(string body) =>
        Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nringmod rm {\n" + body + "}\n\nmaster out {\n  from rm.audio -> audio\n}\n", Corpus.Spec).Diagnostics;

    [Fact]
    public void An_unknown_word_of_a_choice_is_an_error_with_the_words_it_takes()
    {
        Diagnostic d = Assert.Single(Check("  shape squre\n"), d => d.Code == "AMP2104");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("sine, square", d.Message + d.Hint, StringComparison.Ordinal);
        Assert.Equal("square", d.Fix?.Text);
        Assert.DoesNotContain(Check("  shape square\n"), d => d.Code == "AMP2104");
        Assert.DoesNotContain(Check("  shape \"square\"\n"), d => d.Code == "AMP2104");
    }

    [Theory]
    [InlineData("  frequency 0\n")]
    [InlineData("  frequency -20 Hz\n")]
    public void A_frequency_of_0_or_below_is_out_of_the_range(string body)
    {
        Assert.Contains(Check(body), d => d.Code == "AMP2021");
    }

    [Theory]
    [InlineData("wholes", true)]
    [InlineData("note-values", false)]
    [InlineData("ample-legacy-v0.1.32", false)]
    public void A_wrong_word_of_melody_lengths_is_an_error(string word, bool error)
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip m {\n  melody \"c4:1/8\"\n  melody-lengths " + word + "\n}\n";
        IReadOnlyList<Diagnostic> found = Parser.Parse(song, Corpus.Spec).Diagnostics;
        Assert.Equal(error, found.Any(d => d.Code == "AMP2104"));
        Assert.DoesNotContain(found, d => d.Code == "AMP2003");
    }
}
