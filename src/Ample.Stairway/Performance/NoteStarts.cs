using System.Text.Json;
using Ample.Audio.Midi;

namespace Ample.Stairway.Performance;

/// <summary>
/// Where the music of a song really starts (the first hot cue of a deck): a block of a song may be placed from bar 1 for 300 bars while its notes only begin at bar 17 or 33,
/// so a cued song that starts on
/// its bar 1 plays only what sounds there. The first note of each lane gives the bar a song is full from.
/// </summary>
public static class NoteStarts
{
    /// <summary>The bars of a phrase the cue bar of a deck is rounded down to.</summary>
    public const int CuePhrase = 8;

    /// <summary>The bar the first note of a note file sounds on, counted from 1.</summary>
    /// <param name="smf">The notes as a standard MIDI file (what the Pulse pass hands on), or null.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The bar, or null when the file has no note or cannot be read.</returns>
    public static int? FirstBar(byte[]? smf, double beatsPerBar)
    {
        if (smf is null || smf.Length == 0 || !(beatsPerBar >= 1)) return null;
        if (smf[0] == (byte)'{') return FirstBarOfJson(smf);   // the notes the Pulse pass hands on: {"ppq":..,"notes":[{"bar":17,..}]}
        SmfFile file;
        try
        {
            file = SmfReader.Parse(smf, SmfLimits.Standard);
        }
        catch (SmfFormatException)
        {
            return null;
        }

        long first = long.MaxValue;
        foreach (SmfTrack track in file.Tracks)
        {
            foreach (SmfEvent e in track.Events)
            {
                if (e.Kind == SmfEventKind.NoteOn && e.Data2 > 0 && e.Tick < first) first = e.Tick;
            }
        }

        if (first == long.MaxValue || file.TicksPerQuarter <= 0) return null;
        double bars = first / (file.TicksPerQuarter * beatsPerBar);
        return (int)Math.Floor(bars + 1e-9) + 1;
    }

    private static int? FirstBarOfJson(byte[] json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("notes", out JsonElement notes) || notes.ValueKind != JsonValueKind.Array) return null;
            int? first = null;
            foreach (JsonElement note in notes.EnumerateArray())
            {
                if (note.TryGetProperty("bar", out JsonElement bar) && bar.TryGetInt32(out int b) && b >= 1 && (first is null || b < first)) first = b;
            }

            return first;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The bar a cued song starts from: the first bar where most lanes sound (three fifths of them), rounded down to the start of a phrase. Lanes whose first note is not known do not count.
    /// </summary>
    /// <param name="firstBars">The first bar of each lane (null when not known yet).</param>
    /// <param name="phrase">The bars of a phrase.</param>
    /// <returns>The bar, 1 when nothing is known.</returns>
    public static int CueBar(IReadOnlyList<int?> firstBars, int phrase = CuePhrase)
    {
        ArgumentNullException.ThrowIfNull(firstBars);
        int[] known = [.. firstBars.Where(b => b.HasValue).Select(b => Math.Max(1, b!.Value)).Order()];
        if (known.Length == 0) return 1;
        int most = Math.Clamp((int)Math.Ceiling(known.Length * 0.6), 1, known.Length);
        int bar = known[most - 1];
        int size = Math.Max(1, phrase);
        return (((bar - 1) / size) * size) + 1;
    }
}
