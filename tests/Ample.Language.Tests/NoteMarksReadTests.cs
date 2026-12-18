namespace Ample.Language.Tests;

/// <summary>A mark of a note is read without making the list of its marks (2026-12-18: the chord asks of a rebuild made half of all its memory), with the same answer as the list gives.</summary>
public sealed class NoteMarksReadTests
{
    [Theory]
    [InlineData(";pan=5;chord=3", "chord")]
    [InlineData("chord=3", "chord")]
    [InlineData(";;chord=12;;", "chord")]
    [InlineData(";chordx=1;chord=2", "chord")]
    [InlineData(";xchord=1", "chord")]
    [InlineData(";chord=4;chord=7", "chord")]
    [InlineData(";chord=", "chord")]
    [InlineData(";chord", "chord")]
    [InlineData(";pan=a=b;chord=1", "pan")]
    [InlineData("", "chord")]
    [InlineData(";tie=1", "chord")]
    public void A_mark_reads_as_the_list_of_marks_reads_it(string ext, string key)
    {
        string? fromPairs = NoteMarks.Pairs(ext).Where(p => p.Key == key).Select(p => (string?)p.Value).FirstOrDefault();
        Assert.Equal(fromPairs, NoteMarks.Get(ext, key));
    }

    [Theory]
    [InlineData(";pan=5;chord=3", 3)]
    [InlineData(";chord=0", 0)]
    [InlineData(";chord=-2", 0)]
    [InlineData(";chord=x", 0)]
    [InlineData(";chord", 0)]
    [InlineData(";chord=99999999999999999999", 0)]
    [InlineData("", 0)]
    public void The_chord_of_a_note_is_its_mark(string ext, int chord) =>
        Assert.Equal(chord, NoteMarks.ChordOf(new PipeNote(0, 480, 60, 100, string.Empty, ext)));

    [Fact]
    public void Asking_the_chord_of_a_note_makes_no_garbage()
    {
        PipeNote note = new(0, 480, 60, 100, string.Empty, ";pan=5;x=0.5;chord=3");
        NoteMarks.ChordOf(note);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1000; i++) sum += NoteMarks.ChordOf(note);
        long made = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(3000, sum);
        Assert.Equal(0, made);
    }
}
