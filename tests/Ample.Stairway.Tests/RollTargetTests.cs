using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>The piano roll follows the selection until a block is pinned, and says why when there is nothing to edit.</summary>
public sealed class RollTargetTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip a at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "midi-clip b at 3 for 2 {\n  notes 1:0:1:64:96\n}\n\n"
        + "sequencer sq at 1 for 4 {\n}\n";

    private static AmpleDocument Parse()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        return Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void Without_a_pin_the_roll_follows_the_selection()
    {
        AmpleDocument doc = Parse();
        Assert.Equal("a", RollTarget.Resolve(doc, "a", null).Node?.Name);
        Assert.Equal("b", RollTarget.Resolve(doc, "b", null).Node?.Name);
    }

    [Fact]
    public void A_pinned_block_stays_when_another_block_is_selected()
    {
        AmpleDocument doc = Parse();
        RollTarget target = RollTarget.Resolve(doc, "b", "a");
        Assert.Equal("a", target.Node?.Name);
        Assert.NotNull(target.Notes);
        Assert.False(target.PinGone);
    }

    [Fact]
    public void A_pin_on_a_block_that_is_gone_falls_back_to_the_selection_and_says_so()
    {
        AmpleDocument doc = Parse();
        RollTarget target = RollTarget.Resolve(doc, "b", "removed");
        Assert.True(target.PinGone);
        Assert.Equal("b", target.Node?.Name);
    }

    [Fact]
    public void A_block_without_notes_and_no_selection_give_a_reason()
    {
        AmpleDocument doc = Parse();
        RollTarget none = RollTarget.Resolve(doc, null, null);
        Assert.Null(none.Node);
        Assert.Contains("Select a block", none.Message);
        RollTarget sequencer = RollTarget.Resolve(doc, "sq", null);
        Assert.Null(sequencer.Notes);
        Assert.Contains("no notes of its own", sequencer.Message);
        Assert.Null(RollTarget.Resolve(null, "a", null).Node);
    }
}
