using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Convert to amplet: the song and the sequence a MIDI file gives.</summary>
public sealed class MidiConvertTests
{
    // 3/4 at 100 BPM (600000 microseconds), program 33, one middle C of one beat
    private static readonly byte[] Waltz =
    [
        0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
        0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 30,
        0, 0xFF, 0x51, 3, 0x09, 0x27, 0xC0, 0, 0xFF, 0x58, 4, 3, 2, 24, 8, 0, 0xC0, 33, 0, 0x90, 60, 100, 96, 0x80, 60, 0, 0, 0xFF, 0x2F, 0,
    ];

    [Fact]
    public void A_tempo_change_still_gives_rows_that_can_be_read()
    {
        // 120 BPM, after one beat 90 BPM (666667 microseconds: no common divisor with 500000), then a note
        byte[] changing =
        [
            0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0,
            0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 28,
            0, 0xFF, 0x51, 3, 0x07, 0xA1, 0x20, 0x83, 0x60, 0xFF, 0x51, 3, 0x0A, 0x2C, 0x2B, 0, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0, 0xFF, 0x2F, 0,
        ];
        string sequence = MidiConvert.Make(changing, "change", "change.ampleseq").Score.SequenceText;
        Assert.Contains("ppq=960000", sequence, StringComparison.Ordinal);
        string row = sequence.Split('\n').First(l => l.StartsWith("  ", StringComparison.Ordinal)).Trim();
        string notes = row[(row.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        Assert.True(Ample.Language.NoteSemantics.TryRead(notes, 960_000, 0, out List<Ample.Language.SemNote> read));
        Assert.Equal(1_000_000, read.Single().Start);   // one beat in
        Assert.InRange(read.Single().Length, 1_333_330, 1_333_340);   // a quarter at 90 BPM is 4/3 beat at 120
    }

    [Fact]
    public void The_song_has_the_tempo_the_meter_the_instrument_and_a_mix_and_master()
    {
        string root = Directory.CreateTempSubdirectory("ample-conv-").FullName;
        try
        {
            (string path, MidiSong made) = MidiConvert.Write(root, string.Empty, "My \"waltz\"", Waltz);
            Assert.Equal("3/4", made.Meter);
            Assert.Contains("vol=3 pan=0", made.Score.SequenceText, StringComparison.Ordinal);
            Assert.Contains("tempo 100  meter 3/4", made.Song, StringComparison.Ordinal);
            Assert.Contains("program=33", made.Score.SequenceText, StringComparison.Ordinal);
            AmpleDocument song = Parser.Parse(File.ReadAllText(Path.Combine(root, path)), SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData());
            Assert.DoesNotContain(song.Diagnostics, d => d.Severity == Severity.Error);
            Assert.Equal(["band", "mix", "out"], song.Blocks.Select(b => b.Name));
            (string second, _) = MidiConvert.Write(root, string.Empty, "My \"waltz\"", Waltz);
            Assert.NotEqual(path, second);
            Assert.ThrowsAny<Exception>(() => MidiConvert.Write(root, "../elsewhere", "x", Waltz));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
