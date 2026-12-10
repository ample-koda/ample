using System.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A MIDI file block in the piano roll: its notes read as the engine pairs them and written as notes of a midi-clip in bars and beats (spec piano-roll-midi-file).</summary>
public sealed class MidiFileNotesTests : IDisposable
{
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-midifile-" + Guid.NewGuid().ToString("N"));

    public MidiFileNotesTests()
    {
        Directory.CreateDirectory(Path.Combine(project, "assets"));
        File.WriteAllBytes(Path.Combine(project, "assets", "tiny.mid"), Smf());
        File.WriteAllBytes(Path.Combine(project, "assets", "gm.mid"), Smf(gm: true));
    }

    public void Dispose()
    {
        if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
    }

    // the file of the web spec: format 0, 120 ticks per quarter, C4 on beat 1, E4 on beat 2, G4 from the last beat of bar 1 into bar 2;
    // gm: a bass (program 33) on the first channel and a kick on the drum channel (10, number 9), as most General MIDI files have
    private static byte[] Smf(bool gm = false)
    {
        List<byte> track = [];
        void At(int delta, params byte[] bytes)
        {
            List<byte> v = [(byte)(delta & 0x7f)];
            while ((delta >>= 7) > 0) v.Insert(0, (byte)((delta & 0x7f) | 0x80));
            track.AddRange(v);
            track.AddRange(bytes);
        }

        At(0, 0xff, 0x51, 0x03, 0x0a, 0xa3, 0x8a);
        if (gm)
        {
            At(0, 0xc0, 33);
            At(0, 0x90, 40, 100); At(0, 0x99, 36, 110); At(120, 0x80, 40, 0); At(0, 0x89, 36, 0);
            At(0, 0xff, 0x2f, 0x00);
            goto Done;
        }

        At(0, 0x90, 60, 100); At(120, 0x80, 60, 0);
        At(0, 0x90, 64, 90); At(120, 0x80, 64, 0);
        At(120, 0x90, 67, 80); At(240, 0x80, 67, 0);
        At(0, 0xff, 0x2f, 0x00);
    Done:
        List<byte> file = [0x4d, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 120, (byte)'M', (byte)'T', (byte)'r', (byte)'k'];
        file.AddRange([(byte)(track.Count >> 24), (byte)(track.Count >> 16), (byte)(track.Count >> 8), (byte)track.Count]);
        file.AddRange(track);
        return [.. file];
    }

    private static BlockNode Midi(string file, string? track = null)
    {
        BlockNode block = new() { Type = "midi", Name = "m" };
        block.Parameters.Add(new Parameter("file", file, 0));
        if (track is not null) block.Parameters.Add(new Parameter("track", track, 0));
        return block;
    }

    [Fact]
    public void The_notes_of_the_file_are_read_in_ticks_and_written_in_bars_and_beats()
    {
        MidiFileNotes notes = MidiFileNotes.Read(project, Midi("assets/tiny.mid"));
        Assert.Equal(120, notes.Ppq);
        Assert.Equal(3, notes.Notes.Count);
        Assert.False(notes.Truncated);
        // the G4 over the bar line stays one note of two beats (the roll of the web cuts it in two pieces with a tie, in ticks)
        Assert.Equal("1:0:1:60:100 1:1:1:64:90 1:3:2:67:80", notes.ToNotesText(4));
        Assert.Equal("1:0:1:60:100 1:1:1:64:90 2:0:2:67:80", notes.ToNotesText(3));   // in 3/4 the G4 starts bar 2
    }

    [Fact]
    public void The_text_reads_back_as_the_same_notes_in_the_roll()
    {
        string text = MidiFileNotes.Read(project, Midi("assets/tiny.mid")).ToNotesText(4);
        (List<RollNote> notes, List<string> unread) = NotesText.Parse(text);
        Assert.Empty(unread);
        Assert.Equal([60, 64, 67], notes.Select(n => n.Pitch));
        Assert.Equal(2, notes[2].Length);
    }

    [Fact]
    public void A_general_midi_file_shows_plain_notes_in_the_roll_and_keeps_channel_and_program_in_the_copy()
    {
        MidiFileNotes notes = MidiFileNotes.Read(project, Midi("assets/gm.mid"));
        string shown = notes.ToNotesText(4, plain: true), copy = notes.ToNotesText(4);
        (List<RollNote> drawn, List<string> unread) = NotesText.Parse(shown);
        Assert.Empty(unread);   // before the fix the roll drew nothing of such a file: every entry had eight fields
        Assert.Equal([36, 40], drawn.Select(n => n.Pitch).Order());
        Assert.Contains("1:0:1:40:100:0:0:33", copy, StringComparison.Ordinal);
        Assert.Contains("1:0:1:36:110:9:128:0", copy, StringComparison.Ordinal);
        Assert.Equal([":0:0:33", ":9:128:0"], notes.ToTake().OrderBy(n => n.Pitch).Reverse().Select(n => n.Extra));
    }

    [Fact]
    public void Chosen_bars_of_a_general_midi_take_keep_channel_and_program()
    {
        IReadOnlyList<ToolNote> take = MidiFileNotes.Read(project, Midi("assets/gm.mid")).ToTake();
        string text = RollTools.WithNotes(string.Empty, 4, TakeReview.Select(take, 0, 1, 4).Notes);
        Assert.Contains("1:0:1:40:100:0:0:33", text, StringComparison.Ordinal);
        Assert.Contains("1:0:1:36:110:9:128:0", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("assets/missing.mid")]
    [InlineData("../outside.mid")]
    [InlineData("C:/Windows/win.ini")]
    public void A_file_that_is_not_a_midi_file_of_the_project_is_refused(string file) =>
        Assert.Throws<AmpleException>(() => MidiFileNotes.Read(project, Midi(file)));

    [Fact]
    public void A_track_that_is_not_there_gives_no_notes()
    {
        Assert.Empty(MidiFileNotes.Read(project, Midi("assets/tiny.mid", "5")).Notes);
        Assert.Equal(3, MidiFileNotes.Read(project, Midi("assets/tiny.mid", "0")).Notes.Count);
    }
}
