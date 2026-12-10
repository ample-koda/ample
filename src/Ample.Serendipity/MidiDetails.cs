using System.Globalization;
using System.Text;
using Ample.Audio.Midi;

namespace Ample.Serendipity;

/// <summary>One track of a MIDI file as the details show it.</summary>
/// <param name="Index">The track, 0 first.</param>
/// <param name="Name">Its name (meta event 3), or empty.</param>
/// <param name="Notes">How many notes it plays.</param>
/// <param name="Channels">The channels its notes use, 1 to 16.</param>
/// <param name="Programs">The GM programs its notes use, 1 to 128.</param>
/// <param name="Lowest">The lowest pitch, or -1 without notes.</param>
/// <param name="Highest">The highest pitch, or -1 without notes.</param>
public sealed record MidiTrackDetail(int Index, string Name, int Notes, IReadOnlyList<int> Channels, IReadOnlyList<int> Programs, int Lowest, int Highest);

/// <summary>
/// The MIDI file details of the Solution Explorer (plan/native-studio-gaps.md G9, the web's "MIDI file details" of /api/midi/info, with the tracks added): format,
/// ticks per quarter, the first tempo and meter, the length in ticks, bars and seconds, and per track its name, notes, channels, programs and range. It reads
/// the parsed file only (the caller reads the bytes with <c>BuiltInRenderers.ReadMidiFile</c>, which caps the size, and parses with <see cref="SmfLimits.Standard"/>).
/// </summary>
public static class MidiDetails
{
    private const int MaxNameLength = 80;

    /// <summary>The details of a parsed file.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The tracks.</returns>
    public static IReadOnlyList<MidiTrackDetail> Tracks(SmfFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        List<MidiTrackDetail> tracks = [];
        for (int i = 0; i < file.Tracks.Count; i++)
        {
            SmfTrack track = file.Tracks[i];
            string name = string.Empty;
            foreach (SmfEvent e in track.Events)
            {
                if (e.Kind == SmfEventKind.Meta && e.MetaType == 0x03 && e.Payload.Length > 0)
                {
                    name = Clean(Encoding.Latin1.GetString(e.Payload));
                    break;
                }
            }

            IReadOnlyList<MidiNoteSpan> notes = MidiNotePairer.Pair(track, i).Notes;
            int low = notes.Count == 0 ? -1 : notes.Min(n => n.Pitch), high = notes.Count == 0 ? -1 : notes.Max(n => n.Pitch);
            tracks.Add(new MidiTrackDetail(i, name, notes.Count, [.. notes.Select(n => n.Channel + 1).Distinct().Order()],
                [.. notes.Select(n => n.Program + 1).Distinct().Order()], low, high));
        }

        return tracks;
    }

    /// <summary>The whole text of the details window.</summary>
    /// <param name="file">The file.</param>
    /// <param name="project">Its project path (shown on top).</param>
    /// <returns>The text.</returns>
    public static string Text(SmfFile file, string project)
    {
        ArgumentNullException.ThrowIfNull(file);
        CultureInfo inv = CultureInfo.InvariantCulture;
        long ticks = file.Tracks.SelectMany(t => t.Events).Select(e => e.Tick).DefaultIfEmpty(0).Max();
        SmfTempo tempo = file.TempoMap[0];
        SmfTimeSignature? meter = file.TimeSignatures.FirstOrDefault();
        int numerator = meter?.Numerator ?? 4, denominator = 1 << Math.Clamp(meter?.DenominatorPower ?? 2, 0, 6);
        long perBar = Math.Max(1, (long)file.TicksPerQuarter * numerator * 4 / denominator);
        StringBuilder text = new();
        text.Append(project).Append('\n');
        text.Append(inv, $"Format {file.Format} · {file.Tracks.Count} track{(file.Tracks.Count == 1 ? "" : "s")} · {file.TicksPerQuarter} ticks per quarter\n");
        text.Append(inv, $"Tempo {60_000_000.0 / Math.Max(1, tempo.MicrosecondsPerQuarter):0.##} BPM");
        if (file.TempoMap.Count > 1) text.Append(inv, $" (then {file.TempoMap.Count - 1} change{(file.TempoMap.Count == 2 ? "" : "s")})");
        text.Append(inv, $" · meter {numerator}/{denominator}\n");
        text.Append(inv, $"Length {ticks} ticks · {(ticks + perBar - 1) / perBar} bars · {Seconds(file, ticks):0.0} s\n\n");
        foreach (MidiTrackDetail t in Tracks(file))
        {
            text.Append(inv, $"Track {t.Index}");
            if (t.Name.Length > 0) text.Append(" \"").Append(t.Name).Append('"');
            if (t.Notes == 0)
            {
                text.Append(": no notes\n");
                continue;
            }

            text.Append(inv, $": {t.Notes} notes, channel {string.Join(", ", t.Channels)}, program {string.Join(", ", t.Programs)}, {Pitch(t.Lowest)} to {Pitch(t.Highest)}\n");
        }

        return text.ToString();
    }

    /// <summary>The time of a tick, in seconds, through the tempo map of the file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The seconds.</returns>
    public static double Seconds(SmfFile file, long tick)
    {
        ArgumentNullException.ThrowIfNull(file);
        IReadOnlyList<SmfTempo> map = file.TempoMap;
        double seconds = 0, ppq = Math.Max(1, file.TicksPerQuarter);
        for (int i = 0; i < map.Count && map[i].Tick < tick; i++)
        {
            long end = i + 1 < map.Count ? Math.Min(tick, map[i + 1].Tick) : tick;
            seconds += (end - map[i].Tick) / ppq * map[i].MicrosecondsPerQuarter / 1_000_000.0;
        }

        return seconds;
    }

    /// <summary>A pitch as a note name with its octave (60 is C4).</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>The name.</returns>
    public static string Pitch(int pitch)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        int p = Math.Clamp(pitch, 0, 127);
        return names[p % 12] + ((p / 12) - 1).ToString(CultureInfo.InvariantCulture);
    }

    // a track name from a file is shown, never run: control characters out, a cap on the length
    private static string Clean(string name)
    {
        StringBuilder kept = new();
        foreach (char c in name)
        {
            if (!char.IsControl(c)) kept.Append(c);
            if (kept.Length >= MaxNameLength) break;
        }

        return kept.ToString().Trim();
    }
}
