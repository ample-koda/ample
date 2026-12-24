using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Engine.Midi;

/// <summary>A track of the MIDI file as the assistant shows it.</summary>
/// <param name="Index">The zero-based number of the track.</param>
/// <param name="Name">Its name, cleaned to text, or "Track N".</param>
/// <param name="Notes">How many notes it plays.</param>
/// <param name="Drums">Whether it plays on the drum channel.</param>
/// <param name="LastTick">The tick where its last note ends.</param>
public sealed record MigrationTrack(int Index, string Name, int Notes, bool Drums, long LastTick);

/// <summary>What a MIDI file brings: its tracks with notes, its tempo and its meter.</summary>
/// <param name="Tracks">The tracks that play notes.</param>
/// <param name="Timeline">The tempos and meters.</param>
/// <param name="TicksPerQuarter">The ticks of a quarter note.</param>
public sealed record MigrationMidi(IReadOnlyList<MigrationTrack> Tracks, MidiSongTimeline Timeline, int TicksPerQuarter);

/// <summary>An audio track that was exported from the other program.</summary>
/// <param name="Name">The name of the file without its extension.</param>
/// <param name="Path">Where it is (or will be) in the project.</param>
/// <param name="Seconds">How long it lasts.</param>
public sealed record MigrationAudio(string Name, string Path, double Seconds);

/// <summary>What a track of the MIDI file becomes.</summary>
/// <param name="Track">The number of the track.</param>
/// <param name="Instrument">One of <see cref="SongMigration.Instruments"/>, or <see cref="SongMigration.NotesOnly"/> for the notes without a sound.</param>
public sealed record MigrationChoice(int Track, string Instrument);

/// <summary>A song that was made from exported tracks.</summary>
/// <param name="Song">The text, or null.</param>
/// <param name="Lines">The blocks that go into the mixer, in its order.</param>
/// <param name="Notes">What the person should know, a sentence each.</param>
/// <param name="Problem">Why there is no song, or null.</param>
public sealed record MigrationResult(string? Song, IReadOnlyList<string> Lines, IReadOnlyList<string> Notes, string? Problem);

/// <summary>
/// Brings a song from another program into AMPLE by what every program can export: one MIDI file with the notes, and a WAV per track. It makes a new song with a line per track,
/// all connected to a mixer and a master. It reads no project file of another program. Both Studios use it, so the same files give the same song.
/// </summary>
public static class SongMigration
{
    /// <summary>The choice that keeps the notes in the song without an instrument.</summary>
    public const string NotesOnly = "notes";

    /// <summary>The most lines a song gets at once (sixteen mixers of sixteen).</summary>
    public const int MaxLines = 240;

    /// <summary>The most notes that are counted.</summary>
    public const int MaxNotes = 500_000;

    private const int Lanes = 16;

    /// <summary>Gets the instruments a track of notes can get: the id, the name, and the lines of the block.</summary>
    public static IReadOnlyList<(string Id, string Label, string Block)> Instruments { get; } =
    [
        ("synth", "Synth", "synth"),
        ("bass", "Bass", "synth"),
        ("piano", "Piano", "mda-piano"),
        ("epiano", "Electric piano", "mda-epiano"),
        ("drums", "Drums (needs the General MIDI sound pack)", "gm"),
    ];

    private static readonly Dictionary<string, string[]> Settings = new(StringComparer.Ordinal)
    {
        ["synth"] = ["wave saw", "attack 5 ms", "decay 200 ms", "sustain 60", "release 200 ms", "cutoff 3000 Hz", "gain -14 dB"],
        ["bass"] = ["wave saw", "attack 3 ms", "decay 180 ms", "sustain 60", "release 80 ms", "cutoff 900 Hz", "gain -10 dB"],
        ["piano"] = ["gain -8 dB"],
        ["epiano"] = ["gain -8 dB"],
        ["drums"] = ["file pack:musescore-general", "program 0", "channel 9", "gain -6 dB"],
    };

    /// <summary>Reads what a MIDI file brings, within the limits of the reader.</summary>
    /// <param name="bytes">The file.</param>
    /// <param name="spec">The language data (the tempos a song can have).</param>
    /// <returns>The tracks and the timing.</returns>
    /// <exception cref="SmfFormatException">It is not a MIDI file, or it is over a limit.</exception>
    public static MigrationMidi Read(ReadOnlySpan<byte> bytes, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        SmfFile file = SmfReader.Parse(bytes, SmfLimits.Standard);
        List<MigrationTrack> tracks = [];
        int counted = 0;
        for (int i = 0; i < file.Tracks.Count; i++)
        {
            IReadOnlyList<MidiNoteSpan> notes = [.. MidiNotePairer.Pair(file.Tracks[i], i).Notes];
            if (notes.Count == 0) continue;
            counted += notes.Count;
            if (counted > MaxNotes) throw new SmfFormatException($"The MIDI file has more than {MaxNotes.ToString("N0", CultureInfo.InvariantCulture)} notes.");
            tracks.Add(new MigrationTrack(i, NameOf(file.Tracks[i], i), notes.Count, notes.All(n => n.Channel == 9), notes.Max(n => n.EndTick)));
        }

        return new MigrationMidi(tracks, MidiSongTimeline.Of(file, spec.MinTempo, spec.MaxTempo), Math.Max(1, file.TicksPerQuarter));
    }

