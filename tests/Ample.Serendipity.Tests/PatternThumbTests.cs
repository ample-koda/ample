namespace Ample.Serendipity.Tests;

/// <summary>The thumbnail of a pattern on its tab: notes rows only, placed by time and pitch, everything from 0 to 1.</summary>
public sealed class PatternThumbTests
{
    [Fact]
    public void A_note_is_placed_by_its_time_and_the_highest_note_is_at_the_top()
    {
        // two bars of 4 beats: a high note at the start, a low note halfway
        IReadOnlyList<ThumbNote> notes = PatternThumb.Notes(["1:0:1:72:127", "2:0:2:60:0"], 2, 4);
        Assert.Equal(2, notes.Count);
        ThumbNote high = notes.Single(n => n.Y == 0), low = notes.Single(n => n.Y == 1);
        Assert.Equal(0, high.X);
        Assert.Equal(0.125, high.Width, 6);
        Assert.Equal(1, high.Strength, 6);
        Assert.Equal(0.5, low.X, 6);
        Assert.Equal(0.25, low.Width, 6);
    }

    [Fact]
    public void Drum_steps_formulas_and_empty_rows_draw_nothing()
    {
        Assert.Empty(PatternThumb.Notes(["x...x...", "= 1:0:1:60:100 |> repeat(4)", "", "   "], 1, 4));
        Assert.Null(PatternThumb.Picture([], System.Windows.Media.Colors.White));
    }

    [Fact]
    public void One_pitch_sits_in_the_middle_and_a_note_past_the_end_stays_inside()
    {
        IReadOnlyList<ThumbNote> notes = PatternThumb.Notes(["1:3:8:64:100"], 1, 4);
        ThumbNote n = Assert.Single(notes);
        Assert.Equal(0.5, n.Y);
        Assert.InRange(n.X + 0, 0, 1);
        Assert.InRange(n.Width, 0, 1);
    }

    [Fact]
    public void A_huge_pattern_is_capped()
    {
        string row = string.Join(' ', Enumerable.Range(0, 2000).Select(i => $"1:{i * 0.001:0.###}:0.001:60:100".Replace(',', '.')));
        Assert.True(PatternThumb.Notes([row], 1, 4).Count <= PatternThumb.MostNotes);
    }
}
