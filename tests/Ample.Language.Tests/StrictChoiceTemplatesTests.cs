namespace Ample.Language.Tests;

/// <summary>The build refuses a word outside the choices of these parameters (AMP5352 limiter, AMP5351 voicing), so the check says it too (AMP2104, the strictChoices of the template).</summary>
public sealed class StrictChoiceTemplatesTests
{
    private static IReadOnlyList<Diagnostic> Check(string block) =>
        Parser.Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n" + block + "\n", Corpus.Spec).Diagnostics;

    [Theory]
    [InlineData("midi m {\n  file midi/a.mid\n  limiter hard\n}")]
    [InlineData("midi-render m {\n  file midi/a.mid\n  limiter lots\n}")]
    [InlineData("guitar g {\n  voicing barre\n}")]
    [InlineData("gm g {\n  level loud\n}")]
    [InlineData("gm g {\n  limiter hard\n}")]
    public void A_word_the_build_refuses_is_an_error_in_the_check(string block) =>
        Assert.Contains(Check(block), d => d.Code == "AMP2104" && d.Severity == Severity.Error);

    [Theory]
    [InlineData("midi m {\n  file midi/a.mid\n  limiter off\n}")]
    [InlineData("midi m {\n  file midi/a.mid\n  limiter soft\n}")]
    [InlineData("midi-render m {\n  file midi/a.mid\n  limiter \"soft\"\n}")]
    [InlineData("guitar g {\n  voicing power\n}")]
    [InlineData("gm g {\n  level raw\n  limiter off\n}")]
    [InlineData("gm g {\n  level auto\n}")]
    public void A_word_the_build_takes_is_clean(string block) =>
        Assert.DoesNotContain(Check(block), d => d.Code == "AMP2104");
}
