namespace Ample.Tracker.Notes;

/// <summary>One note as it sounds: the pieces that a glide or a vibrato made of it are one note with a line of pitches.</summary>
internal sealed class ClipNote
{
    internal int Channel;
    internal int Instrument;
    internal int Pitch;
    internal int Fine;
    internal int Velocity;
    internal int Pan;
    internal long From;
    internal long To;
    internal List<long> Places = [];
    internal List<int> Cents = [];
}

/// <summary>Joins the pieces of notes and writes the text of a <c>midi-clip</c>.</summary>
internal static class ClipNotes
{
    /// <summary>The most points of a pitch curve, and the most characters of it, that a clip takes.</summary>
    internal const int MostPoints = 16;
    internal const int MostCurve = 256;

    /// <summary>The latest place of a point, in millionths of a beat.</summary>
    private const long MostPlace = 1_000_000_000;

    /// <summary>The pieces of one note put together, in the order the notes start.</summary>
    internal static List<ClipNote> Joined(IReadOnlyList<TrackerNoteEvent> events)
    {
        List<ClipNote> notes = [];
        Dictionary<int, int> last = [];
        for (int i = 0; i < events.Count; i++)
        {
            TrackerNoteEvent e = events[i];
            if (e.Tied && last.TryGetValue(e.Channel, out int before))
            {
                ClipNote open = notes[before];
                open.Places.Add(e.Frame);
                open.Cents.Add((e.Pitch - open.Pitch) * 100 + e.Cents - open.Fine);
                open.To = e.Frame + e.Frames;
                continue;
            }

            ClipNote note = new();
            note.Channel = e.Channel;
            note.Instrument = e.Instrument;
            note.Pitch = e.Pitch;
            note.Fine = e.Cents;
            note.Velocity = e.Velocity;
            note.Pan = e.Pan;
            note.From = e.Frame;
            note.To = e.Frame + e.Frames;
            note.Places.Add(e.Frame);
            note.Cents.Add(0);
            last[e.Channel] = notes.Count;
            notes.Add(note);
        }

        return notes;
    }

    /// <summary>One note as words, a piece in every bar it sounds in. The pieces share a tie, and the first has the curve.</summary>
    internal static string TextOf(ClipNote note, ClipGrid grid, int range, int tie)
    {
        long from = grid.TickOf(note.From), to = Math.Max(from + 1, grid.TickOf(note.To)), bar = grid.BarTicks;
        bool parts = from / bar != (to - 1) / bar;
        List<string> words = [];
        for (long at = from; at < to;)
        {
            long line = (at / bar + 1) * bar, end = Math.Min(to, line);
            string word = $"{at / bar + 1}:{at % bar}:{end - at}:{note.Pitch}:{note.Velocity}", more = "";
            if (note.Pan != 0) more += $";pan={note.Pan}";
            if (note.Fine != 0) more += $";fine={note.Fine}";
            if (parts) more += $";tie={tie}";
            string curve = at == from ? CurveOf(note, grid, from, range) : "";
            if (curve.Length > 0) more += $";pitchcurve={curve}";
            words.Add(word + more);
            at = end;
        }

        return string.Join(" ", words);
    }

    /// <summary>The pitches after the start as a curve; empty when the pitch stays.</summary>
    private static string CurveOf(ClipNote note, ClipGrid grid, long from, int range)
    {
        List<long> places = [];
        List<int> cents = [];
        bool moves = false;
        for (int i = 0; i < note.Places.Count; i++)
        {
            long place = Math.Clamp(grid.MicroOf(note.Places[i]) - grid.MicroOfTick(from), 0, MostPlace);
            int value = Math.Clamp(note.Cents[i], -range * 100, range * 100);
            moves = moves || value != 0;
            int end = places.Count - 1;
            if (end >= 0 && places[end] >= place) cents[end] = value;
            else
            {
                places.Add(place);
                cents.Add(value);
            }
        }

        if (!moves) return "";
        Thin(places, cents);
        return Write(places, cents);
    }

    private static string Write(List<long> places, List<int> cents)
    {
        List<string> points = [];
        for (int i = 0; i < places.Count; i++) points.Add($"{Beats(places[i])}:{cents[i]}");
        return $"auto({string.Join(",", points)})";
    }

    /// <summary>Takes out the point that says least, again and again, until the curve fits in a clip and every point says something. A line
    /// over 256 points is first cut to pieces of that size, so the work stays small.</summary>
    private static void Thin(List<long> places, List<int> cents)
    {
        int step = places.Count / 256 + 1, kept = 0;
        for (int i = 0; i < places.Count; i++)
        {
            if (i % step != 0 && i != places.Count - 1) continue;
            places[kept] = places[i];
            cents[kept] = cents[i];
            kept++;
        }

        while (places.Count > kept)
        {
            places.RemoveAt(places.Count - 1);
            cents.RemoveAt(cents.Count - 1);
        }

        while (places.Count > 2)
        {
            int least = 1;
            double error = double.MaxValue;
            for (int i = 1; i < places.Count - 1; i++)
            {
                double part = (double)(places[i] - places[i - 1]) / (places[i + 1] - places[i - 1]);
                double off = Math.Abs(cents[i] - (cents[i - 1] + (cents[i + 1] - cents[i - 1]) * part));
                if (off < error)
                {
                    least = i;
                    error = off;
                }
            }

            if (error > 0.5 && places.Count <= MostPoints && Write(places, cents).Length <= MostCurve) return;
            places.RemoveAt(least);
            cents.RemoveAt(least);
        }
    }

    /// <summary>Millionths of a beat as a number without zeros at its end.</summary>
    private static string Beats(long micro)
    {
        string whole = $"{micro / 1_000_000}", rest = $"{micro % 1_000_000 + 1_000_000}".Substring(1, 6);
        while (rest.Length > 0 && rest[rest.Length - 1] == '0') rest = rest.Substring(0, rest.Length - 1);
        return rest.Length == 0 ? whole : $"{whole}.{rest}";
    }
}
