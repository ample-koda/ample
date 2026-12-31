using System.IO;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The key of the piano roll sounds like the instrument that plays the roll's notes (owner 2026-12-07): its live twin plays one note, per instrument kind; an
/// instrument without a twin (a sampler 2.0 that reads its choke input; one with zones alone has a twin since ID15) gets the plain tone and says why. Before, every instrument but a General MIDI one was a plain tone.
/// </summary>
public sealed class RollAuditionTests : IAsyncLifetime
{
    private const string Song = """
        composition "roll audition" { ample 1  tempo 120  master-seed 7 }

        midi-clip keys at 1 for 1 {
          notes 1:0:1:60:100
        }

        synth lead {
          from keys.notes -> notes
        }

        bass low {
          from keys.notes -> notes
        }

        piano grand {
          from keys.notes -> notes
        }

        sampler hit {
          file hit.wav
          root 60
          from keys.notes -> notes
        }

        mixer mix {
          from lead.audio -> audio1
          from low.audio -> audio2
          from grand.audio -> audio3
          from hit.audio -> audio4
        }

        master out {
          from mix.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-roll-audition-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        short[] hit = [.. Enumerable.Range(0, 44100).Select(i => (short)(((i * 37 % 4000) - 2000) * 6 * (44100 - i) / 44100))];
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "hit.wav"), Ample.Audio.Engine.Wav.Encode(hit, 44100));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("lead", "synth")]
    [InlineData("low", "bass")]
    [InlineData("grand", "piano")]
    [InlineData("hit", "sampler")]
    public void A_key_plays_the_twin_of_the_instrument_that_reads_the_notes(string name, string kind)
    {
        // the roll shows the clip; each instrument in turn is the only one that reads it
        AmpleDocument doc = session!.Parse(Only(name));
        Assert.Equal(name, RollAudition.InstrumentOf(doc, "keys")!.Name);
        RollAudition.Voice voice = RollAudition.For(session.Spec, session.ProjectRoot, doc, "keys", 64, 100, 44100);
        Assert.True(voice.Twin is not null, voice.Why);
        Assert.Equal(kind, voice.Twin!.BlockType);
        short[] heard = Left(RollAudition.Wav(voice.Twin, 44100));
        Assert.True(heard.Max(s => Math.Abs((int)s)) > 300, $"{kind}: the note sounds");
    }

    [Fact]
    public async Task The_audition_of_a_synth_is_the_build_of_that_note()
    {
        string song = Only("lead");
        AmpleDocument doc = session!.Parse(song);
        RollAudition.Voice voice = RollAudition.For(session.Spec, session.ProjectRoot, doc, "keys", 60, 100, 44100);
        short[] heard = Left(RollAudition.Wav(voice.Twin!, 44100));
        (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, song, "lead");
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using MemoryStream copy = new();
        await wav.CopyToAsync(copy);
        short[] built = Left(copy.ToArray());
        int frames = Math.Min(heard.Length, built.Length);
        Assert.True(frames > 22050);
        Assert.Equal(built.AsSpan(0, frames).ToArray(), heard.AsSpan(0, frames).ToArray());
    }

    // an older song: the drum is louder than full scale, which ample 2 cut and ample 4 keeps
    private const string OldDrum = """
        composition "old drum" { ample 2  tempo 120  master-seed 7 }

        midi-clip keys at 1 for 1 {
          notes 1:0:1:38:100
        }

        drum-voice beat {
          voice snare { preset 909-snare  level 4 dB }
          from keys.notes -> notes
        }

