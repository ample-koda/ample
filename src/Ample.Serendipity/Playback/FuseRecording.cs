namespace Ample.Serendipity.Playback;

/// <summary>
/// Notes played live while Fuse plays (W38): each note on and off with the take frame it sounded at, kept until the recording stops and then made into the notes of a
/// clip (beats from the song's start). Any thread may add; the window reads the result.
/// </summary>
public sealed class FuseRecording
{
    private readonly object gate = new();
    private readonly List<(long Frame, int Pitch, int Velocity)> events = [];

    /// <summary>Adds a note on (velocity above 0) or off (velocity 0).</summary>
    /// <param name="frame">The take frame.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity, 0 for off.</param>
    public void Add(long frame, int pitch, int velocity)
    {
        lock (gate) events.Add((frame, pitch, velocity));
    }

    /// <summary>The played notes as clip notes: start and length in beats from the song's start (a note still held ends at <paramref name="end"/>).</summary>
    /// <param name="framesPerBeat">The frames of one beat at the rate it was played.</param>
    /// <param name="end">The take frame the recording stopped at.</param>
    /// <returns>The notes in the order they began.</returns>
    /// <param name="loopFrames">The length of the loop that plays (0 for none): a note held over its end is split there (Z46).</param>
    public IReadOnlyList<ToolNote> Notes(double framesPerBeat, long end, long loopFrames = 0)
    {
        List<(long Frame, int Pitch, int Velocity)> copy;
        lock (gate) copy = [.. events];
        return ToNotes(copy, framesPerBeat, end, loopFrames);
    }

    /// <summary>Pairs note ons with their offs (the next off of the same pitch) and turns frames into beats rounded to a thousandth.</summary>
    /// <param name="events">The events in the order they came.</param>
    /// <param name="framesPerBeat">The frames of one beat.</param>
    /// <param name="end">Where a note without an off ends.</param>
    /// <param name="loopFrames">
    /// The length of the loop (0 for none). Loop recording is in layers (Z46): every lap adds its notes on the same beats, and a note that is let go after the
    /// loop came round (its off lies before its on) is split into the part up to the loop's end and the part from its start.
    /// </param>
    /// <returns>The notes.</returns>
    public static IReadOnlyList<ToolNote> ToNotes(IReadOnlyList<(long Frame, int Pitch, int Velocity)> events, double framesPerBeat, long end, long loopFrames = 0)
    {
        ArgumentNullException.ThrowIfNull(events);
        List<ToolNote> notes = [];
        Dictionary<int, (long Frame, int Velocity)> open = [];
        void Add(long from, long to, int pitch, int velocity)
        {
            double start = Math.Round(from / framesPerBeat, 3), length = Math.Max(0.001, Math.Round((to - from) / framesPerBeat, 3));
            notes.Add(new ToolNote(start, length, pitch, Math.Clamp(velocity, 1, 127)));
        }

        void Close(int pitch, long at)
        {
            if (!open.Remove(pitch, out (long Frame, int Velocity) on)) return;
            if (at < on.Frame && loopFrames > 0)
            {
                Add(on.Frame, loopFrames, pitch, on.Velocity);   // up to the loop's end
                if (at > 0) Add(0, at, pitch, on.Velocity);   // and on from its start
                return;
            }

            if (loopFrames > 0 && (on.Frame >= loopFrames || at > loopFrames))
            {
                // Z71: frames of the session clock (they only grow): each lap the note sounds in is a part of it, on the beats of that lap
                for (long from = on.Frame; from < at;)
                {
                    long lapEnd = ((from / loopFrames) + 1) * loopFrames, to = Math.Min(at, lapEnd);
                    Add(from % loopFrames, (from % loopFrames) + (to - from), pitch, on.Velocity);
                    from = to;
                }

                return;
            }

            Add(on.Frame, Math.Max(at, on.Frame), pitch, on.Velocity);
        }

        foreach ((long frame, int pitch, int velocity) in events)
        {
            if (velocity > 0)
            {
                Close(pitch, frame);   // the same key struck again: the old one ends here
                open[pitch] = (frame, velocity);
            }
            else
            {
                Close(pitch, frame);
            }
        }

        foreach (int pitch in open.Keys.ToList()) Close(pitch, end);
        return [.. notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
    }
}
