namespace Ample.Language.Tests;

/// <summary>A block written on one line: the message says so, and its fix writes the block over several lines, which then reads.</summary>
public sealed class OneLineBlockTests
{
    private const string Head = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";

    [Theory]
    [InlineData("midi-clip a at 1 for 4 { notes \"1:0:1:60:100 1:1:1:62:100\" }", "midi-clip a at 1 for 4 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}")]
    [InlineData("synth x { osc 1 { wave pulse  pulse-width 22 % }  release 200 ms }", "synth x {\n  osc 1 { wave pulse  pulse-width 22 % }\n  release 200 ms\n}")]
    [InlineData("synth x { release 200 ms; attack 5 ms }", "synth x {\n  release 200 ms\n  attack 5 ms\n}")]
    [InlineData("synth x { }", "synth x {\n}")]
    public void The_fix_writes_the_block_over_several_lines(string line, string wanted)
    {
        AmpleDocument doc = Parser.Parse(Head + line + "\n", Corpus.Spec);
        Diagnostic said = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1100");
        Assert.Contains("one line", said.Message, StringComparison.Ordinal);
        Fix fix = Assert.IsType<Fix>(said.Fix);
        Assert.Equal(wanted, fix.Text);
        Assert.Equal((3, 1, line.Length + 1), (fix.Line, fix.Col, fix.EndCol));
        AmpleDocument after = Parser.Parse(Head + wanted + "\n", Corpus.Spec);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(after.Blocks);
    }

    [Theory]
    [InlineData("midi-clip a at 1 for 4 { notes \"1:0:1:60:100\" bars 4 }")]   // one space before the name of a setting: it may belong to the value
    [InlineData("synth x { release 200 ms # long }")]
    [InlineData("nothing x { release 200 ms }")]
    public void What_cannot_be_told_apart_gets_no_fix(string line)
    {
        Diagnostic said = Assert.Single(Parser.Parse(Head + line + "\n", Corpus.Spec).Diagnostics, d => d.Code == "AMP1100");
        Assert.Null(said.Fix);
    }

    // docs/language/14 showed two blocks this way, and a person who copied one got an error
    [Fact]
    public void No_example_of_the_docs_is_a_block_on_one_line()
    {
        string[] pages = Directory.GetFiles(Path.Combine(Corpus.Root, "docs", "language"), "*.md");
        Assert.True(pages.Length > 10, $"{pages.Length} pages");
        Assert.Empty(pages.SelectMany(p => File.ReadLines(p).Where(l => OneLineBlock.Spread(l.Trim(), Corpus.Spec) is not null).Select(l => Path.GetFileName(p) + ": " + l)));
    }
}
