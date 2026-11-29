using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>
/// The notes of a block's midi input as note on and note off events in frames of the block, the way an instrument that is played note by note hears them:
/// only notes in the active bars of the block, the piece of a tied note after a bar line continues it, and at the same frame a note off comes before a note on.
/// Used by <c>miauw</c>; an instrument that is played note by note can use it too, so the rule stays in one place.
/// </summary>
public static class NoteEvents
{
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
            if (before < 0 || Math.Abs(notes[before].End - notes[i].Start) > 2) continue;
            notes[before] = notes[before] with { End = notes[i].End };
            notes.RemoveAt(i);
        }

        // at the same frame a note off comes before a note on
        return [.. notes.SelectMany(n => new[] { (At: n.Start, On: true, n.Note, n.Velocity), (At: n.End, On: false, n.Note, Velocity: 0) })
            .OrderBy(e => e.At).ThenBy(e => e.On)];
    }
}
