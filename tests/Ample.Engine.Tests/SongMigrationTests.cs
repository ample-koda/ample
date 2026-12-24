using Ample.Audio.Midi;
using Ample.Engine.Library;
using Ample.Engine.Midi;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A song from a MIDI file and WAV files of another program, and the sound packs a song needs.</summary>
public sealed class SongMigrationTests : IDisposable
{
    private const int Ppq = 480;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-migration-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static AmpleDocument Parse(string text) => Parser.Parse(text, EngineRig.Spec);

    private static SmfTrack Track(string name, int channel, params int[] pitches) => new([
        new SmfEvent(0, SmfEventKind.Meta, 0, 0, 0, 0x03, System.Text.Encoding.UTF8.GetBytes(name)),
        .. pitches.SelectMany((p, i) => new[]
        {
            new SmfEvent(i * Ppq, SmfEventKind.NoteOn, channel, p, 100, null, []),
            new SmfEvent((i + 1) * Ppq, SmfEventKind.NoteOff, channel, p, 0, null, []),
        }),
        new SmfEvent(pitches.Length * Ppq, SmfEventKind.Meta, 0, 0, 0, 0x2F, []),
    ]);

    private static MigrationMidi Three()
    {
        SmfTrack tempo = new([MidiSongTimeline.TempoEvent(0, 93), MidiSongTimeline.MeterEvent(0, 3, 4), new SmfEvent(0, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])]);
        SmfFile file = new(1, Ppq, [tempo, Track("Bass line", 0, 36, 38, 40), Track("Lead", 1, 60, 64), Track("Beat", 9, 36, 38)]);
        return SongMigration.Read(SmfWriter.Write(file, SmfLimits.Standard), EngineRig.Spec);
    }

    private static byte[] Wav(int rate, int channels, double seconds)
    {
        int data = (int)(rate * seconds) * channels * 2;
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + data);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(data);
        writer.Write(new byte[data]);
        writer.Flush();
        return stream.ToArray();
    }

    [Fact]
    public void The_tracks_with_notes_are_listed_and_get_a_first_choice()
    {
        MigrationMidi midi = Three();
        Assert.Equal(["Bass line", "Lead", "Beat"], midi.Tracks.Select(t => t.Name));
        Assert.Equal([3, 2, 2], midi.Tracks.Select(t => t.Notes));
        Assert.Equal(["bass", "synth", "drums"], SongMigration.FirstChoices(midi, []).Select(c => c.Instrument));
        Assert.Equal(["bass", SongMigration.NotesOnly, "drums"], SongMigration.FirstChoices(midi, ["lead"]).Select(c => c.Instrument));   // the sound of the track goes before its notes
    }

    [Fact]
    public void The_song_has_the_tempo_a_line_per_track_one_mixer_and_no_error()
    {
        MigrationMidi midi = Three();
        MigrationResult made = SongMigration.Make("My \"old\" song", 7, midi, "assets/old/notes.mid", SongMigration.FirstChoices(midi, []),
            [new MigrationAudio("Voice", "assets/old/voice.wav", 5)], Parse, EngineRig.Spec);
        Assert.Null(made.Problem);
        AmpleDocument doc = Parse(made.Song!);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(93, doc.Project!.Tempo);
        Assert.Equal(4, made.Lines.Count);
        Assert.Single(doc.Blocks, b => b.Type == "mixer");
        Assert.Single(doc.Blocks, b => b.Type == "master");
        Assert.Single(doc.Blocks, b => b.Type == "import-audio");
        Assert.StartsWith("composition \"My old song\"", made.Song, StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_sixteen_lines_go_through_groups_of_sixteen()
    {
        MigrationAudio[] audio = [.. Enumerable.Range(1, 20).Select(i => new MigrationAudio("t" + i, $"assets/t{i}.wav", 2))];
        MigrationResult made = SongMigration.Make("big", 1, null, null, [], audio, Parse, EngineRig.Spec);
        Assert.Null(made.Problem);
        Assert.Equal(3, Parse(made.Song!).Blocks.Count(b => b.Type == "mixer"));
    }

    [Fact]
    public void Nothing_too_much_and_an_unknown_track_are_refused_with_a_reason()
    {
        Assert.NotNull(SongMigration.Make("x", 1, null, null, [], [], Parse, EngineRig.Spec).Problem);
        MigrationAudio[] many = [.. Enumerable.Range(0, SongMigration.MaxLines + 1).Select(i => new MigrationAudio("a" + i, "a.wav", 1))];
        Assert.NotNull(SongMigration.Make("x", 1, null, null, [], many, Parse, EngineRig.Spec).Problem);
        MigrationResult unknown = SongMigration.Make("x", 1, Three(), "a.mid", [new MigrationChoice(77, "synth")], [], Parse, EngineRig.Spec);
        Assert.Null(unknown.Song);
        Assert.Contains("77", unknown.Problem, StringComparison.Ordinal);
        Assert.Throws<SmfFormatException>(() => SongMigration.Read("not midi"u8, EngineRig.Spec));
    }

    [Fact]
    public void The_length_of_a_wav_comes_from_its_header()
    {
        using MemoryStream good = new(Wav(48_000, 2, 1.5));
        (double seconds, int rate) = SongMigration.LengthOf(good)!.Value;
        Assert.Equal(1.5, seconds, 6);
        Assert.Equal(48_000, rate);
        using MemoryStream text = new("this is no wav file at all"u8.ToArray());
        Assert.Null(SongMigration.LengthOf(text));
        using MemoryStream cut = new(Wav(44_100, 1, 1)[..30]);
        Assert.Null(SongMigration.LengthOf(cut));
    }

    [Fact]
    public void A_pack_that_is_not_here_is_named_with_its_blocks_and_an_unknown_one_cannot_be_fetched()
    {
        const string song = "composition \"p\" { ample 4  tempo 120  master-seed 1 }\n"
            + "drums a at 1 for 1 {\n  kit pack:free/no-such-pack-in-the-world/kit\n  pattern beat-A\n}\n"
            + "drums b at 1 for 1 disabled {\n  kit pack:free/another-that-is-off/kit\n  pattern beat-A\n}\n"
            + "drums c at 1 for 1 {\n  kit ample-circuit   # pack:free/only-in-a-comment/kit\n  pattern beat-A\n}\n";
        PackNeed need = Assert.Single(PackNeeds.Missing(Parse(song), EngineRig.Spec, null, folder));
        Assert.Equal("no-such-pack-in-the-world", need.Id);
        Assert.False(need.Known);
        Assert.Equal(["a"], need.Blocks);
        string without = PackNeeds.Without(song, Parse, need.Blocks);
        Assert.Empty(PackNeeds.Missing(Parse(without), EngineRig.Spec, null, folder));
    }

    [Fact]
    public void The_demo_song_plays_without_any_sound_pack()
    {
        string demo = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec", "demo", "demo.amplet"));
        Assert.Empty(PackNeeds.Missing(Parse(demo), EngineRig.Spec, null, folder));
    }
}
