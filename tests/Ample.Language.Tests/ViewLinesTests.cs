using System.Text.Json.Nodes;

namespace Ample.Language.Tests;

/// <summary>
/// The view block read by <see cref="ViewLines"/> as web/lib/view-lines.mjs does it: the shared corpus spec-tests/view-lines/cases.json, which
/// web/lib/test/view-lines.test.mjs reads too (its values were made by the web reader).
/// </summary>
public sealed class ViewLinesTests
{
    private static JsonObject Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "view-lines", "cases.json")))!.AsObject();

    // numbers and texts as JavaScript writes them, so that 1000 and 1e3 or -0 and 0 compare the same
    private static JsonNode? Canonical(JsonNode? node) => JsonNode.Parse(ViewLines.JsJson(node));

    [Fact]
    public void Every_case_is_read_as_the_web_reads_it()
    {
        List<string> wrong = [];
        foreach (JsonNode? c in Cases()["cases"]!.AsArray())
        {
            ViewData view = ViewLines.Parse(c!["text"]!.GetValue<string>());
            if (!JsonNode.DeepEquals(Canonical(view.ToJson()), Canonical(c["parsed"])))
            {
                wrong.Add($"{c["name"]}: {ViewLines.JsJson(view.ToJson())}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void Every_case_without_its_view_is_the_text_the_web_gives()
    {
        List<string> wrong = [];
        foreach (JsonNode? c in Cases()["cases"]!.AsArray())
        {
            string rest = ViewLines.WithoutViewText(c!["text"]!.GetValue<string>());
            if (rest != c["without"]!.GetValue<string>()) wrong.Add($"{c["name"]}:\n{rest}");
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(1000d, "1000")]
    [InlineData(1e21, "1e+21")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(0.000001, "0.000001")]
    [InlineData(-0d, "0")]
    [InlineData(123.456, "123.456")]
    [InlineData(1.5e300, "1.5e+300")]
    [InlineData(1e16, "10000000000000000")]
    public void A_number_is_written_as_JavaScript_writes_it(double value, string text) => Assert.Equal(text, ViewLines.NumberText(value));

    [Theory]
    [InlineData("", 0d)]
    [InlineData(" 12 ", 12d)]
    [InlineData("0x10", 16d)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5d)]
    [InlineData("1e3", 1000d)]
    public void A_text_is_read_as_a_number_as_Number_reads_it(string text, double value) => Assert.Equal(value, ViewLines.JsToNumber(text));

    [Theory]
    [InlineData("1,5")]
    [InlineData("0x1g")]
    [InlineData("- 1")]
    [InlineData("12px")]
    public void A_text_that_is_not_a_number_is_NaN(string text) => Assert.True(double.IsNaN(ViewLines.JsToNumber(text)));

    [Fact]
    public void The_words_of_a_line_are_read_without_their_quotes_and_a_line_that_does_not_read_gives_none()
    {
        Assert.Equal(["group", "g1", "a \"b\" \u00e9", "2"], ViewLines.LineWords("  group g1 \"a \\\"b\\\" \\u00e9\" 2")!);
        Assert.Empty(ViewLines.LineWords(null)!);
        Assert.Null(ViewLines.LineWords("group \"not closed"));
        Assert.Null(ViewLines.LineWords("group \"a \\q\""));
    }
}
