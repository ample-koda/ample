namespace Ample.Serendipity.Tests;

/// <summary>The rules of the review of a long take, as web virtual-keys.mjs (takeBars, selectRows, barAt) and take-range.mjs (editRange).</summary>
public sealed class TakeReviewTests
{
    private static readonly ToolNote[] Take = [new(0, 1, 60, 90), new(3.5, 1, 62, 90), new(4, 2, 64, 90), new(9, 0.5, 67, 90)];

    [Fact]
    public void A_take_covers_the_bars_up_to_its_last_end()
    {
        Assert.Equal(3, TakeReview.Bars(Take, 4));
        Assert.Equal(1, TakeReview.Bars([], 4));
        Assert.Equal(2, TakeReview.Bars([new ToolNote(0, 6, 60, 90)], 3));
    }

    [Fact]
    public void A_range_moves_to_the_start_leaves_out_a_note_from_before_and_shortens_one_that_runs_past_it()
    {
        (IReadOnlyList<ToolNote> notes, int bars) = TakeReview.Select(Take, 1, 2, 4);
        Assert.Equal(1, bars);
        Assert.Equal([new ToolNote(0, 2, 64, 90)], notes);   // the note of bar 1 that rings into bar 2 is left out
        (notes, bars) = TakeReview.Select(Take, 0, 1, 4);
        Assert.Equal([new ToolNote(0, 1, 60, 90), new ToolNote(3.5, 0.5, 62, 90)], notes);   // shortened at the end of the range
        Assert.Equal(1, bars);
        Assert.Equal(4, TakeReview.Select(Take, 0, 3, 4).Notes.Count);
    }

    [Theory]
    [InlineData(0, 300, 3, 0)]
    [InlineData(150, 300, 3, 1)]
    [InlineData(300, 300, 3, 2)]
    [InlineData(-20, 300, 3, 0)]
    public void The_bar_under_the_pointer(double x, double width, int bars, int expected) => Assert.Equal(expected, TakeReview.BarAt(x, width, bars));

    [Theory]
    [InlineData(true, "3", 1, 2, 3, 3)]     // the first bar pulls the last along
    [InlineData(false, "1", 2, 4, 1, 1)]    // the last bar pulls the first along
    [InlineData(true, "abc", 2, 3, 2, 3)]   // not a number: as it was
    [InlineData(false, "99", 1, 2, 1, 5)]   // held to the take
    [InlineData(true, "0", 3, 4, 1, 4)]
    public void The_range_as_typed(bool first, string text, int from, int to, int newFrom, int newTo) =>
        Assert.Equal((newFrom, newTo), TakeReview.EditRange(first, text, (from, to), 5));
}