    /// <summary>What each track of notes becomes at first: the audio track of the same name goes before the notes (they stay beside it, without a sound), drums play drums.</summary>
    /// <param name="midi">The MIDI file, or null.</param>
    /// <param name="audio">The names of the audio files.</param>
    /// <returns>A choice per track.</returns>
    public static IReadOnlyList<MigrationChoice> FirstChoices(MigrationMidi? midi, IEnumerable<string> audio)
    {
        HashSet<string> sounds = [.. (audio ?? []).Select(Key)];
        return [.. (midi?.Tracks ?? []).Select(t => new MigrationChoice(
            t.Index,
            sounds.Contains(Key(t.Name)) ? NotesOnly : t.Drums ? "drums" : Key(t.Name).Contains("bass", StringComparison.Ordinal) ? "bass" : "synth"))];
    }

    /// <summary>Reads how long a WAV lasts from its header, without reading its sound.</summary>
    /// <param name="wav">The file, at its start.</param>
    /// <returns>The length and the sample rate, or null when it is no WAV that can be read.</returns>
    public static (double Seconds, int Rate)? LengthOf(Stream wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        Span<byte> head = stackalloc byte[12];
        if (wav.ReadAtLeast(head, 12, throwOnEndOfStream: false) < 12 || !head[..4].SequenceEqual("RIFF"u8) || !head[8..].SequenceEqual("WAVE"u8)) return null;
        Span<byte> chunk = stackalloc byte[8], format = stackalloc byte[16];
        int rate = 0, bytesPerSecond = 0;
        for (int i = 0; i < 64; i++)   // a WAV has a few chunks; a file that goes on longer is not read as one
        {
            if (wav.ReadAtLeast(chunk, 8, throwOnEndOfStream: false) < 8) return null;
            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (size < 16 || wav.ReadAtLeast(format, 16, throwOnEndOfStream: false) < 16) return null;
                rate = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
                bytesPerSecond = BinaryPrimitives.ReadInt32LittleEndian(format[8..]);
                size -= 16;
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                if (rate is < 8000 or > 384_000 || bytesPerSecond <= 0) return null;
                long there = wav.CanSeek ? Math.Min(size, wav.Length - wav.Position) : size;
                return there <= 0 ? null : ((double)there / bytesPerSecond, rate);
            }

            size += size & 1;   // a chunk begins on an even place
            if (!Skip(wav, size)) return null;
        }

