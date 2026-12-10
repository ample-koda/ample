namespace Ample.Serendipity.Tests;

/// <summary>I1: the rules of the roll of a notes row of the Sequencer.</summary>
public sealed class RowRollTests
{
    [Fact]
    public void A_row_is_read_and_written_back_in_time_order()
    {
        List<RowNote> notes = RowRoll.Read("2:0:1:60:100 1:2:0.5:72:90");
        Assert.Equal(new RowNote(1, 2, 0.5, 72, 90), notes[0]);
        Assert.Equal("1:2:0.5:72:90 2:0:1:60:100", RowRoll.Write(notes));
        Assert.Equal(string.Empty, RowRoll.Write([]));
        Assert.Equal("1:0:1:60:100 2:1:1:62:100", RowRoll.Write([new RowNote(2, 1, 1, 62, 100), new RowNote(1, 0, 1, 60, 100)]));   // written in time order whatever the order given
    }

    [Theory]
    [InlineData("=euclid(3,8)")]
    [InlineData("x...x...")]
    public void A_formula_or_steps_give_no_notes(string row) => Assert.Empty(RowRoll.Read(row));

    [Theory]
    [InlineData(0.3, 4.0, 2, 1, 0.0)]
    [InlineData(4.6, 4.0, 2, 2, 0.5)]
    [InlineData(8.0, 4.0, 2, null, 0.0)]
    [InlineData(-3, 4.0, 2, 1, 0.0)]
    public void A_beat_of_the_pattern_becomes_a_bar_and_a_snapped_beat(double beat, double perBar, int bars, int? bar, double inBar)
    {
        (int Bar, double Beat)? place = RowRoll.Place(beat, perBar, bars);
        Assert.Equal(bar, place?.Bar);
        if (bar is not null) Assert.Equal(inBar, place!.Value.Beat);
    }

    [Fact]
    public void The_start_counts_from_the_pattern_start() => Assert.Equal(6.5, RowRoll.StartOf(new RowNote(2, 2.5, 1, 60, 100), 4));
}
