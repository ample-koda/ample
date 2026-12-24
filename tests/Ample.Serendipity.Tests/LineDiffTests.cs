namespace Ample.Serendipity.Tests;

/// <summary>The line comparison behind the recovery diff: the same lines once, the changed ones on their side, both texts rebuilt from it.</summary>
public sealed class LineDiffTests
{
    private static string Rebuild(IEnumerable<DiffLine> lines, bool old) =>
        string.Join("\n", lines.Where(l => l.Kind == DiffKind.Same || l.Kind == (old ? DiffKind.Old : DiffKind.New)).Select(l => l.Text));

    [Theory]
    [InlineData("a\nb\nc", "a\nb\nc")]
    [InlineData("a\nb\nc", "a\nX\nc")]
    [InlineData("a\nb\nc", "a\nb\nc\nd")]
    [InlineData("a\nb\nc", "b\nc")]
    [InlineData("", "x")]
    [InlineData("x", "")]
    [InlineData("tempo 100\nsq\nmix\nmaster", "tempo 120\nsq\nnew block\nmix\nmaster")]
    [InlineData("a\nb\na\nb", "b\na\nb\na")]
    public void Both_texts_can_be_rebuilt_from_the_comparison(string oldText, string newText)
    {
        List<DiffLine> diff = LineDiff.Compute(oldText, newText);
        Assert.Equal(oldText, Rebuild(diff, old: true));
        Assert.Equal(newText, Rebuild(diff, old: false));
    }

    [Fact]
    public void A_changed_line_is_one_old_line_and_one_new_line_and_the_rest_is_the_same()
    {
        List<DiffLine> diff = LineDiff.Compute("a\nb\nc", "a\nX\nc");
        Assert.Equal([DiffKind.Same, DiffKind.Old, DiffKind.New, DiffKind.Same], diff.Select(d => d.Kind));
        Assert.Equal((2, 0), (diff[1].OldNumber, diff[1].NewNumber));
        Assert.Equal((0, 2), (diff[2].OldNumber, diff[2].NewNumber));
        Assert.Equal((3, 3), (diff[3].OldNumber, diff[3].NewNumber));
    }

    [Fact]
    public void An_inserted_line_keeps_the_lines_around_it_as_the_same()
    {
        List<DiffLine> diff = LineDiff.Compute("one\ntwo\nthree", "one\ntwo\nnew\nthree");
        Assert.Single(diff, d => d.Kind == DiffKind.New);
        Assert.DoesNotContain(diff, d => d.Kind == DiffKind.Old);
        Assert.Equal("new", diff.Single(d => d.Kind == DiffKind.New).Text);
    }

    [Fact]
    public void Line_ends_of_any_kind_are_lines()
    {
        Assert.Equal(["a", "b", "c", "d"], LineDiff.Lines("a\r\nb\rc\nd"));
        Assert.DoesNotContain(LineDiff.Compute("a\r\nb", "a\nb"), d => d.Kind != DiffKind.Same);
    }

    [Fact]
    public void Two_very_different_big_texts_are_compared_within_the_bound_and_still_rebuild()
    {
        string oldText = string.Join("\n", Enumerable.Range(0, 5000).Select(i => "old " + i));
        string newText = string.Join("\n", Enumerable.Range(0, 5000).Select(i => "new " + i));
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        List<DiffLine> diff = LineDiff.Compute(oldText, newText);
        // test-pattern-ok: a liveness bound: the diff of two 5,000-line texts has a work cap; 5 s only shows the cap held
        Assert.True(clock.ElapsedMilliseconds < 5000, $"took {clock.ElapsedMilliseconds} ms");
        Assert.Equal(oldText, Rebuild(diff, old: true));
        Assert.Equal(newText, Rebuild(diff, old: false));
    }

    [Theory]
    [InlineData("a\nb\nc", "a\nb\nnew\nc", 3, 3)]   // only the new side has a mark: the old one opens at the same place
    [InlineData("a\nb\nc", "a\nb\nc\nend", 4, 4)]   // the old side is shorter: the view stops at its last line
    [InlineData("a\nold\nc", "a\nc", 2, 2)]
    [InlineData("a\nb", "a\nb", 1, 1)]
    [InlineData("", "new", 1, 1)]
    public void Both_sides_open_at_the_first_change(string oldText, string newText, int old, int @new) =>
        Assert.Equal((old, @new), DiffView.FirstChange(LineDiff.Compute(oldText, newText)));
}
