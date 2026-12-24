namespace Ample.Serendipity.Tests;

/// <summary>The note edits of the piano roll: copy and paste, duplicate, quantize with a strength, split, a velocity ramp and the loop bars of a ruler drag.</summary>
public sealed class RollEditsTests
{
    private static RollItem N(double start, double length = 1, int pitch = 60, int velocity = 96) => new(start, length, pitch, velocity);

    [Fact]
    public void A_copy_keeps_the_shape_and_a_paste_puts_it_at_a_beat()
    {
        List<RollItem> copied = RollEdits.Copy([N(5, 1, 64), N(4, 0.5, 60)]);
        Assert.Equal([N(0, 0.5, 60), N(1, 1, 64)], copied);
        Assert.Equal([N(8, 0.5, 60), N(9, 1, 64)], RollEdits.Place(copied, 8, 4));
    }

    [Fact]
    public void A_pasted_note_is_shortened_at_the_bar_line_and_none_starts_before_bar_1()
    {
        Assert.Equal([N(3.5, 0.5)], RollEdits.Place([N(0, 2)], 3.5, 4));   // bar 1 ends at beat 4
        Assert.Equal([N(3.5, 2)], RollEdits.Place([N(0, 2)], 3.5, 4, whole: true));   // the roll keeps the note whole and ties it in the text
        Assert.Empty(RollEdits.Place([N(0, 1)], -2, 4));
        Assert.Empty(RollEdits.Copy([]));
    }

    [Fact]
    public void A_duplicate_starts_right_after_the_selection()
    {
        Assert.Equal(6, RollEdits.DuplicateAt([N(4, 1), N(5, 1)]));
        Assert.Null(RollEdits.DuplicateAt([]));
    }

    [Theory]
    [InlineData(1.1, 1, 1.0)]     // onto the grid line
    [InlineData(1.1, 0.5, 1.05)]  // half way
    [InlineData(1.1, 0, 1.1)]     // no strength, no move
    [InlineData(3.9, 1, 4.0)]     // onto the next bar line: the note goes into bar 2
    public void Quantize_moves_the_start_towards_the_grid_by_the_strength(double start, double strength, double expected) =>
        Assert.Equal(expected, RollEdits.Quantize(N(start, 0.5), 0.25, strength, 4).Start, 6);

    [Fact]
    public void Quantizing_twice_at_full_strength_is_the_same_as_once_and_a_note_over_the_bar_line_stays_whole()
    {
        RollItem once = RollEdits.Quantize(N(2.9, 3), 0.25, 1, 4);
        Assert.Equal(once, RollEdits.Quantize(once, 0.25, 1, 4));
        Assert.Equal(3, once.Length, 6);   // it went over the bar line before too (issue 10): the text gets tied pieces, the note keeps its length
        Assert.Equal(0.5, RollEdits.Quantize(N(3.4, 0.6), 0.25, 1, 4).Length, 6);   // one that fitted in its bar still does
    }

    [Fact]
    public void Two_notes_that_land_on_one_start_and_pitch_become_one()
    {
        List<RollItem> quantized = [.. new[] { N(1.05), N(0.95), N(1.0, 1, 62) }.Select(n => RollEdits.Quantize(n, 0.25, 1, 4))];
        Assert.Equal([N(1), N(1, 1, 62)], RollEdits.WithoutDoubles(quantized));
    }

    [Fact]
    public void A_split_cuts_inside_the_note_and_keeps_pitch_and_velocity()
    {
        (RollItem first, RollItem second) = RollEdits.Split(N(1, 2, 67, 80), 2.5)!.Value;
        Assert.Equal(N(1, 1.5, 67, 80), first);
        Assert.Equal(N(2.5, 0.5, 67, 80), second);
        Assert.Null(RollEdits.Split(N(1, 2), 1));      // at the start
        Assert.Null(RollEdits.Split(N(1, 2), 3));      // at the end
        Assert.Null(RollEdits.Split(N(1, 2), 5));      // outside
    }

    [Fact]
    public void A_ramp_sets_the_velocities_of_the_notes_that_start_inside_it()
    {
        Dictionary<int, int> ramp = RollEdits.Ramp([0, 1, 2, 3, 4], 3, 120, 1, 20);   // drawn from right to left
        Assert.Equal(new Dictionary<int, int> { [1] = 20, [2] = 70, [3] = 120 }, ramp);
    }

    [Theory]
    [InlineData(0, 0.5, 1, 1)]
    [InlineData(1, 9, 1, 3)]
    [InlineData(9, 1, 1, 3)]       // dragged to the left
    [InlineData(4, 8, 2, 2)]       // exactly bar 2
    public void A_ruler_drag_gives_the_bars_it_touches(double a, double b, int first, int last) =>
        Assert.Equal(new LoopRange(first, last), RollEdits.LoopBars(a, b, 4));
}
