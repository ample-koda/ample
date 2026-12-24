using System.Globalization;
using System.Text;
using Ample.Audio.Midi;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Engine.Midi;

/// <summary>Whose tempo a song has after a MIDI file came into it.</summary>
public enum MidiSongTempo
{
    /// <summary>Its own.</summary>
    Song,

    /// <summary>The first tempo and meter of the file.</summary>
    First,

    /// <summary>Those and every later change.</summary>
    Changes,
}

/// <summary>A song that got the tracks of a MIDI file.</summary>
/// <param name="Song">The text of the song, or null.</param>
/// <param name="Blocks">The names of the new blocks.</param>
/// <param name="Lost">What the song cannot say.</param>
/// <param name="Problem">Why there is no song, or null.</param>
public sealed record MidiSongImport(string? Song, IReadOnlyList<string> Blocks, IReadOnlyList<string> Lost, string? Problem)
{
    /// <summary>Puts a <c>midi</c> block in a song for every track that plays.</summary>
    /// <param name="file">The MIDI file.</param>
    /// <param name="stem">The name of the file, for blocks of tracks without a name.</param>
    /// <param name="path">The path of the file in the project.</param>
    /// <param name="song">The song, or null for a new one.</param>
    /// <param name="tempo">Whose tempo the song has.</param>
    /// <param name="parse">Parses a song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The song, or why there is none.</returns>
    public static MidiSongImport Of(SmfFile file, string stem, string path, string? song, MidiSongTempo tempo, Func<string, AmpleDocument> parse, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(spec);
        List<string> lost = [], blocks = [];
        string text = song ?? TrackerImporter.NewSong(stem);
        MidiSongTimeline timeline = MidiSongTimeline.Of(file, spec.MinTempo, spec.MaxTempo);
        if (tempo != MidiSongTempo.Song)
        {
            (string? timed, string? problem) = timeline.Write(text, tempo == MidiSongTempo.Changes, parse, spec, lost);
            if (timed is null) return new MidiSongImport(null, [], [], problem);
            text = timed;
        }

        SongClock clock = SongClock.Of(parse(text).Project, 44_100);
        for (int i = 0; i < file.Tracks.Count; i++)
        {
            long last = MidiNotePairer.Pair(file.Tracks[i], i).Notes.Select(n => n.EndTick).DefaultIfEmpty(0).Max();
            if (last == 0) continue;
            string name = TrackerSongActions.FreeName(parse(text), Name(file.Tracks[i]) ?? stem);
            string bars = BarsOf(clock, last, file.TicksPerQuarter).ToString(CultureInfo.InvariantCulture);
            string block = $"midi {Edits.Quote(name)} {{\n  file {TrackerImporter.Written(path)}\n  track {i.ToString(CultureInfo.InvariantCulture)}\n  bars {bars}\n}}";
            EditResult added = Edits.InsertBlocks(parse(text), block);
            if (!added.Ok) return new MidiSongImport(null, [], [], added.Error);
            text = Edits.Apply(text, added.Edits);
            blocks.Add(name);
        }

        return blocks.Count == 0 ? new MidiSongImport(null, [], [], "No track of the MIDI file plays a note.") : new MidiSongImport(text, blocks, lost, null);
    }

    /// <summary>The bars of a song that a number of ticks from its start needs.</summary>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="ticks">The ticks.</param>
    /// <param name="ticksPerQuarter">The ticks of a quarter note.</param>
    /// <returns>At least 1.</returns>
    public static int BarsOf(SongClock clock, long ticks, int ticksPerQuarter)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ClipBars bars = clock.ClipBars();
        long micro = (long)Math.Min(long.MaxValue / 4, (decimal)Math.Max(1, ticks) * 1_000_000 / Math.Max(1, ticksPerQuarter));
        return Math.Max(1, bars.Count(micro));
    }

    // the first name event of a track, as letters, digits and lines
    private static string? Name(SmfTrack track)
    {
        SmfEvent? named = track.Events.FirstOrDefault(e => e.Kind == SmfEventKind.Meta && e.MetaType == 0x03 && e.Payload.Length > 0);
        if (named is null) return null;
        string text = Encoding.Latin1.GetString(named.Payload, 0, Math.Min(named.Payload.Length, 256));
        string name = string.Join('-', new string([.. text.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 40) name = name[..40].TrimEnd('-');
        // a name begins with a letter, so it is no number
        return name.Length == 0 ? null : char.IsAsciiLetter(name[0]) ? name : "track-" + name;
    }
}
