namespace Ample.Language.Tests;

/// <summary>AMP2267: the gain and the corner of an eq band written as a flat option and in the band section.</summary>
public sealed class EqFlatAndSectionTests
{
    private static IReadOnlyList<Diagnostic> Check(string body)
    {
        return Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\neq tone {\n" + body + "}\n", Corpus.Spec, new ParseOptions { Experimental = ["sections"] }).Diagnostics;
    }

    [Theory]
    [InlineData("  low 6 dB\n  low { gain 4 dB }\n", "low")]
    [InlineData("  low_hz 300 Hz\n  low { hz 400 Hz }\n", "low_hz")]
    [InlineData("  mid 2 dB\n  mid { gain 1 dB }\n", "mid")]
    [InlineData("  high 3 dB\n  high { gain 1 dB }\n", "high")]
    [InlineData("  high_hz 4000 Hz\n  high { hz 5000 Hz }\n", "high_hz")]
    public void The_same_value_in_two_places_is_an_error_with_a_fix_that_removes_the_flat_line(string body, string flat)
    {
        Diagnostic d = Assert.Single(Check(body), x => x.Code == "AMP2267");
        Assert.Contains(flat, d.Message, StringComparison.Ordinal);
        Assert.NotNull(d.Fix);
        Assert.Equal(string.Empty, d.Fix!.Text);
        Assert.Equal(4, d.Fix.Line);
        Assert.Equal(5, d.Fix.EndLine);
    }

    [Theory]
    [InlineData("  low 6 dB\n  low { q 1.5 }\n")]
    [InlineData("  low { gain 6 dB  hz 250 Hz  q 1.5 }\n  mid { gain -5 dB  hz auto(1:400, 5:2500)  q 3 }\n  high { gain 3 dB  hz 3000 Hz  q 0.7 }\n  output { gain -1 dB }\n")]
    [InlineData("  low_hz 300 Hz\n  low { gain 4 dB }\n")]
    public void A_value_in_one_place_is_fine(string body) => Assert.DoesNotContain(Check(body), x => x.Severity == Severity.Error);
}