        return null;
    }

    /// <summary>Makes the song.</summary>
    /// <param name="title">The title of the song.</param>
    /// <param name="masterSeed">The master seed.</param>
    /// <param name="midi">The MIDI file, or null.</param>
    /// <param name="midiPath">Where it is in the project.</param>
    /// <param name="choices">What the tracks become; a track that is not named here does not come along.</param>
    /// <param name="audio">The audio tracks.</param>
    /// <param name="parse">Parses a song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The song, checked: a song with an error in it is not given.</returns>
    public static MigrationResult Make(
        string title, ulong masterSeed, MigrationMidi? midi, string? midiPath, IReadOnlyList<MigrationChoice> choices, IReadOnlyList<MigrationAudio> audio,
        Func<string, AmpleDocument> parse, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(spec);
        if (choices.Count == 0 && audio.Count == 0) return Refused("Choose a MIDI file or a WAV file first.");
        if (choices.Count + audio.Count > MaxLines) return Refused($"A song gets at most {MaxLines} tracks at once.");
        if (choices.Count > 0 && (midi is null || string.IsNullOrEmpty(midiPath))) return Refused("The MIDI file is missing.");
        string clean = new([.. (title ?? string.Empty).Where(c => !char.IsControl(c) && c is not ('"' or '\\'))]);
        clean = clean.Trim().Length == 0 ? "song" : clean.Trim();
        string text = $"composition \"{clean}\" {{ {AmpleVersions.Stated}  tempo 120  master-seed {masterSeed.ToString(CultureInfo.InvariantCulture)} }}\n";
        List<string> notes = [];
        if (midi is not null)
        {
            (string? timed, string? problem) = midi.Timeline.Write(text, keep: true, parse, spec, notes);
            if (timed is null) return Refused(problem ?? "The tempo of the MIDI file could not be written.");
            text = timed;
        }

        ProjectInfo? line = parse(text).Project;
        SongClock clock = SongClock.Of(line, 44_100);
        HashSet<string> taken = new(StringComparer.Ordinal) { "master" };
        StringBuilder body = new();
        List<string> lines = [];
        foreach (MigrationAudio sound in audio)
        {
            string name = Free(sound.Name, "audio", taken);
            int bars = (int)Math.Clamp(Math.Ceiling(SongPlaces.BarsAt(line, Math.Max(0.01, sound.Seconds)) - 1 - 1e-6), 1, SongTimeline.LastBar);
            Block(body, $"import-audio {name} at 1 for {N(bars)}", [$"file {Written(sound.Path)}"]);
            lines.Add(name);
        }

        foreach (MigrationChoice choice in choices)
        {
            if (midi!.Tracks.FirstOrDefault(t => t.Index == choice.Track) is not { } track) return Refused($"The MIDI file has no track {N(choice.Track)} with notes.");
            string bars = N(Math.Min(SongTimeline.LastBar, MidiSongImport.BarsOf(clock, track.LastTick, midi.TicksPerQuarter)));
            string source = Free(track.Name + "-notes", "track", taken);
            Block(body, $"midi {source} at 1 for {bars}", [$"file {Written(midiPath!)}", $"track {N(track.Index)}", $"bars {bars}"]);
            if (choice.Instrument == NotesOnly) continue;
            if (!Settings.TryGetValue(choice.Instrument, out string[]? settings)) return Refused($"There is no instrument {choice.Instrument}.");
            string name = Free(track.Name, "track", taken);
            Block(body, $"{Instruments.First(i => i.Id == choice.Instrument).Block} {name} at 1 for {bars}", [.. settings, $"from {source}.notes -> notes"]);
            lines.Add(name);
        }

        if (lines.Count > 0) Mix(body, lines, taken);
        text += "\n" + body.ToString().TrimEnd('\n') + "\n";
        AmpleDocument made = parse(text);
        return made.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } wrong
            ? Refused($"The song could not be written: {wrong.Message}")
            : new MigrationResult(text, lines, notes, null);
    }

    // a line per track: one mixer of up to sixteen inputs, or a mixer per sixteen that go into one
    private static void Mix(StringBuilder body, List<string> lines, HashSet<string> taken)
    {
        List<string> last = lines;
        if (lines.Count > Lanes)
        {
            last = [];
            foreach (string[] part in lines.Chunk(Lanes))
            {
                string name = Free("group", "group", taken);
                Mixer(body, name, part);
                last.Add(name);
            }
        }

        string console = Free("console", "console", taken);
        Mixer(body, console, last);
        Block(body, "master master", [$"from {console}.audio -> audio"]);
    }

    private static void Mixer(StringBuilder body, string name, IReadOnlyList<string> inputs)
    {
        int lanes = Math.Clamp(inputs.Count, 2, Lanes);
        Block(body, $"mixer {name}",
        [
            $"inputs {N(lanes)}", $"gains \"{string.Join(' ', Enumerable.Repeat("0", lanes))}\"",
            .. inputs.Select((source, i) => $"from {source}.audio -> audio{N(i + 1)}"),
        ]);
    }

    private static void Block(StringBuilder body, string header, IReadOnlyList<string> lines)
    {
        body.Append(header).Append(" {\n");
        foreach (string line in lines) body.Append("  ").Append(line).Append('\n');
        body.Append("}\n\n");
    }

    /// <summary>A name that is free and can be a block: letters, digits, - and _, beginning with a letter.</summary>
    /// <param name="wanted">What the track is called.</param>
    /// <param name="fallback">The word for a name with nothing in it.</param>
    /// <param name="taken">The names that are used; the new one is added.</param>
    /// <returns>The name.</returns>
    internal static string Free(string wanted, string fallback, HashSet<string> taken)
    {
        string clean = string.Join('-', new string([.. (wanted ?? string.Empty).Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > 40) clean = clean[..40].TrimEnd('-');
        if (clean.Length == 0) clean = fallback;
        else if (!char.IsAsciiLetter(clean[0])) clean = fallback + "-" + clean;
        string name = clean;
        for (int i = 2; !taken.Add(name); i++) name = clean + "-" + N(i);
        return name;
    }

    private static bool Skip(Stream stream, long count)
    {
        if (count <= 0) return true;
        if (stream.CanSeek)
        {
            if (stream.Position + count > stream.Length) return false;
            stream.Seek(count, SeekOrigin.Current);
            return true;
        }

        byte[] buffer = new byte[4096];
        while (count > 0)
        {
            int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0) return false;
            count -= read;
        }

        return true;
    }

    private static string NameOf(SmfTrack track, int index)
    {
        SmfEvent? named = track.Events.FirstOrDefault(e => e.Kind == SmfEventKind.Meta && e.MetaType == 0x03 && e.Payload.Length > 0);
        string text = named is null ? string.Empty : Encoding.Latin1.GetString(named.Payload, 0, Math.Min(named.Payload.Length, 256));
        text = new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        if (text.Length > 40) text = text[..40].TrimEnd();
        return text.Length > 0 ? text : "Track " + N(index + 1);
    }

    // the same track under two names a program gives it: "Lead 1", "lead_1" and "LEAD-1" are one
    private static string Key(string name) => new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static string Written(string path) => Tracker.TrackerImporter.Written(path);

    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static MigrationResult Refused(string problem) => new(null, [], [], problem);
}
