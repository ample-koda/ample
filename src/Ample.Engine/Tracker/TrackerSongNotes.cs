using System.Globalization;
using System.Text;
using Ample.Language;

namespace Ample.Engine.Tracker;

/// <summary>
/// The notes of a module on the bars of a song whose tempo or meter changes, or whose bar is no whole number of quarter notes. The module gives its notes on a plain
/// ruler of frames (60 beats per minute with <see cref="Rate"/> ticks a beat); here every note gets the bar and the beat that the song has at that frame.
/// </summary>
internal static class TrackerSongNotes
{
    /// <summary>The frames of a second, which are the ticks of a beat of the ruler.</summary>
    internal const int Rate = 44_100;

    /// <summary>The tempo of the ruler, in ten thousandths: a beat is a second.</summary>
    internal const int RulerTempo = 600_000;

    /// <summary>The beats of a bar of the ruler.</summary>
    internal const int RulerBeats = 4;

    /// <summary>The ticks of a quarter note in the clip that is written.</summary>
    internal const int Ppq = 960;

    /// <summary>The notes of a track with the places of the song.</summary>
    /// <param name="ruler">The clip text on the ruler: <c>bar:tick:length:pitch:velocity</c> and what follows it; the pieces of one note stand next to each other.</param>
    /// <param name="song">The clock of the song.</param>
    /// <param name="tie">Gives a number for a note that is cut at a bar line here and was not on the ruler; no other note may have it.</param>
    /// <returns>The clip text, in ticks of <see cref="Ppq"/>.</returns>
    internal static string Place(string ruler, SongClock song, Func<int> tie)
    {
        StringBuilder text = new();
        Note? open = null;
        foreach (string entry in ruler.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Note next = Read(entry);
            if (open is { Tie: not null } before && before.Tie == next.Tie && before.To == next.From)
            {
                open = before with { To = next.To };
                continue;
            }

            if (open is not null) Write(text, open, song, tie);
            open = next;
        }

        if (open is not null) Write(text, open, song, tie);
        return text.ToString();
    }

    // a note from one frame to another; the settings have neither the tie nor the curve
    private sealed record Note(long From, long To, string Sound, string Settings, string? Tie, string? Curve);

    private static Note Read(string entry)
    {
        string[] parts = entry.Split(';');
        string[] head = parts[0].Split(':');
        long from = ((Number(head[0]) - 1) * RulerBeats * Rate) + Number(head[1]);
        string? Of(string name) => parts.Skip(1).FirstOrDefault(p => p.StartsWith(name, StringComparison.Ordinal))?[name.Length..];
        string rest = string.Concat(parts.Skip(1).Where(p => !p.StartsWith("tie=", StringComparison.Ordinal) && !p.StartsWith("pitchcurve=", StringComparison.Ordinal)).Select(p => ";" + p));
        return new Note(from, from + Number(head[2]), string.Join(':', head.Skip(3)), rest, Of("tie="), Of("pitchcurve="));
    }

    private static long Number(string text) => long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

    private static void Write(StringBuilder text, Note note, SongClock song, Func<int> free)
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        (int bar, long tick) = TickOf(note.From, song);
        (int lastBar, long lastTick) = TickOf(note.To, song);
        // a note that is shorter than a tick still sounds for one
        if (lastBar < bar || (lastBar == bar && lastTick <= tick)) (lastBar, lastTick) = (bar, tick + 1);
        string curve = note.Curve is { } one ? Curve(one, note.From, song) : string.Empty;
        bool parts = lastBar > bar && !(lastBar == bar + 1 && lastTick == 0);
        string tie = parts ? note.Tie ?? free().ToString(plain) : string.Empty;
        for (bool first = true; bar < lastBar || (bar == lastBar && tick < lastTick); bar++, tick = 0, first = false)
        {
            long end = bar < lastBar ? Ticks(bar, song) : lastTick;
            if (text.Length > 0) text.Append(' ');
            text.Append(plain, $"{bar}:{tick}:{end - tick}:{note.Sound}{note.Settings}");
            if (parts) text.Append(plain, $";tie={tie}");
            if (first) text.Append(curve);
        }
    }

    private static (int Bar, long Tick) TickOf(long frame, SongClock song)
    {
        (int bar, long micro) = song.PlaceOf(frame);
        long tick = ((micro * Ppq) + 500_000) / 1_000_000;
        return tick >= Ticks(bar, song) ? (bar + 1, 0) : (bar, tick);
    }

    private static long Ticks(int bar, SongClock song) => (long)Math.Round(song.BeatsInBar(bar) * Ppq);

    // auto(place:cents,...) with the places in seconds from the start of the note, as quarter notes of the song
    private static string Curve(string curve, long from, SongClock song)
    {
        const string open = "auto(";
        if (!curve.StartsWith(open, StringComparison.Ordinal) || !curve.EndsWith(')')) return string.Empty;
        double start = song.QuartersAt(from);
        List<string> points = [];
        string before = string.Empty;
        foreach (string point in curve[open.Length..^1].Split(','))
        {
            int colon = point.IndexOf(':', StringComparison.Ordinal);
            decimal seconds = decimal.Parse(point[..colon], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            string at = ((decimal)(song.QuartersAt(from + (double)(seconds * Rate)) - start)).ToString("0.######", CultureInfo.InvariantCulture);
            // two places that fall together keep the later value
            if (at == before) points.RemoveAt(points.Count - 1);
            points.Add(at + point[colon..]);
            before = at;
        }

        return $";pitchcurve={open}{string.Join(',', points)})";
    }
}
