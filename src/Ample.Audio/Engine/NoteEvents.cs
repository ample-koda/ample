using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>
/// The notes of a block's midi input as note on and note off events in frames of the block, the way an instrument that is played note by note hears them:
/// only notes in the active bars of the block, the piece of a tied note after a bar line continues it, and at the same frame a note off comes before a note on.
/// One rule for every instrument that is played note by note.
/// </summary>
public static class NoteEvents
{
    /// <summary>The pressure written on single notes (0 through 100 percent, 0 = not written) at the frame each note starts, by the same rules as <see cref="Of"/>.</summary>
    /// <param name="r">The request.</param>
    /// <param name="length">The frames of the block.</param>
    /// <returns>The frame of the note start, the pitch and the pressure in percent; a tied piece that continues a note has none.</returns>
    public static List<(int At, int Note, int Pressure)> Pressures(RenderRequest r, int length)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Inputs.TryGetValue("notes", out byte[]? data) ? Pressures(data, r.ActiveBars, r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBar, length) : [];
    }

    /// <summary>The same as <see cref="Pressures(RenderRequest, int)"/> from the pieces of a request (so it can be tested without a whole request).</summary>
    /// <param name="data">The JSON of the notes input.</param>
    /// <param name="activeBars">The bars of the block that sound.</param>
    /// <param name="firstBar">The first bar of the block.</param>
    /// <param name="barCount">The bars of the block.</param>
    /// <param name="samplesPerBar">The frames of a bar.</param>
    /// <param name="beatsPerBar">The quarter notes in a bar.</param>
    /// <param name="length">The frames of the block.</param>
    /// <returns>The frame of the note start, the pitch and the pressure in percent.</returns>
    public static List<(int At, int Note, int Pressure)> Pressures(
        byte[] data, IReadOnlySet<int> activeBars, int firstBar, int barCount, int samplesPerBar, double beatsPerBar, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(activeBars);
        List<(int At, int Note, int Pressure)> found = [];
        using JsonDocument doc = JsonDocument.Parse(data);
        double perBeat = samplesPerBar / beatsPerBar;
        foreach (JsonElement n in doc.RootElement.GetProperty("notes").EnumerateArray().Take(200_000))
        {
            int bar = n.GetProperty("bar").GetInt32();
            if (!activeBars.Contains(bar) || bar < firstBar || bar >= firstBar + barCount) continue;
            if (n.TryGetProperty("tie", out JsonElement t) && t.ValueKind == JsonValueKind.True) continue;
            if (!n.TryGetProperty("pressure", out JsonElement p) || !p.TryGetInt32(out int percent) || percent <= 0) continue;
            double beat = n.TryGetProperty("beat", out JsonElement b) ? b.GetDouble() : 0;
            long start = ((long)(bar - firstBar) * samplesPerBar) + (long)Math.Round(beat * perBeat);
            if (start < 0 || start >= length) continue;
            found.Add(((int)start, Math.Clamp(n.GetProperty("pitch").GetInt32(), 0, 127), Math.Min(percent, 100)));
        }

        return found;
    }

    /// <summary>The events of the notes input of <paramref name="r"/>, inside a block of <paramref name="length"/> frames.</summary>
    public static List<(int At, bool On, int Note, int Velocity)> Of(RenderRequest r, int length)
    {
        ArgumentNullException.ThrowIfNull(r);
        List<(int Start, int End, int Note, int Velocity, bool Tied)> notes = [];
        if (r.Inputs.TryGetValue("notes", out byte[]? data))
        {
            using JsonDocument doc = JsonDocument.Parse(data);
            double perBeat = r.SamplesPerBar / r.BeatsPerBar;
            foreach (JsonElement n in doc.RootElement.GetProperty("notes").EnumerateArray().Take(200_000))
            {
                int bar = n.GetProperty("bar").GetInt32();
                if (!r.ActiveBars.Contains(bar) || bar < r.FirstBar || bar >= r.FirstBar + r.BarCount) continue;
                double beat = n.TryGetProperty("beat", out JsonElement b) ? b.GetDouble() : 0;
                double beats = n.TryGetProperty("beats", out JsonElement bs) ? bs.GetDouble() : r.BeatsPerBar;
                long start = ((long)(bar - r.FirstBar) * r.SamplesPerBar) + (long)Math.Round(beat * perBeat);
                long end = start + Math.Max(1, (long)Math.Round(beats * perBeat));
                if (start < 0 || start >= length) continue;
                int velocity = n.TryGetProperty("velocity", out JsonElement v) ? Math.Clamp(v.GetInt32(), 1, 127) : 96;
                bool tied = n.TryGetProperty("tie", out JsonElement t) && t.ValueKind == JsonValueKind.True;
                notes.Add(((int)start, (int)Math.Min(end, length - 1), Math.Clamp(n.GetProperty("pitch").GetInt32(), 0, 127), velocity, tied));
            }
        }

        // the piece of a note after a bar line continues it
        notes.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = notes.Count - 1; i > 0; i--)
        {
            if (!notes[i].Tied) continue;
            int before = notes.FindLastIndex(i - 1, x => x.Note == notes[i].Note);
            if (before < 0 || !TieJoin.Continues(notes[before].End, notes[i].Start)) continue;
            notes[before] = notes[before] with { End = notes[i].End };
            notes.RemoveAt(i);
        }

        // at the same frame a note off comes before a note on
        return [.. notes.SelectMany(n => new[] { (At: n.Start, On: true, n.Note, n.Velocity), (At: n.End, On: false, n.Note, Velocity: 0) })
            .OrderBy(e => e.At).ThenBy(e => e.On)];
    }
}
