namespace Ample.Serendipity.Tests;

/// <summary>I3: the notation view: where a pitch sits on the staff and how its head and stem look.</summary>
public sealed class NotationTests
{
    [Theory]
    [InlineData(64, "treble", 0, false)]    // E4: the bottom line
    [InlineData(77, "treble", 8, false)]    // F5: the top line
    [InlineData(60, "treble", -2, false)]   // middle C: one ledger line under the staff
    [InlineData(66, "treble", 1, true)]     // F#4: the first space, with a sharp
    [InlineData(43, "bass", 0, false)]      // G2: the bottom line of the bass staff
    [InlineData(60, "bass", 10, false)]     // middle C over the bass staff: one ledger line
    public void A_pitch_has_a_place_on_the_staff(int midi, string clef, int step, bool sharp) =>
        Assert.Equal((step, sharp), Notation.Place(midi, clef));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(-2, 1)]
    [InlineData(-4, 2)]
    [InlineData(8, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(12, 2)]
    public void A_step_needs_the_ledger_lines_outside_the_staff(int step, int lines) => Assert.Equal(lines, Notation.LedgerLines(step));

    [Theory]
    [InlineData(4, false, 0, false, false)]
    [InlineData(2, false, 0, false, true)]
    [InlineData(1, true, 0, false, true)]
    [InlineData(1.5, true, 0, true, true)]
    [InlineData(0.5, true, 1, false, true)]
    [InlineData(0.25, true, 2, false, true)]
    [InlineData(0.9, true, 0, false, true)]   // nearest sign: a quarter
    public void A_length_gets_the_nearest_sign(double beats, bool filled, int flags, bool dot, bool stem) =>
        Assert.Equal((filled, flags, dot, stem), Notation.SignOf(beats));

    [Fact]
    public void A_low_line_is_written_in_the_bass_clef_and_a_high_one_in_the_treble_and_stems_follow_the_middle_line()
    {
        Assert.Equal("bass", Notation.ClefOf([40, 45, 50]));
        Assert.Equal("treble", Notation.ClefOf([64, 67, 72]));
        Assert.Equal("treble", Notation.ClefOf([]));
        Assert.True(Notation.StemUp(3));
        Assert.False(Notation.StemUp(4));
    }
}
