namespace Ample.Serendipity.Tests;

/// <summary>Notes on the tones of a scale.</summary>
public sealed class RollScaleToolTests
{
    private static readonly RollScale Major = new(0, "major");

    [Theory]
    [InlineData(60, 60)]
    [InlineData(61, 60)]   // as near to C as to D: the lower one
    [InlineData(66, 65)]
    [InlineData(0, 0)]
    [InlineData(127, 127)]
    public void The_nearest_tone(int pitch, int tone) => Assert.Equal(tone, Major.Nearest(pitch));

    [Fact]
    public void A_flam_is_a_soft_note_before_the_note_and_the_note_that_still_sounds_there_ends_earlier()
    {
        RollPick[] notes = [new(new RollItem(0, 1, 60, 100), true), new(new RollItem(1, 1, 60, 100), true), new(new RollItem(2, 1, 64, 100), false)];
        Assert.Equal(
            [(0.0, 0.9375, 60, 100), (0.9375, 0.0625, 60, 60), (1.0, 1.0, 60, 100), (2.0, 1.0, 64, 100)],
            RollTools.Flam(notes).Select(p => (p.Note.Start, p.Note.Length, p.Note.Pitch, p.Note.Velocity)).Order());
        Assert.Equal(4, RollTools.Flam(RollTools.Flam(notes)).Count);   // a note has one
    }

    [Fact]
    public void Only_the_selection_moves_and_two_notes_on_one_tone_become_one()
    {
        RollPick[] notes =
        [
            new(new RollItem(0, 1, 61, 100), true),
            new(new RollItem(0, 1, 60, 90), true),    // the first one comes on this tone
            new(new RollItem(1, 1, 61, 100), true),
            new(new RollItem(2, 1, 61, 100), false),
        ];
        Assert.Equal([(0.0, 60, 90), (1.0, 60, 100), (2.0, 61, 100)], RollTools.InScale(notes, Major).Select(p => (p.Note.Start, p.Note.Pitch, p.Note.Velocity)));
        Assert.Equal([60, 60, 60], RollTools.InScale([.. notes.Select(n => n with { Selected = false })], Major).Select(p => p.Note.Pitch));   // no selection: all
    }
}
