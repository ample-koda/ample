namespace Ample.Language.Tests;

/// <summary>
/// Float takes are asked for on the composition line: <c>composition "x" { ample 2  takes float  tempo 100  master-seed 1 }</c>. Without it every take is
/// 16-bit, also under ample 2; ample 1 has no float takes (AMP1143), and float is the only take format (AMP1142).
/// </summary>
public class TakesFloatTests
{
    private static AmpleDocument Parse(string line) => Parser.Parse(line + "\n", Corpus.Spec);

    [Theory]
    [InlineData("composition \"x\" { ample 2  takes float  tempo 100  master-seed 1 }", true)]
    [InlineData("composition \"x\" { ample 2  tempo 100  master-seed 1  takes float }", true)]   // in any order
    [InlineData("composition \"x\" { tempo 100  takes float  meter 3/4  ample 2  master-seed 1 }", true)]
    [InlineData("composition \"x\" { ample 2  tempo 100  master-seed 1 }", false)]   // ample 2 alone: 16-bit takes
    [InlineData("composition \"x\" { ample 1  tempo 100  master-seed 1 }", false)]
    public void Takes_float_asks_for_float_takes(string line, bool floatTakes)
    {
        AmpleDocument doc = Parse(line);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(floatTakes, doc.Project!.FloatTakes);
    }

    [Theory]
    [InlineData("composition \"x\" { ample 1  takes float  tempo 100  master-seed 1 }", "AMP1143")]
    [InlineData("composition \"x\" { takes float  tempo 100  master-seed 1 }", "AMP1143")]   // no version is ample 1
    [InlineData("composition \"x\" { ample 2  takes 24  tempo 100  master-seed 1 }", "AMP1142")]
    [InlineData("composition \"x\" { ample 2  takes Float  tempo 100  master-seed 1 }", "AMP1142")]
    public void A_take_format_that_cannot_be_is_an_error_and_the_takes_stay_16_bit(string line, string code)
    {
        AmpleDocument doc = Parse(line);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Code == code);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.False(doc.Project!.FloatTakes);
        Assert.Equal(100.0, doc.Project.Tempo);   // the rest of the line is read
    }

    [Fact]
    public void Takes_given_twice_is_not_a_composition_line()
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 2  takes float  takes float  tempo 100  master-seed 1 }");
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1003");
    }

    [Fact]
    public void The_formatter_keeps_takes_float_after_the_version()
    {
        string formatted = Formatter.Format("composition \"x\" { tempo 100  master-seed 1  takes float  ample 2 }\n", Corpus.Spec);
        Assert.StartsWith("composition \"x\" { ample 2  takes float  tempo 100  master-seed 1 }", formatted, StringComparison.Ordinal);
        Assert.True(Parse(formatted.TrimEnd('\n')).Project!.FloatTakes);
    }

    private static string[] CompleteAtEnd(string line)
    {
        AmpleDocument doc = Parser.Parse(line + "\n", Corpus.Spec);
        return [.. Queries.CompletionAt(doc, Corpus.Spec, 1, line.Length + 1).Select(i => i.Label)];
    }

    [Fact]
    public void After_takes_the_editor_offers_float()
    {
        Assert.Equal(["float"], CompleteAtEnd("composition \"x\" { ample 2  takes "));
        Assert.Equal(["float"], CompleteAtEnd("composition \"x\" { ample 2  takes fl"));
    }

    [Fact]
    public void Inside_the_braces_the_editor_offers_the_settings_not_written_yet()
    {
        Assert.Equal(["ample", "takes", "strict", "tempo", "meter", "master-seed"], CompleteAtEnd("composition \"x\" { "));
        Assert.Equal(["takes", "strict", "meter", "master-seed"], CompleteAtEnd("composition \"x\" { ample 2  tempo 120  "));
        Assert.Equal(["meter"], CompleteAtEnd("composition \"x\" { ample 2  takes float  strict on  tempo 120  master-seed 7  "));
        Assert.Equal(["on", "off"], CompleteAtEnd("composition \"x\" { ample 2  strict "));
        Assert.Empty(CompleteAtEnd("composition \"x\" { ample "));   // a value comes next
        Assert.DoesNotContain("takes", CompleteAtEnd("composition \"x\" { ample 2  tempo 120  master-seed 7 } "));
    }
}
