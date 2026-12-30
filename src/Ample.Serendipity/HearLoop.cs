namespace Ample.Serendipity;

/// <summary>What sounds now, to see whether something else was played while a press of Hear waited.</summary>
/// <param name="Asked">How many times a live playback was asked for.</param>
/// <param name="Built">The song whose build plays, or null.</param>
/// <param name="Alone">The block whose own take plays, or null.</param>
internal readonly record struct PlaybackNow(int Asked, object? Built, object? Alone);

/// <summary>The bars that go round while a block is heard on its own: those with its notes. Pure, without a window.</summary>
internal static class HearLoop
{
    private const double Early = 0.25;   // seconds: right after a start or a jump the place can be told a little before it

    /// <summary>Gives the whole bars in which something sounds.</summary>
    /// <param name="clips">The clips: the first bar, the length in bars, and the notes when they are known.</param>
    /// <returns>The first bar and the bar after the last one, or null without a clip.</returns>
    public static (int From, int To)? Bars(IEnumerable<(double Start, double Length, NoteArt? Notes)> clips)
    {
        double first = double.PositiveInfinity, last = double.NegativeInfinity;
        foreach ((double start, double length, NoteArt? notes) in clips)
        {
            IReadOnlyList<(double At, double Length)> places = notes is { Placed.Count: > 0 } ? notes.Placed : [(start, length)];
            foreach ((double at, double bars) in places)
            {
                if (notes is null)
                {
                    (first, last) = (Math.Min(first, at), Math.Max(last, at + bars));
                    continue;
                }

                foreach (NoteMark mark in notes.Over(bars, skip: at - (notes.First ?? at)))
                {
                    double begin = at + (mark.At / notes.BeatsPerBar);
                    (first, last) = (Math.Min(first, begin), Math.Max(last, begin + (mark.Length / notes.BeatsPerBar)));
                }
            }
        }

        if (!double.IsFinite(first) || !double.IsFinite(last)) return null;
        int from = Math.Max(1, (int)Math.Floor(first + 1e-6));
        return (from, Math.Max(from + 1, (int)Math.Ceiling(last - 1e-6)));
    }

    /// <summary>One look at the place: whether it goes back to the start of the bars. A place the person jumped to is left alone until it is in the bars again.</summary>
    /// <param name="inside">Whether the place was in the bars at the look before. The time between two looks says nothing: an edit can take seconds.</param>
    /// <param name="jumped">Whether the person jumped since.</param>
    /// <param name="place">The place now, in seconds.</param>
    /// <param name="from">The start of the bars.</param>
    /// <param name="to">Their end.</param>
    /// <returns>Whether to go back, and whether the place is in the bars.</returns>
    public static (bool Back, bool Inside) Look(bool inside, bool jumped, double place, double from, double to)
    {
        bool within = place >= from && place < to;
        if (!jumped && inside && (place >= to || place < from - Early)) return (true, true);   // at the end, or the song itself came round
        return (false, within || (inside && !jumped));
    }

    /// <summary>Whether something else began to play while a press waited; what only ended does not count.</summary>
    /// <param name="was">What sounded at the press.</param>
    /// <param name="now">What sounds now.</param>
    /// <returns>True when the press comes too late.</returns>
    public static bool Replaced(PlaybackNow was, PlaybackNow now) =>
        was.Asked != now.Asked || (now.Built is not null && !Equals(was.Built, now.Built)) || (now.Alone is not null && !Equals(was.Alone, now.Alone));

    /// <summary>Whether the playback of now is still the one a block is heard in.</summary>
    /// <param name="begun">The number of the playback it began in.</param>
    /// <param name="asked">The number of the last playback that was asked for.</param>
    /// <param name="song">The song of the block.</param>
    /// <param name="playing">The song that plays, or null while it is being made.</param>
    /// <returns>True when it is.</returns>
    public static bool Owns(int begun, int asked, object song, object? playing) => begun == asked && (playing is null || ReferenceEquals(playing, song));
}
