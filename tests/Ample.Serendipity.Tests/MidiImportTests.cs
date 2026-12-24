using System.IO;
using System.Text;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>B7 (a dropped sound becomes a block named after the file, copied into a folder of the person's choice) and the MIDI import (one midi block per track).</summary>
public sealed class MidiImportTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private const string EmptySong = "composition \"t\" { ample 1  tempo 100  master-seed 1 }\n";

    private static SmfEvent Meta(long tick, byte type, byte[] payload) => new(tick, SmfEventKind.Meta, 0, 0, 0, type, payload);

    private static SmfEvent Note(long tick, int channel, int pitch, bool on) => new(tick, on ? SmfEventKind.NoteOn : SmfEventKind.NoteOff, channel, pitch, on ? 100 : 0, null, []);

    // a format 1 file: a tempo track (90 BPM, 3/4), a named piano track of 3 notes over 2 bars, a drum track of 1 note and a track with only a name
    private static byte[] File3()
    {
        SmfTrack tempo = new([Meta(0, 0x51, [0x0A, 0x2C, 0x2A]), Meta(0, 0x58, [3, 2, 24, 8]), Meta(0, 0x2F, [])]);
        SmfTrack piano = new([
            Meta(0, 0x03, Encoding.ASCII.GetBytes("Grand Piano!")),
            new SmfEvent(0, SmfEventKind.ProgramChange, 0, 0, 0, null, []),
            Note(0, 0, 60, true), Note(480, 0, 60, false), Note(480, 0, 62, true), Note(960, 0, 62, false), Note(2400, 0, 64, true), Note(2880, 0, 64, false),
            Meta(2880, 0x2F, []),
        ]);
        SmfTrack drums = new([Meta(0, 0x03, Encoding.ASCII.GetBytes("../../evil\\path")), Note(0, 9, 36, true), Note(120, 9, 36, false), Meta(120, 0x2F, [])]);
        SmfTrack empty = new([Meta(0, 0x03, Encoding.ASCII.GetBytes("Words")), Meta(0, 0x2F, [])]);
        return SmfWriter.Write(new SmfFile(1, 480, [tempo, piano, drums, empty]), SmfLimits.Standard);
    }

    [Fact]
    public void The_preview_lists_every_track_with_its_name_instrument_notes_and_bars()
    {
        MidiImportInfo info = MidiImport.Read(File3());

        Assert.Equal(4, info.Tracks.Count);
        Assert.Equal(90, info.Tempo);
        Assert.Equal((3, 4), (info.MeterTop, info.MeterBottom));
        Assert.Equal(("Grand Piano!", "Acoustic Grand Piano", 3, 2), (info.Tracks[1].Name, info.Tracks[1].Instrument, info.Tracks[1].Notes, info.Tracks[1].Bars));
        Assert.Equal(("Drums", 1), (info.Tracks[2].Instrument, info.Tracks[2].Notes));
        Assert.Equal("Track 0", info.Tracks[0].Name);
        Assert.Equal([1, 2], MidiImport.DefaultTracks(info));   // the tempo track and the words-only track play nothing
    }

    [Fact]
    public void A_file_that_is_not_midi_is_refused_with_a_format_error()
    {
        Assert.Throws<SmfFormatException>(() => MidiImport.Read("RIFF....WAVE"u8));
        byte[] good = File3();
        Assert.Throws<SmfFormatException>(() => MidiImport.Read(good.AsSpan(0, good.Length - 6)));
    }

    [Fact]
    public void The_import_makes_one_midi_block_per_track_named_after_it_and_a_track_name_is_never_a_path()
    {
        MidiImportInfo info = MidiImport.Read(File3());
        (string? text, IReadOnlyList<string> blocks, string? error) = MidiImport.Apply(
            Parse(EmptySong), Spec, EmptySong, "assets/midi/song.mid", info, [2, 1], takeTiming: false, Parse, 100, 100);

        Assert.True(error is null, error);
        Assert.NotNull(text);
        Assert.Equal(["Grand-Piano", "evil-path"], blocks);   // in track order; the track name "../../evil\path" is only ever a name
        AmpleDocument doc = Parse(text);
        BlockNode piano = doc.Blocks.Single(b => b.Name == "Grand-Piano");
        Assert.Equal("midi", piano.Type);
        Assert.Equal("assets/midi/song.mid", piano.Parameters.Single(p => p.Name == "file").Value.Trim('"'));
        Assert.Equal("1", piano.Parameters.Single(p => p.Name == "track").Value);
        Assert.Equal("2", piano.Parameters.Single(p => p.Name == "bars").Value);
        Assert.Contains("tempo 100", text, StringComparison.Ordinal);   // the song kept its timing
    }

    [Fact]
    public void An_empty_song_takes_the_tempo_and_meter_of_the_file()
    {
        MidiImportInfo info = MidiImport.Read(File3());
        Assert.True(MidiImport.IsEmptySong(Parse(EmptySong)));
        (string? text, _, string? error) = MidiImport.Apply(Parse(EmptySong), Spec, EmptySong, "a.mid", info, [1], takeTiming: true, Parse, 0, 0);
        Assert.True(error is null, error);
        Assert.NotNull(text);
        Assert.StartsWith("composition \"t\" { ample 1  tempo 90  meter 3/4  master-seed 1 }", text, StringComparison.Ordinal);
        Assert.Equal(90, Parse(text).Project!.Tempo);
    }

    [Fact, Trait("Tracker", "T-19")]
    public void The_changes_of_a_file_come_along_when_asked_and_the_bars_are_those_of_the_song()
    {
        // 120 bpm, 4/4, a file of four bars of 3/4 from bar 2 on, faster there
        SmfTrack tempo = new([Meta(0, 0x51, [0x07, 0xA1, 0x20]), Meta(1920, 0x58, [3, 2, 24, 8]), Meta(1920, 0x51, [0x06, 0x1A, 0x80]), Meta(1920, 0x2F, [])]);
        SmfTrack notes = new([Note(0, 0, 60, true), Note(1920 + (4 * 1440), 0, 60, false), Meta(1920 + (4 * 1440), 0x2F, [])]);
        MidiImportInfo info = MidiImport.Read(SmfWriter.Write(new SmfFile(1, 480, [tempo, notes]), SmfLimits.Standard), Spec);
        Assert.Equal(2, info.Changes);
        string song = EmptySong.Replace("ample 1", "ample 4", StringComparison.Ordinal);
        (string? text, _, string? error) = MidiImport.Apply(Parse(song), Spec, song, "a.mid", info, [1], takeTiming: true, Parse, 0, 0, keepChanges: true);
        Assert.True(error is null, error);
        AmpleDocument doc = Parse(text!);
        Assert.Equal(["meter 3/4 at 2", "tempo 150 at 2"], doc.Project!.Timeline!.Entries.Select(e => e.ToString()));
        Assert.Equal("5", Assert.Single(doc.Blocks).Parameters.Single(p => p.Name == "bars").Value);
        (text, _, _) = MidiImport.Apply(Parse(song), Spec, song, "a.mid", info, [1], takeTiming: true, Parse, 0, 0);
        Assert.Null(Parse(text!).Project!.Timeline);
    }

    [Fact]
    public void Importing_twice_gives_free_names()
    {
        MidiImportInfo info = MidiImport.Read(File3());
        (string? once, _, _) = MidiImport.Apply(Parse(EmptySong), Spec, EmptySong, "a.mid", info, [1], false, Parse, 0, 0);
        (string? twice, IReadOnlyList<string> blocks, string? error) = MidiImport.Apply(Parse(once!), Spec, once!, "a.mid", info, [1], false, Parse, 0, 0);
        Assert.True(error is null, error);
        Assert.NotNull(twice);
        Assert.Equal(["Grand-Piano-2"], blocks);
    }

    [Fact]
    public void No_track_chosen_is_refused()
    {
        MidiImportInfo info = MidiImport.Read(File3());
        Assert.NotNull(MidiImport.Apply(Parse(EmptySong), Spec, EmptySong, "a.mid", info, [], false, Parse, 0, 0).Error);
    }

    [Theory]
    [InlineData("kick.wav", "audio", "kick")]
    [InlineData("My Kick (final).wav", "audio", "My-Kick-final")]
    [InlineData("01 intro.wav", "audio", "audio-01-intro")]
    [InlineData("...wav", "audio", "audio")]
    [InlineData("D:\\work\\x\\loop.wav", "audio", "loop")]
    [InlineData("../../x/../beat.mid", "midi", "beat")]
    public void A_block_name_from_a_file_is_valid(string file, string fallback, string expected) => Assert.Equal(expected, FileBlocks.BlockNameForFile(file, fallback, new HashSet<string>()));

    [Fact]
    public void A_taken_block_name_gets_a_number_and_a_long_name_is_cut()
    {
        Assert.Equal("kick-3", FileBlocks.BlockNameForFile("kick.wav", "audio", new HashSet<string> { "kick", "kick-2" }));
        string longName = FileBlocks.BlockNameForFile(new string('a', 100) + ".wav", "audio", new HashSet<string> { new string('a', FileBlocks.MaxName) });
        Assert.Equal(FileBlocks.MaxName, longName.Length);
        Assert.EndsWith("-2", longName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(8.0, 120, 4, 4)]     // 16 beats
    [InlineData(8.1, 120, 4, 5)]
    [InlineData(0, 120, 4, 1)]
    [InlineData(double.NaN, 120, 4, 1)]
    [InlineData(1e9, 120, 4, 256)]
    public void A_sound_fills_whole_bars(double seconds, double tempo, double beats, int bars) => Assert.Equal(bars, FileBlocks.BarsOf(seconds, tempo, beats));

    [Fact]
    public void The_copy_folders_are_the_kind_the_song_and_the_project_each_once()
    {
        FileKindInfo audio = FileKinds.All.Single(k => k.Id == "audio");
        Assert.Equal(["assets/audio", "songs", string.Empty], FileBlocks.CopyFolders(audio, "songs"));
        Assert.Equal(["assets/audio", string.Empty], FileBlocks.CopyFolders(audio, string.Empty));
    }

    [Theory]
    [InlineData("samples", "samples/kick.wav")]
    [InlineData("", "kick.wav")]
    [InlineData("/samples/", "samples/kick.wav")]
    public void A_copy_goes_into_the_chosen_folder(string folder, string expected)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-b7-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        try
        {
            FileKindInfo audio = FileKinds.All.Single(k => k.Id == "audio");
            Assert.Equal(expected, FilePickerCopy.Plan(new PhysicalFileSystem(), root, audio, "kick.wav", folder)?.Relative);
            Assert.Equal("assets/audio/kick.wav", FilePickerCopy.Plan(new PhysicalFileSystem(), root, audio, "kick.wav")?.Relative);   // no choice: the kind's folder
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("a/../../outside")]
    [InlineData("..\\outside")]
    [InlineData(".ample")]
    [InlineData("./.ample")]
    [InlineData(".AMPLE")]
    [InlineData("C:/Windows")]
    public void A_chosen_folder_outside_the_project_or_private_is_refused(string folder)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-b7-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            FileKindInfo audio = FileKinds.All.Single(k => k.Id == "audio");
            Assert.Null(FilePickerCopy.Plan(new PhysicalFileSystem(), root, audio, "kick.wav", folder));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
