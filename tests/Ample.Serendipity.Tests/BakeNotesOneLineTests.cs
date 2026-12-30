using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Plain notes and a bake from the Studio on a clip that stands on one line: what stands after the notes stays, and the song still loads.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class BakeNotesOneLineTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100 1:1:1:62:100 }\n"
        + "midi-clip b { notes a.notes |> transpose(+3); bars 1; sustain 64 }\n";

    // the edits of the Studio work with the lines of a block, as those of the web do behind SongEdits.Run: the edit gets the song with its blocks over several lines
    [Fact]
    public void An_edit_of_the_Studio_gets_the_blocks_over_several_lines_and_one_that_changes_nothing_leaves_the_song_as_it_is() => TrackerStudioRig.Run([], rig =>
    {
        System.IO.File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            string? seen = null;
            song.EditSong((text, context) => { seen = text; return SongEditResult.Of(text); }, "nothing");
            Assert.Contains("midi-clip b {\n", seen, StringComparison.Ordinal);
            Assert.Equal(Song, song.Text);
            SongEditResult? made = song.EditSong((text, context) => SongEditResult.Of(text.Replace("sustain 64", "sustain 65", StringComparison.Ordinal)), "sustain");
            Assert.NotNull(made);
            Assert.Contains("midi-clip a at 1 for 1 { notes 1:0:1:60:100 1:1:1:62:100 }\n", song.Text, StringComparison.Ordinal);   // not touched: still on its line
            Assert.Equal("65", rig.Session.Parse(song.Text).Blocks.Single(b => b.Name == "b").Parameters.Single(p => p.Name == "sustain").Value);
        }
        finally
        {
            song.Close();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_clip_keeps_what_stands_after_its_notes(bool detach) => TrackerStudioRig.Run([], rig =>
    {
        System.IO.File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            song.BakeNotes("b", detach);
            Assert.NotEqual(Song, song.Text);
            Assert.Contains("1:0:1:63:100", song.Text, StringComparison.Ordinal);
            AmpleDocument doc = rig.Session.Parse(song.Text);
            Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
            BlockNode b = doc.Blocks.Single(x => x.Name == "b");
            Assert.Equal("1", b.Parameters.Single(p => p.Name == "bars").Value);
            Assert.Equal("64", b.Parameters.Single(p => p.Name == "sustain").Value);
        }
        finally
        {
            song.Close();
        }
    });
}
