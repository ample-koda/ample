namespace Ample.Language.Tests;

/// <summary>A semicolon separates the words of a line of pairs (composition, settings, features, lint) as a space does; a block header takes none.</summary>
public sealed class SemicolonTests
{
    [Theory]
    [InlineData("composition \"t\" { ample 1; tempo 120; master-seed 1 }")]
    [InlineData("composition \"t\" { ample 1 ; tempo 120 ;; master-seed 1; }")]
    public void The_composition_line_takes_semicolons(string line)
    {
        CompositionLine.Parts? read = CompositionLine.Read(line);
        Assert.NotNull(read);
        Assert.Equal("120", read.Tempo);
        Assert.Equal("1", read.Seed);
        Assert.Equal("1", read.Ample);
    }

    [Fact]
    public void A_block_header_does_not_split_at_a_semicolon() => Assert.Equal(["piano", "p;"], Parser.Tokenize("piano p;"));

    [Theory]
    [InlineData("piano p; {")]
    [InlineData("piano p ; {")]
    [InlineData("piano p at 1; for 4 {")]
    public void A_semicolon_in_a_block_header_is_an_error(string header)
    {
        AmpleDocument doc = Parser.Parse("composition \"t\" { ample 2  tempo 120  master-seed 1 }\n" + header + "\n}\n", Corpus.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1102" && d.Message.Contains("block header", StringComparison.Ordinal));

        // an ample 1 song (no ample line) is refused too, also where the semicolon ends the header early (AMP1100)
        AmpleDocument old = Parser.Parse("composition \"t\" { tempo 120  master-seed 1 }\n" + header + "\n}\n", Corpus.Spec);
        Assert.Contains(old.Diagnostics, d => d.Severity == Severity.Error && d.Line == 2);
    }

    [Fact]
    public void The_words_of_a_line_are_split_at_semicolons_but_not_inside_quotes()
    {
        Assert.Equal(["pulse.mode", "dynamic", "pulse.keep", "on"], Parser.TokenizePairs("pulse.mode dynamic; pulse.keep on;"));
        Assert.Equal(["a.b", "\"x; y\""], Parser.TokenizePairs("a.b \"x; y\";"));
    }
}
