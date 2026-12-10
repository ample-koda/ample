using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>V1: what the MIDI viewer reads from a file.</summary>
public sealed class MidiDocumentTests
{
    [Fact]
    public void All_tracks_and_the_playing_track_are_listed_with_the_details()
    {
        string root = Directory.CreateTempSubdirectory("ample-midi-").FullName;
        try
        {
            // a format 0 file at 96 ticks per quarter with one middle C of one beat
            byte[] file =
            [
                0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
                0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 12, 0, 0x90, 60, 100, 96, 0x80, 60, 0, 0, 0xFF, 0x2F, 0,
            ];
            File.WriteAllBytes(Path.Combine(root, "one.mid"), file);
            MidiOverview overview = MidiOverview.Read(root, "one.mid");
            Assert.Equal(2, overview.Tracks.Count);
            Assert.Equal("1:0:1:60:100", overview.Tracks[0].Notes.ToNotesText(4));
            Assert.Contains("one.mid", overview.Details, StringComparison.Ordinal);
            Assert.ThrowsAny<Exception>(() => MidiOverview.Read(root, "../one.mid"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
