namespace Ample.Serendipity.Playback;

/// <summary>
/// The output stage of a Perform deck on the master (PF15): it renders the deck's voice into a buffer of its own, hands that sound to the headphone cue when the
/// deck's CUE is on (before the fader, so a deck the audience does not hear yet can be heard in the headphones), and adds it into the master at the deck's
/// fader. The cue only reads the deck's buffer, it never writes into the master. A new fader value is reached over one buffer, so a move does not click.
/// Nothing here allocates on the audio thread.
/// </summary>
public sealed class DeckOutput : IAudioVoice, IClockedVoice
{
    private readonly IAudioVoice inner;
    private readonly CueBus? cue;
    private readonly float[] own;
    private readonly int channels;
    private int cueOn;
    private float fader = 1f;
    private float applied = float.NaN;   // no buffer yet: the first one takes the fader as it is, so a closed deck never blips
    private float trim = 1f;
    private float trimNow = 1f;
    private float peak;

    /// <summary>Initializes a new instance of the <see cref="DeckOutput"/> class.</summary>
    /// <param name="inner">The deck's voice (it adds into the buffer it gets).</param>
    /// <param name="cue">The headphone cue, or null when there is none.</param>
    /// <param name="channels">The channels of the master.</param>
    /// <param name="maxFrames">The largest buffer the master asks for.</param>
    public DeckOutput(IAudioVoice inner, CueBus? cue, int channels, int maxFrames = CueBus.MaxFrames)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        this.cue = cue;
        this.channels = Math.Clamp(channels, 1, 8);
        own = new float[Math.Max(1, maxFrames) * this.channels];
    }

    /// <inheritdoc/>
    public string Name => inner.Name;

    /// <summary>Gets the deck's voice.</summary>
    public IAudioVoice Inner => inner;

    /// <summary>Gets or sets whether the deck is heard in the headphones (any thread).</summary>
    public bool Cue
    {
        get => Volatile.Read(ref cueOn) != 0;
        set => Volatile.Write(ref cueOn, value ? 1 : 0);
    }

    /// <summary>Gets or sets the deck's fader on the master, 0 to 1 (any thread); the cue is before it.</summary>
    public float Fader
    {
        get => Volatile.Read(ref fader);
        set => Volatile.Write(ref fader, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f);
    }

    /// <summary>Gets or sets the trim of the channel (PF16), a gain of 0.25 to 4 before the cue, the meter and the fader (any thread).</summary>
    public float Trim
    {
        get => Volatile.Read(ref trim);
        set => Volatile.Write(ref trim, float.IsFinite(value) ? Math.Clamp(value, 0.25f, 4f) : 1f);
    }

    /// <summary>Takes the loudest sample since the last call, after the trim and before the fader (the channel meter; the audio thread only stores it).</summary>
    /// <returns>The peak, 0 to 1 and above.</returns>
    public float TakePeak() => Interlocked.Exchange(ref peak, 0f);

    /// <inheritdoc/>
    public void BufferStartsAt(long frame)
    {
        if (inner is IClockedVoice clocked) clocked.BufferStartsAt(frame);
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        int n = Math.Min(frames, own.Length / channels);
        Span<float> mine = own.AsSpan(0, n * channels);
        mine.Clear();
        bool goesOn = inner.Render(mine, n);
        float trimTo = Trim, trimFrom = trimNow, loudest = 0f;
        for (int f = 0; f < n; f++)
        {
            float g = trimFrom == trimTo ? trimTo : trimFrom + ((trimTo - trimFrom) * (f + 1) / n);
            int at = f * channels;
            for (int c = 0; c < channels; c++)
            {
                float v = mine[at + c] * g;
                mine[at + c] = v;
                float a = Math.Abs(v);
                if (a > loudest) loudest = a;
            }
        }

        trimNow = trimTo;
        if (loudest > Volatile.Read(ref peak)) Volatile.Write(ref peak, loudest);
        if (cue is { } bus && Cue) bus.AddCue(mine, n, channels);
        float to = Fader, from = float.IsNaN(applied) ? to : applied;
        applied = from;
        if (from == 0f && to == 0f)
        {
            return goesOn;
        }

        for (int f = 0; f < n; f++)
        {
            float g = from == to ? to : from + ((to - from) * (f + 1) / n);
            int at = f * channels;
            for (int c = 0; c < channels; c++) interleaved[at + c] += mine[at + c] * g;
        }

        applied = to;
        return goesOn;
    }
}
