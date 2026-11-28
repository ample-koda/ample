namespace Ample.Audio.Midi;

/// <summary>
/// One track of a MIDI file taken out with the meta events every track needs (tempo, meter, key) from the others, so it plays in the same time as the whole file
/// (the server's /api/midi/module and other hosts share it).
/// </summary>
public static class SmfTracks
{
    /// <summary>The track at an index (0 first) as a file of one track: its own events without its end, the tempo, meter and key events of every track once, and one end.</summary>
    /// <param name="source">The file.</param>
    /// <param name="trackIndex">The track.</param>
    /// <exception cref="ArgumentOutOfRangeException">The index is not a track of the file.</exception>
    public static SmfFile SelectWithGlobalMeta(SmfFile source, int trackIndex)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(trackIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(trackIndex, source.Tracks.Count);
        List<SmfEvent> events = [.. source.Tracks[trackIndex].Events.Where(e => !(e.Kind == SmfEventKind.Meta && e.MetaType == 0x2F))];
        foreach (SmfEvent item in source.Tracks.SelectMany(t => t.Events).Where(e => e.Kind == SmfEventKind.Meta && (e.MetaType is 0x51 or 0x58 or 0x59)))
        {
            if (events.Any(e => e.Tick == item.Tick && e.MetaType == item.MetaType && e.Payload.AsSpan().SequenceEqual(item.Payload))) continue;
            events.Add(item);
        }

        // the end is the later of the track's own end (its trailing silence) and the last event that is left (a tempo change of another track may come later)
        long ownEnd = source.Tracks[trackIndex].Events.Where(e => e.Kind == SmfEventKind.Meta && e.MetaType == 0x2F).Select(e => e.Tick).DefaultIfEmpty(0).Max();
        long endTick = Math.Max(ownEnd, events.Select(e => e.Tick).DefaultIfEmpty(0).Max());
        events.Add(new SmfEvent(endTick, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
        return source with { Tracks = [new SmfTrack([.. events.OrderBy(e => e.Tick)])] };
    }

    /// <summary>A track selector as a block writes it: "all" (or nothing) is null, a whole number that is a track of the file its index; false for anything else.</summary>
    /// <param name="text">The selector.</param>
    /// <param name="tracks">The tracks of the file.</param>
    /// <param name="index">The index, or null for all.</param>
    public static bool TryTrack(string? text, int tracks, out int? index)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        index = null;
        if (t.Length == 0 || t == "all") return true;
        if (!int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) || n < 0 || n >= tracks) return false;
        index = n;
        return true;
    }
}
