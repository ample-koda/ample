namespace Ample.Language.Tests;

public sealed class NoteRowFormatTests
{
    [Fact]
    public void A_beat_of_four_or_more_is_not_a_note_of_that_bar_and_the_next_bar_starts_at_2_0()
    {
        Assert.False(StructuredMidiNotes.TryParse("1:0:0.5:36:112 1:4:0.5:36:112", 1_000_000, out _));
        Assert.True(StructuredMidiNotes.TryParse("1:0:0.5:36:112 2:0:0.5:36:112 1:3.5:0.25:39:108", 1_000_000, out IReadOnlyList<StructuredMidiNote> notes));
        Assert.Equal(3, notes.Count);
    }

    [Theory]
    [InlineData("1:4:1:60:96", 5, true)]
    [InlineData("1:4.5:0.5:60:96", 5, true)]
    [InlineData("1:0:5:60:96", 5, true)]
    [InlineData("1:4:1.000001:60:96", 5, false)]
    [InlineData("1:5:0.5:60:96", 5, false)]
    [InlineData("1:31:1:60:96", 32, true)]
    [InlineData("1:3:0.5:60:96", 3, false)]
    [InlineData("1:4:0.5:60:96", 4, false)]
    [InlineData("1:99999999999:1:60:96", 5, false)]
    public void A_note_fits_in_the_bar_of_the_song_also_in_a_bar_longer_than_four_beats(string text, double beatsPerBar, bool valid) =>
        Assert.Equal(valid, StructuredMidiNotes.TryParse(text, 1_000_000, out _, beatsPerBar));

    [Theory]
    [InlineData("5/4", "1:4:1:60:96", false)]
    [InlineData("5/4", "1:4:1.5:60:96", true)]
    [InlineData("4/4", "1:4:1:60:96", true)]
    public void A_song_in_five_four_takes_a_note_on_the_fifth_beat(string meter, string notes, bool refused)
    {
        AmpleDocument song = Parser.Parse($"composition \"x\" {{ ample 3  tempo 120  meter {meter}  master-seed 1 }}\nmidi-clip lead at 1 for 1 {{\n  notes \"{notes}\"\n}}\n", Corpus.Spec);
        Assert.Equal(refused, song.Diagnostics.Any(d => d.Code == "AMP2012"));
    }
}
