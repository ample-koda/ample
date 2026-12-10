namespace Ample.Serendipity.Tests;

/// <summary>NT19b: the piano roll of the native Studio reads, keeps and writes the marks of a note (;chord=1, ;tie=4), and selects a chord.</summary>
public sealed class NoteMarksRollTests
{
    private const string Text = "1:0:2:60:100;chord=1 1:0:2:64:100;chord=1 1:2:2:65:100;chord=2;tie=3 2:0:1:50:90 2:0:1:55:90 2:1:1:57:90";

    [Fact]
    public void A_note_with_marks_is_a_note_of_the_roll_and_the_text_comes_back_the_same()
    {
        (List<RollNote> notes, List<string> unread) = NotesText.Parse(Text);
        Assert.Empty(unread);
        Assert.Equal(6, notes.Count);
        Assert.Equal(";chord=2;tie=3", notes[2].Marks);
        Assert.Equal(Text, NotesText.Format(notes, unread));
        Assert.Equal("1:0:2:61:100;chord=1", NotesText.Entry(notes[0] with { Pitch = 61 }));   // an edited note keeps its marks
    }

    [Fact]
    public void Select_chord_takes_the_notes_of_the_same_mark_or_the_notes_that_start_together()
    {
        List<RollNote> notes = NotesText.Parse(Text).Notes;
        Assert.Equal([0, 1], NotesText.ChordOf(notes, [0]).Order());
        Assert.Equal([2], NotesText.ChordOf(notes, [2]).Order());
        Assert.Equal([3, 4], NotesText.ChordOf(notes, [3]).Order());
        Assert.Equal([0, 1, 5], NotesText.ChordOf(notes, [1, 5]).Order());
    }

    // NT19 part 2: the chord actions of the roll take the chords of the selection and use the rule of the note steps; other notes keep their pitch
    [Theory]
    [InlineData(new[] { 0 }, "inversion-up", new[] { 72, 64, 65, 50, 55, 57 })]
    [InlineData(new[] { 1 }, "open", new[] { 60, 76, 65, 50, 55, 57 })]
    [InlineData(new[] { 3 }, "inversion-down", new[] { 60, 64, 65, 50, 43, 57 })]
    [InlineData(new[] { 4 }, "drop2", new[] { 60, 64, 65, 38, 55, 57 })]
    [InlineData(new[] { 2 }, "inversion-up", new[] { 60, 64, 65, 50, 55, 57 })]
    [InlineData(new[] { 0, 3 }, "inversion-up", new[] { 72, 64, 65, 62, 55, 57 })]
    public void A_chord_action_changes_the_chords_of_the_selection_only(int[] selected, string action, int[] pitches) =>
        Assert.Equal(pitches, NotesText.Voiced(NotesText.Parse(Text).Notes, selected, action, 4));

    [Fact]
    public void Close_packs_a_wide_chord_into_one_octave()
    {
        List<RollNote> notes = NotesText.Parse("1:0:1:48:100 1:0:1:64:100 1:0:1:79:100").Notes;
        Assert.Equal([48, 52, 55], NotesText.Voiced(notes, [0], "close", 4));
    }
}
