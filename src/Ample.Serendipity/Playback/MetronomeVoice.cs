namespace Ample.Serendipity.Playback;

/// <summary>The beats of a song in frames of the output: worked out on the window's thread, read by the audio thread. It never changes once it is made.</summary>
/// <param name="Frames">The frame of every beat from the start of the song, in order.</param>
/// <param name="Strong">Whether the beat is the first of a bar.</param>
public sealed record BeatMap(long[] Frames, bool[] Strong)
{
    /// <summary>The beats of a song: one for every beat of the meter of each bar, also after a later tempo or meter.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bars">How many bars.</param>
    /// <param name="rate">The frames of a second.</param>
    /// <returns>The map.</returns>
    public static BeatMap Of(Ample.Language.ProjectInfo? project, int bars, int rate)
    {
        List<long> frames = [];
        List<bool> strong = [];
        for (int bar = 1; bar <= Math.Max(1, bars); bar++)
        {
            int beats = Math.Max(1, Ample.Language.SongPlaces.MeterAt(project, bar).Top);
            for (int beat = 0; beat < beats; beat++)
            {
                frames.Add((long)Math.Round(Ample.Language.SongPlaces.SecondsAt(project, bar + (beat / (double)beats)) * rate));
                strong.Add(beat == 0);
            }
        }

        return new BeatMap([.. frames], [.. strong]);
    }

    /// <summary>The first beat at or after a frame (the audio thread: no memory).</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>Its place in the list; the length of the list when there is none.</returns>
    public int FirstFrom(long frame)
    {
        int low = 0, high = Frames.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (Frames[mid] < frame) low = mid + 1;
            else high = mid;
        }

        return low;
    }
}

/// <summary>
/// The metronome while the song plays (issue 71): two short clicks that are in memory beforehand, a high one for beat 1 and a low one for the others, played beside the song on the output of
/// the Studio. So it is heard only: no build, export or take has it. The window tells it where the song is (<see cref="Follow"/>); between two
/// reports it runs on the clock of the mix, and it knows the
/// loop, so the first beat after a loop return clicks in time. Nothing is asked of memory on the audio thread.
/// </summary>
public sealed class MetronomeVoice : IAudioVoice, IClockedVoice
{
    /// <summary>How far the song may be from where the clock says before the clicks move: a report is read between two buffers and can be one off.</summary>
    public const double DriftSeconds = 0.012;

    private sealed record Place(BeatMap Beats, long Song, long Mix, long LoopFrom, long LoopTo);

    private readonly int channels;
    private readonly float[] high;
    private readonly float[] low;
    private Place? place;
    private long buffer;
    private float gain = 0.25f;
    private float[]? tail;
    private int tailAt;

    /// <summary>Initializes a new instance of the <see cref="MetronomeVoice"/> class.</summary>
    /// <param name="rate">The frames of a second.</param>
    /// <param name="channels">The channels of the output.</param>
    public MetronomeVoice(int rate, int channels)
    {
        Rate = Math.Max(8000, rate);
        this.channels = Math.Max(1, channels);
        high = Click(Rate, 1500);
        low = Click(Rate, 1000);
    }

    /// <inheritdoc/>
    public string Name => "metronome";

    /// <summary>Gets the frames of a second.</summary>
    public int Rate { get; }

    /// <summary>Gets or sets how loud it is, in dB.</summary>
    public double Decibels
    {
        get => 20 * Math.Log10(Volatile.Read(ref gain));
        set => Volatile.Write(ref gain, (float)Math.Pow(10, Math.Clamp(double.IsFinite(value) ? value : -12, -40, 0) / 20));
    }

    /// <summary>Tells where the song is (the window's thread).</summary>
    /// <param name="beats">The beats of the song at <see cref="Rate"/>.</param>
    /// <param name="song">The frame of the song that plays next.</param>
    /// <param name="mix">The frame of the mix clock at that moment.</param>
    /// <param name="loopFrom">The first frame of the loop.</param>
    /// <param name="loopTo">The frame after it; no loop when it is not after the start.</param>
    public void Follow(BeatMap beats, long song, long mix, long loopFrom = 0, long loopTo = 0)
    {
        Place? now = Volatile.Read(ref place);
        if (now is not null && ReferenceEquals(now.Beats, beats) && now.LoopFrom == loopFrom && now.LoopTo == loopTo && Math.Abs(At(now, mix) - song) < DriftSeconds * Rate) return;
        Volatile.Write(ref place, new Place(beats, song, mix, loopFrom, loopTo));
    }

    /// <summary>The song does not play: no more clicks, also not the ones that were on their way.</summary>
    public void Rest() => Volatile.Write(ref place, null);

    /// <inheritdoc/>
    public void BufferStartsAt(long frame) => buffer = frame;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        Tail(interleaved, 0, frames);
        if (Volatile.Read(ref place) is not { } now) return true;
        bool loops = now.LoopTo > now.LoopFrom;
        long at = At(now, buffer);
        int done = 0;
        while (done < frames)
        {
            int run = frames - done;
            if (loops && at < now.LoopTo) run = (int)Math.Min(run, now.LoopTo - at);
            for (int i = now.Beats.FirstFrom(at); i < now.Beats.Frames.Length && now.Beats.Frames[i] < at + run; i++)
            {
                tail = now.Beats.Strong[i] ? high : low;
                tailAt = 0;
                Tail(interleaved, done + (int)(now.Beats.Frames[i] - at), frames);
            }

            done += run;
            at += run;
            if (loops && at >= now.LoopTo) at = now.LoopFrom;
        }

        return true;
    }

    // the frame of the song at a frame of the mix clock, round the loop
    private static long At(Place place, long mix)
    {
        long at = place.Song + (mix - place.Mix), length = place.LoopTo - place.LoopFrom;
        return length > 0 && at >= place.LoopTo && place.Song < place.LoopTo ? place.LoopFrom + ((at - place.LoopFrom) % length) : at;
    }

    // adds what is left of the click that sounds, from a frame of the buffer on
    private void Tail(Span<float> into, int from, int frames)
    {
        if (tail is not { } click) return;
        float g = Volatile.Read(ref gain);
        for (int f = from; f < frames && tailAt < click.Length; f++, tailAt++)
        {
            for (int c = 0; c < channels; c++) into[(f * channels) + c] += click[tailAt] * g;
        }

        if (tailAt >= click.Length) tail = null;
    }

    private static float[] Click(int rate, double hertz)
    {
        float[] made = new float[rate / 25];   // 40 ms
        for (int i = 0; i < made.Length; i++)
        {
            double t = i / (double)rate;
            made[i] = (float)(Math.Sin(2 * Math.PI * hertz * t) * Math.Min(1, t / 0.001) * Math.Exp(-t * 120));
        }

        return made;
    }
}
