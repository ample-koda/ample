namespace Ample.Language.Tests;

/// <summary>An on/off parameter of a block that checks its words still takes 0 and 1 from older songs: a warning with a fix, any other word is an error.</summary>
public sealed class LegacyChoiceWordTests
{
    private static IReadOnlyList<Diagnostic> Check(string body) =>
        Parser.Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nmiauw cat {\n" + body + "}\n", Corpus.Spec).Diagnostics;

    [Theory]
    [InlineData("0", "off")]
    [InlineData("1", "on")]
    public void Zero_and_one_are_a_warning_with_a_fix_to_off_and_on(string written, string fix)
    {
        Diagnostic d = Assert.Single(Check($"  poly {written}\n"), d => d.Code == "AMP2108");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(fix, d.Fix?.Text);
        Assert.DoesNotContain(Check($"  poly {written}\n"), d => d.Code == "AMP2104");
    }

    [Theory]
    [InlineData("voice", "0", "Molly")]
    [InlineData("voice", "2", "Luna")]
    [InlineData("voice", "3", "Bruno")]
    [InlineData("voice", "milo", "Milo")]
    [InlineData("say", "0", "nothing")]
    [InlineData("say", "1", "Molly")]
    [InlineData("say", "4", "Bruno")]
    [InlineData("say", "luna", "Luna")]
    public void The_numbers_and_lower_case_names_of_voice_and_say_are_a_warning_with_a_fix(string parameter, string written, string fix)
    {
        Diagnostic d = Assert.Single(Check($"  {parameter} {written}\n"), d => d.Code == "AMP2108");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(fix, d.Fix?.Text);
    }

    [Theory]
    [InlineData("voice", "4")]
    [InlineData("voice", "-1")]
    [InlineData("say", "5")]
    [InlineData("say", "Garfield")]
    public void Another_number_or_name_of_voice_and_say_is_an_error(string parameter, string written) =>
        Assert.Contains(Check($"  {parameter} {written}\n"), d => d.Code == "AMP2104" && d.Severity == Severity.Error);

    [Theory]
    [InlineData("2")]
    [InlineData("loud")]
    [InlineData("-1")]
    public void Any_other_word_or_number_is_an_error(string written)
    {
        Assert.Contains(Check($"  poly {written}\n"), d => d.Code == "AMP2104" && d.Severity == Severity.Error);
        Assert.DoesNotContain(Check($"  poly {written}\n"), d => d.Code == "AMP2108");
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    public void The_words_are_clean(string written) =>
        Assert.DoesNotContain(Check($"  poly {written}\n"), d => d.Code is "AMP2104" or "AMP2108");
}
