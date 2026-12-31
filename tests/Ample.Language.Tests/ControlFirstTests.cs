namespace Ample.Language.Tests;

/// <summary>A value that begins with a control (<c>sweep.level * 3000</c>) steers the parameter as the other order does; it was read as a property of a block and refused (AMP2024).</summary>
public sealed class ControlFirstTests
{
    private static AmpleDocument Song(string cutoff, string more = "") => Parser.Parse(
        "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\ncurve sweep {\n  value auto(1:0, 3:1000)\n}\n\n"
        + "midi-clip riff at 1 for 2 {\n  notes 1:0:1:60:100\n}\n\nsynth lead at 1 for 2 {\n  from riff.notes -> notes\n}\n\n" + more
        + "filter f {\n  cutoff " + cutoff + "\n  from lead.audio -> audio\n}\n\nmaster out {\n  from f.audio -> audio\n}\n", Corpus.Spec, new ParseOptions { ApplyNoteFlow = true });

    private static string Errors(AmpleDocument doc) => string.Join(" | ", doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));

    private static string Cutoff(AmpleDocument doc) => doc.Blocks.Single(b => b.Name == "f").Parameters.Single(p => p.Name == "cutoff").Value;

    [Theory]
    [InlineData("3000 * sweep.level")]
    [InlineData("sweep.level * 3000")]
    [InlineData("sweep.level * 3000 + 600")]
    [InlineData("(sweep.level + 1) * 3000")]
    [InlineData("sweep.level")]
    public void The_control_steers_wherever_it_stands(string cutoff)
    {
        AmpleDocument doc = Song(cutoff);
        Assert.Equal(string.Empty, Errors(doc));
        ControlRef read = Assert.Single(doc.Blocks.Single(b => b.Name == "f").ControlRefs);
        Assert.Equal(("sweep", "level", "cutoff"), (read.Block, read.Output, read.Parameter));
        Assert.Equal(cutoff, Cutoff(doc));   // the build reads the text itself
    }

    // a name that needs quotes, in both orders
    [Theory]
    [InlineData("3000 * \"my curve\".level")]
    [InlineData("\"my curve\".level * 3000")]
    [InlineData("\"my curve\".level")]
    public void A_control_with_a_name_in_quotes_steers_wherever_it_stands(string cutoff)
    {
        AmpleDocument doc = Song(cutoff, "curve \"my curve\" {\n  value auto(1:0, 3:1000)\n}\n\n");
        Assert.Equal(string.Empty, Errors(doc));
        ControlRef read = Assert.Single(doc.Blocks.Single(b => b.Name == "f").ControlRefs);
        Assert.Equal(("my curve", "level", "cutoff"), (read.Block, read.Output, read.Parameter));
        Assert.Null(Edits.SetParameter(doc, "f", "cutoff", "900", Corpus.Spec).Error);
    }

    [Fact]
    public void A_property_of_another_block_is_still_a_formula()
    {
        AmpleDocument doc = Song("g.cutoff * 2", "filter g {\n  cutoff 900\n  from lead.audio -> audio\n}\n\n");
        Assert.Equal(string.Empty, Errors(doc));
        Assert.Equal("1800 Hz", Cutoff(doc));
        Assert.Empty(doc.Blocks.Single(b => b.Name == "f").ControlRefs);
    }

    [Theory]
    [InlineData("sweep.nothing * 3000")]
    [InlineData("nobody.level * 3000")]
    [InlineData("lead.audio * 3000")]
    public void A_name_that_is_no_control_is_still_refused(string cutoff) => Assert.NotEqual(string.Empty, Errors(Song(cutoff)));

    [Fact]
    public void A_new_value_goes_over_a_control_in_both_orders()
    {
        foreach (string cutoff in new[] { "3000 * sweep.level", "sweep.level * 3000" })
        {
            Assert.Null(Edits.SetParameter(Song(cutoff), "f", "cutoff", "900", Corpus.Spec).Error);
        }
    }
}