        master out {
          from beat.audio -> audio
        }
        """;

    // Pins: the roll and the value play took the song as it is written, so an older song was heard there with the defaults of now and not as its build
    [Fact]
    public async Task The_audition_of_an_older_song_is_the_first_hit_of_its_build()
    {
        AmpleDocument written = session!.Parse(OldDrum), played = AmpleVersions.ForBuild(written);
        int rate = Ample.Engine.Engine.BuildEngine.Clock(played).Rate;
        short[] Heard(AmpleDocument doc)
        {
            RollAudition.Voice voice = RollAudition.For(session!.Spec, session.ProjectRoot, doc, "keys", 38, 100, rate);
            Assert.True(voice.Twin is not null, voice.Why);
            return Left(RollAudition.Wav(voice.Twin!, rate));
        }

        (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, OldDrum, "beat");
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using MemoryStream copy = new();
        await wav.CopyToAsync(copy);
        short[] built = Left(copy.ToArray()), heard = Heard(played), asWritten = Heard(written);
        int frames = Math.Min(heard.Length, built.Length);
        Assert.True(frames > rate / 4);
        Assert.Equal(built.AsSpan(0, frames).ToArray(), heard.AsSpan(0, frames).ToArray());
        Assert.False(built.AsSpan(0, frames).SequenceEqual(asWritten.AsSpan(0, Math.Min(frames, asWritten.Length))), "both readings sound the same: this song shows nothing");
    }

    // the note steps on the way are blocks of the older song too: ample 1 kept a note of a 5/4 bar inside four beats
    [Fact]
    public void The_notes_of_an_older_song_go_through_its_steps_as_its_build_reads_them()
    {
        string song = Through("quantize grid {\n  grid 1/16\n").Replace("tempo 120", "tempo 120  meter 5/4", StringComparison.Ordinal);
        AmpleDocument written = session!.Parse(song);
        double Start(AmpleDocument doc)
        {
            RollAudition.Route route = RollAudition.RouteOf(doc, "keys", session!.Spec)!;
            Assert.Equal(["grid"], route.Steps.Select(s => s.Name));
            byte[] notes = RollClipNotes.Through(session.Spec, session.ProjectRoot, doc, route.Steps, RollClipNotes.Json([new ToolNote(4.5, 0.25, 60, 100)], 5), 44100, 1);
            return System.Text.Json.JsonDocument.Parse(notes).RootElement.GetProperty("notes")[0].GetProperty("beat").GetDouble();
        }

        // a step reads the version of its block, carried or as written; the same song of ample 2 has the whole bar of five beats
        AmpleDocument two = session.Parse(song.Replace("ample 1", "ample 2", StringComparison.Ordinal));
        Assert.Equal((3.999, 3.999, 4.5), (Start(AmpleVersions.ForBuild(written)), Start(written), Start(AmpleVersions.ForBuild(two))));
    }

    // the clip is in 4/4 for two bars and then in 5/4: a note of the fifth beat of its third bar stays there, as in the build
    [Fact]
    public void A_note_step_counts_a_later_meter_as_the_build_does()
    {
        AmpleDocument doc = session!.Parse(Through("quantize grid {\n  grid 1/16\n")
            .Replace("ample 1", "ample 2", StringComparison.Ordinal)
            .Replace("tempo 120", "tempo 120  meter 5/4 at 3", StringComparison.Ordinal)
            .Replace("at 1 for 1", "at 1 for 4", StringComparison.Ordinal));
        RollAudition.Route route = RollAudition.RouteOf(doc, "keys", session.Spec)!;
        ClipBars bars = ClipBars.Of(doc.Project, 1);
        byte[] notes = RollClipNotes.Through(session.Spec, session.ProjectRoot, doc, route.Steps, RollClipNotes.Json([new ToolNote(12.5, 0.25, 60, 100)], bars), 44100, 3);
        System.Text.Json.JsonElement note = System.Text.Json.JsonDocument.Parse(notes).RootElement.GetProperty("notes")[0];
        Assert.Equal((3, 4.5), (note.GetProperty("bar").GetInt32(), note.GetProperty("beat").GetDouble()));

        // bars of one length for the live voice: the same place, four beats to a bar
        System.Text.Json.JsonElement placed = System.Text.Json.JsonDocument.Parse(RollClipNotes.Placed(notes, bars, q => q, 4)).RootElement.GetProperty("notes")[0];
        Assert.Equal((4, 0.5), (placed.GetProperty("bar").GetInt32(), placed.GetProperty("beat").GetDouble()));
    }

    // a word that keeps the old sound stands in no line of the text: without it in the name of the sound the first reading would stay
    [Fact]
    public void The_name_of_a_kept_sound_has_the_words_of_an_older_song()
    {
        AmpleDocument written = session!.Parse(OldDrum);
        string Name(AmpleDocument doc) => RollAudition.Key(doc, RollAudition.RouteOf(doc, "keys", session!.Spec)!, session.ProjectRoot, 38, 44100);
        Assert.NotEqual(Name(written), Name(AmpleVersions.ForBuild(written)));
        Assert.Contains("voice-peaks ample-legacy-v0.3.2", Name(AmpleVersions.ForBuild(written)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_sampler_2_that_reads_its_choke_input_has_no_twin_and_says_why()
    {
        string song = Only("hit").Replace("  file hit.wav\n  root 60\n", "  zone 1 { file hit.wav  keys 0-127  root 60 }\n  from keys.notes -> choke\n  choke { }\n", StringComparison.Ordinal);
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = session!.Parse(song);
        Assert.NotEmpty(doc.Blocks.Single(b => b.Name == "hit").Sections);
        RollAudition.Voice voice = RollAudition.For(session!.Spec, session.ProjectRoot, doc, "keys", 60, 100, 44100);
        Assert.Null(voice.Twin);
        Assert.Equal("hit", voice.Block?.Name);
        Assert.Contains("choke input", voice.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clip_that_no_instrument_reads_has_no_voice()
    {
        AmpleDocument doc = session!.Parse("composition \"x\" { ample 1  tempo 120 }\n\nmidi-clip keys at 1 for 1 {\n  notes 1:0:1:60:100\n}\n");
        Assert.Null(RollAudition.For(session.Spec, session.ProjectRoot, doc, "keys", 60, 100, 44100).Twin);
    }

    [Fact]
    public void An_edit_of_the_roll_keeps_the_sound_and_an_edit_of_the_instrument_makes_a_new_one()
    {
        // review of #2045: the kept sounds were cleared on every parse, so the first key after any roll edit was silent while it rendered again
        string song = Only("lead");
        string before = KeyOf(song);
        Assert.Equal(before, KeyOf(song.Replace("notes 1:0:1:60:100", "notes 1:0:1:60:100 1:2:1:67:90", StringComparison.Ordinal)));
        Assert.Equal(before, KeyOf("# a line above shifts every block\n" + song));
        Assert.NotEqual(before, KeyOf(song.Replace("synth lead {\n", "synth lead {\n  cutoff 900\n", StringComparison.Ordinal)));
        Assert.NotEqual(before, KeyOf(song.Replace("tempo 120", "tempo 90", StringComparison.Ordinal)));
        Assert.NotEqual(before, KeyOf(song, 61));
    }

    [Fact]
    public async Task A_new_recording_of_the_sample_makes_a_new_sound()
    {
        // review 2 of #2045: the key named the sampler's lines only, so a re-recorded hit.wav kept the old sound
        string song = Only("hit");
        string before = KeyOf(song);
        Assert.Equal(before, KeyOf(song));
        string path = Path.Combine(session!.ProjectRoot, "hit.wav");
        byte[] wav = await File.ReadAllBytesAsync(path);
        wav[^1] ^= 0x55;   // the same size, other bytes
        await File.WriteAllBytesAsync(path, wav);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(5));
        Assert.NotEqual(before, KeyOf(song));
    }

    [Fact]
    public void A_key_behind_a_transpose_plays_the_transposed_note_and_a_chord_step_plays_the_chord()
    {
        // review of #2045: only an instrument that read the clip directly was found; review 2: the key played its own pitch, the web roll applies the steps
        string song = Through("transpose up {\n  semitones 12\n");
        AmpleDocument doc = session!.Parse(song);
        Assert.Null(RollAudition.InstrumentOf(doc, "keys"));
        RollAudition.Route route = RollAudition.RouteOf(doc, "keys", session.Spec)!;
        Assert.Equal("lead", route.Instrument.Name);
        Assert.Equal(["up"], route.Steps.Select(s => s.Name));
        Assert.Equal([72], Pitches(RollAudition.Notes(session.Spec, session.ProjectRoot, doc, route.Steps, 60, 100, 44100)));

        // the audition behind the step is the audition of the note an octave up straight into the synth
        short[] stepped = Left(RollAudition.Wav(RollAudition.For(session.Spec, session.ProjectRoot, doc, "keys", 60, 100, 44100).Twin!, 44100));
        short[] straight = Left(RollAudition.Wav(RollAudition.For(session.Spec, session.ProjectRoot, session.Parse(Only("lead")), "keys", 72, 100, 44100).Twin!, 44100));
        Assert.Equal(straight, stepped);

        AmpleDocument chord = session.Parse(Through("chord triad {\n  type minor\n"));
        RollAudition.Route chordRoute = RollAudition.RouteOf(chord, "keys", session.Spec)!;
        Assert.Equal([60, 63, 67], Pitches(RollAudition.Notes(session.Spec, session.ProjectRoot, chord, chordRoute.Steps, 60, 100, 44100)).Order());
        Assert.NotEqual(KeyOf(Through("chord triad {\n  type minor\n")), KeyOf(Through("chord triad {\n  type major\n")));
    }

    // the clip feeds the synth through one note step (its header and first lines given)
    private static string Through(string step) => Only("lead").Replace("synth lead {\n  from keys.notes -> notes\n",
        step + "  from keys.notes -> notes\n}\n\nsynth lead {\n  from " + step.Split(' ')[1] + ".notes -> notes\n", StringComparison.Ordinal);

    private string KeyOf(string song, int pitch = 60)
    {
        AmpleDocument doc = session!.Parse(song);
        return RollAudition.Key(doc, RollAudition.RouteOf(doc, "keys", session.Spec)!, session.ProjectRoot, pitch, 44100);
    }

    private static int[] Pitches(byte[] notes) =>
        [.. System.Text.Json.JsonDocument.Parse(notes).RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("pitch").GetInt32())];

    private static readonly string[] Instruments = ["lead", "low", "grand", "hit"];

    // the song with one instrument reading the clip: the others read nothing
    private static string Only(string name)
    {
        string song = Song;
        const string Feed = "  from keys.notes -> notes\n";
        foreach (string other in Instruments.Where(n => n != name))
        {
            int head = song.IndexOf(BlockHead(other), StringComparison.Ordinal);
            song = song.Remove(song.IndexOf(Feed, head, StringComparison.Ordinal), Feed.Length);
        }

        return song;
    }

    private static string BlockHead(string name) => name switch
    {
        "lead" => "synth lead {",
        "low" => "bass low {",
        "grand" => "piano grand {",
        _ => "sampler hit {",
    };

    private static short[] Left(byte[] wav)
    {
        using WaveFileReader reader = new(new MemoryStream(wav));
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        short[] left = new short[got / (2 * channels)];
        for (int f = 0; f < left.Length; f++) left[f] = BitConverter.ToInt16(bytes, f * channels * 2);
        return left;
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
