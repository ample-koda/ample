using Ample.Serendipity;

namespace Ample.Storage.Tests;

/// <summary>How a comparison is laid out: both sides level, the pieces of a line that differ, one count, and where the changes are.</summary>
public sealed class DiffTableTests
{
    [Theory]
    [InlineData("a\nb\nc\n", "a\nX\nc\n", 1, 0, 0, "1 line changed")]   // not one added and one removed
    [InlineData("a\nb\n", "a\nX\nY\nZ\n", 1, 2, 0, "1 line changed, 2 added")]
    [InlineData("a\n", "a\nb\nc\n", 0, 2, 0, "2 lines added")]
    [InlineData("a\nb\n", "a\n", 0, 0, 1, "1 line removed")]
    [InlineData("x\na\nb\n", "a\nb\ny\n", 0, 1, 1, "1 line added, 1 removed")]   // two places: no line changed
    [InlineData("", "a\nb\n", 0, 2, 0, "2 lines added")]   // an empty file has no line that could have changed
    [InlineData("a\n", "a\n", 0, 0, 0, "No lines differ")]
    public void A_line_that_changed_is_counted_once(string before, string after, int changed, int added, int removed, string text)
    {
        DiffCount count = DiffTable.Of(before, after).Count;
        Assert.Equal(new DiffCount(changed, added, removed), count);
        Assert.Equal(text, count.Text);
        Assert.Equal(count, DiffTable.CountOf(before, after));   // the list of files and the view of the lines say the same
    }

    [Theory]
    [InlineData("one\r\ntwo\r\n", "one\ntwo\n")]
    [InlineData("one\ntwo", "one\ntwo\n")]
    public void Other_line_ends_are_no_other_lines(string before, string after)
    {
        DiffTable table = DiffTable.Of(before, after);
        Assert.False(table.Count.Any);
        Assert.True(table.OnlyLineEnds);
        Assert.False(DiffTable.Of(before, before).OnlyLineEnds);
    }

    [Theory]
    [InlineData("a\nb\nc\n", "a\nnew\nmore\nb\nc\n")]
    [InlineData("a\nb\nc\nd\n", "d\n")]
    [InlineData("a\nkick 1\nc\nd\ne\n", "a\nx\nkick 2\nc\ne\nf\n")]
    [InlineData("", "a\n")]
    public void Both_sides_have_as_many_lines_and_the_same_line_beside_the_same_line(string before, string after)
    {
        DiffTable table = DiffTable.Of(before, after);
        Assert.Equal(table.Old.Lines.Count, table.New.Lines.Count);
        foreach ((DiffSideLine old, DiffSideLine @new) in table.Old.Lines.Zip(table.New.Lines))
        {
            Assert.Equal(old.Kind == DiffKind.Same, @new.Kind == DiffKind.Same);
            if (old.Kind == DiffKind.Same) Assert.Equal(old.Text, @new.Text);
            Assert.False(old.Kind == DiffKind.Gap && @new.Kind == DiffKind.Gap);
        }

        Assert.Equal(before, Without(table.Old, DiffKind.Gap));
        Assert.Equal(after, Without(table.New, DiffKind.Gap));
        Assert.Equal(before, Without(table.Unified, DiffKind.New));
        Assert.Equal(after, Without(table.Unified, DiffKind.Old));
        Assert.Equal(Enumerable.Range(1, table.Old.Lines.Count(l => l.Number > 0)), table.Old.Lines.Where(l => l.Number > 0).Select(l => l.Number));
        Assert.All(table.Old.Lines.Concat(table.New.Lines), l => Assert.Equal(l.Kind == DiffKind.Gap, l.Number == 0));
    }

    [Fact]
    public void A_line_that_was_put_before_a_changed_one_does_not_take_its_place()
    {
        DiffTable table = DiffTable.Of("a\ntempo 120\nb\n", "a\n# faster\ntempo 128\nb\n");
        Assert.Equal([DiffKind.Same, DiffKind.Gap, DiffKind.Old, DiffKind.Same], table.Old.Lines.Select(l => l.Kind));
        Assert.Equal("tempo 128", table.New.Lines[2].Text);
        Assert.Equal([new DiffSpan(8, 1)], table.New.Lines[2].Spans);
        // the same with the sides turned: the line was removed
        DiffTable back = DiffTable.Of("a\n# faster\ntempo 128\nb\n", "a\ntempo 120\nb\n");
        Assert.Equal(DiffKind.Gap, back.New.Lines[1].Kind);
        Assert.Equal("tempo 120", back.New.Lines[2].Text);
    }

    [Theory]
    [InlineData("kick x...x...", "kick x.x.x...", "[7+1]", "[7+1]")]
    [InlineData("kick x...x..x", "kick x.x.x...", "[7+1][12+1]", "[7+1][12+1]")]   // each step at its own place
    [InlineData("level 3", "level 3 pan 2", "[7+0]", "[7+6]")]   // only the new line has more: a place on the old one
    [InlineData("a snare b", "a clap b", "[2+5]", "[2+4]")]
    [InlineData("pan 20 level 3 wide", "pan 4 level 3 narrow", "[4+2][15+4]", "[4+1][14+6]")]
    [InlineData("alpha", "0123456789", "[0+5]", "[0+10]")]   // another line: all of it
    public void The_characters_that_differ_are_marked(string before, string after, string old, string @new)
    {
        (IReadOnlyList<DiffSpan> left, IReadOnlyList<DiffSpan> right) = DiffTable.SpansOf(before, after);
        Assert.Equal((old, @new), (Written(left), Written(right)));
    }

    [Fact]
    public void A_character_of_two_parts_is_never_cut()
    {
        (IReadOnlyList<DiffSpan> left, _) = DiffTable.SpansOf("x \U0001F600 y", "x \U0001F601 y");   // they share their first half
        Assert.Equal("[2+2]", Written(left));
    }

    [Fact]
    public void A_change_knows_its_lines_and_the_column_of_its_first_difference()
    {
        string pattern = "  pattern clap " + new string('.', 300);
        DiffTable table = DiffTable.Of($"a\n{pattern}.\nb\nc\nd\n", $"a\n{pattern}x\nb\nnew\nc\n");
        Assert.Equal([new DiffBlock(2, 2, 315), new DiffBlock(4, 4, 0), new DiffBlock(6, 6, 0)], table.Old.Blocks);
        Assert.Equal(table.Old.Blocks, table.New.Blocks);
        Assert.Equal([new DiffBlock(2, 3, 315), new DiffBlock(5, 5, 0), new DiffBlock(7, 7, 0)], table.Unified.Blocks);
    }

    private static string Without(DiffSide side, DiffKind kind) => string.Concat(side.Lines.Where(l => l.Kind != kind).Select(l => l.Text + "\n"));

    private static string Written(IEnumerable<DiffSpan> spans) => string.Concat(spans.Select(s => $"[{s.Start}+{s.Length}]"));
}
