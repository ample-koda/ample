namespace Ample.Language.Tests;

/// <summary>One rule for "this value has a decimal part": the warning on whole-number parameters and the identity of a take use it.</summary>
public sealed class FractionRuleTests
{
    [Theory]
    [InlineData("-3.5", true)]
    [InlineData(".5", true)]
    [InlineData("-.25 dB", true)]
    [InlineData("\"0.5\"", true)]
    [InlineData("auto(1:-3.5, 3:0 dB)", true)]
    [InlineData("2.0", false)]
    [InlineData("3", false)]
    [InlineData("-6 dB", false)]
    [InlineData("", false)]
    public void A_decimal_part_that_is_not_zero_is_found_however_the_number_is_written(string value, bool expected) => Assert.Equal(expected, Fine.HasFraction(value));

    [Fact]
    public void A_whole_number_parameter_written_as_point_five_is_warned()
    {
        var doc = Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nbitcrusher b {\n  bits .5\n}\n", Corpus.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2100");
    }
}
