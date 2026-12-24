namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Where in the song a moment was. The transport tells its place now and then (<see cref="Sample"/>); a moment between two samples is worked out with the
/// tempo, from the mean of the samples around it, so the steps of the audio buffer do not reach the notes. When the song goes round its loop the place keeps
/// growing (every lap lies after the one before); a jump begins a new stretch.
/// </summary>
/// <param name="frequency">The ticks of a second.</param>
internal sealed class TakeClock(long frequency)
{
    private const double JumpSeconds = 0.15;   // a place further off than this is a jump and not a late sample
    private const double NearSeconds = 1.0;

    private readonly List<Place> places = [];
    private int stretch;

    // Moved: how far the place in the song was put elsewhere by a sound that was made again, without a jump of the person
    private readonly record struct Place(long Ticks, double Song, double Beat, double Tempo, int Stretch, double Moved = 0);

    /// <summary>Gets a value indicating whether a place is known.</summary>
    public bool Known => places.Count > 0;

    /// <summary>Gets the last moment the place was told, or 0.</summary>
    public long LastTicks => places.Count > 0 ? places[^1].Ticks : 0;

    /// <summary>Gets the number of the stretch that runs now: another number after a jump.</summary>
    public int Stretch => places.Count > 0 ? places[^1].Stretch : stretch;

    /// <summary>A clock that runs at one tempo from one moment.</summary>
    /// <param name="frequency">The ticks of a second.</param>
    /// <param name="ticks">The moment.</param>
    /// <param name="beat">Its beat.</param>
    /// <param name="tempo">The tempo.</param>
    /// <returns>The clock.</returns>
    public static TakeClock Fixed(long frequency, long ticks, double beat, double tempo)
    {
        TakeClock clock = new(frequency);
        clock.places.Add(new Place(ticks, beat, beat, Tempo(tempo), 0));
        return clock;
    }

    /// <summary>The place of the song at a moment.</summary>
    /// <param name="ticks">The moment.</param>
    /// <param name="songBeat">The beats from the start of the song.</param>
    /// <param name="tempo">The tempo there.</param>
    /// <param name="loop">The loop that plays, in beats, or null.</param>
    /// <param name="goesOn">Whether another place is no jump: nobody jumped, the sound was made again and the beats go on.</param>
    public void Sample(long ticks, double songBeat, double tempo, (double From, double To)? loop = null, bool goesOn = false)
    {
        if (!double.IsFinite(songBeat)) return;
        tempo = Tempo(tempo);
        if (places.Count == 0 || places[^1].Stretch != stretch)
        {
            places.Add(new Place(ticks, songBeat, songBeat, tempo, stretch));
            return;
        }

        Place last = places[^1];
        if (ticks < last.Ticks) return;
        double expected = last.Song + ((ticks - last.Ticks) / (double)frequency * last.Tempo / 60);
        double off = songBeat - expected, near = JumpSeconds * tempo / 60;
        double laps = 0;
        if (Math.Abs(off) > near && loop is { } l && l.To > l.From)
        {
            double length = l.To - l.From;
            laps = Math.Max(0, Math.Round(-off / length)) * length;
        }

        if (Math.Abs(off + laps) > near && goesOn)
        {
            double beat = last.Beat + (expected - last.Song);
            places.Add(new Place(ticks, songBeat, beat, tempo, stretch, beat - songBeat - (last.Beat - last.Song - last.Moved)));
            return;
        }

        if (Math.Abs(off + laps) > near)
        {
            stretch++;
            places.Add(new Place(ticks, songBeat, songBeat, tempo, stretch));
            return;
        }

        places.Add(new Place(ticks, songBeat, last.Beat + (songBeat - last.Song) + laps, tempo, stretch, last.Moved));
    }

    /// <summary>The song stopped: what comes next is a new stretch.</summary>
    public void Break()
    {
        if (places.Count > 0 && places[^1].Stretch == stretch) stretch++;
    }

    /// <summary>Forgets the places before a moment.</summary>
    /// <param name="ticks">The moment.</param>
    public void Forget(long ticks)
    {
        int gone = 0;
        while (gone < places.Count && places[gone].Ticks < ticks) gone++;
        if (gone > 0) places.RemoveRange(0, gone);
    }

    /// <summary>Whether one stretch without a jump holds two moments.</summary>
    /// <param name="from">The first moment.</param>
    /// <param name="to">The last moment.</param>
    /// <returns>True when the song played all the time between them.</returns>
    public bool Covers(long from, long to)
    {
        if (places.Count == 0 || places[0].Ticks > from) return false;
        Place a = places[At(from)], b = places[At(to)];
        return a.Stretch == b.Stretch && b.Stretch == places[^1].Stretch && to - b.Ticks <= frequency;
    }

    /// <summary>The beats of the laps the loop had gone round at a moment: the beat of the clock less this is the place in the song.</summary>
    /// <param name="ticks">The moment.</param>
    /// <returns>The beats.</returns>
    public double LapsAt(long ticks) => places.Count > 0 && places[At(ticks)] is var p ? p.Beat - p.Song - p.Moved : 0;

    /// <summary>The last moment of a stretch, or 0.</summary>
    /// <param name="number">The stretch.</param>
    /// <returns>The moment.</returns>
    public long EndOf(int number) => places.FindLast(p => p.Stretch == number).Ticks;

    /// <summary>The beat of a moment, growing over the laps of a loop.</summary>
    /// <param name="ticks">The moment.</param>
    /// <returns>The beat.</returns>
    public double BeatAt(long ticks)
    {
        if (places.Count == 0) return 0;
        int at = At(ticks);
        int own = places[at].Stretch;
        double near = NearSeconds * frequency, sum = 0;
        int count = 0;
        for (int i = at; i >= 0 && places[i].Stretch == own && ticks - places[i].Ticks <= near; i--) Take(places[i]);
        for (int i = at + 1; i < places.Count && places[i].Stretch == own && places[i].Ticks - ticks <= near; i++) Take(places[i]);
        if (count == 0) Take(places[at]);
        return sum / count;

        void Take(Place p)
        {
            sum += p.Beat + ((ticks - p.Ticks) / (double)frequency * p.Tempo / 60);
            count++;
        }
    }

    // the last place at or before a moment, or the first one
    private int At(long ticks)
    {
        int lo = 0, hi = places.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (places[mid].Ticks <= ticks) lo = mid + 1;
            else hi = mid;
        }

        return Math.Max(0, lo - 1);
    }

    private static double Tempo(double tempo) => double.IsFinite(tempo) && tempo > 0 ? tempo : 120;
}
