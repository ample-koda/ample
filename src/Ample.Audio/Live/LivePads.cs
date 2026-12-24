namespace Ample.Audio.Live;

/// <summary>
/// The pads of a song that has sound files of its own on some of them and no kit: those notes play the kit of the files, every other one plays another sound (the General MIDI kit). Each of
/// the two has its own queue and places its notes itself.
/// </summary>
public sealed class LivePads : LiveEngine, IDisposable
{
    private readonly LiveEngine others;
    private readonly bool[] own = new bool[128];

    /// <summary>Initializes a new instance of the <see cref="LivePads"/> class.</summary>
    /// <param name="kit">The sound files, or null when none of them can be played.</param>
    /// <param name="others">What every other note plays.</param>
    /// <param name="notes">The notes of the sound files: one whose file is not there is silent.</param>
    public LivePads(LiveKit? kit, LiveEngine others, IEnumerable<int> notes)
        : base((others ?? throw new ArgumentNullException(nameof(others))).Rate)
    {
        ArgumentNullException.ThrowIfNull(notes);
        this.others = others;
        Kit = kit;
        foreach (int note in notes.Where(n => n is >= 0 and < 128)) own[note] = true;
    }

    /// <summary>Gets the kit of the sound files, or null.</summary>
    public LiveKit? Kit { get; }

    /// <summary>The files of the pads as the block has them now (<see cref="LiveKit.Become"/>); the other sound plays on.</summary>
    /// <param name="next">The pads as they are made now.</param>
    /// <returns>False when one of the two has no files that play: nothing changes.</returns>
    public bool Become(LivePads next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return Kit is { } kit && next.Kit is { } files && kit.Become(files);
    }

    /// <inheritdoc/>
    public override int Sounding => others.Sounding + (Kit?.Sounding ?? 0);

    /// <inheritdoc/>
    public override bool Busy => others.Busy || Kit?.Busy == true;

    /// <inheritdoc/>
    public override bool Mono => others.Mono && Kit?.Mono != false;

    /// <inheritdoc/>
    public override Action<int, int, int, long>? Struck
    {
        get => others.Struck;
        set
        {
            others.Struck = value;
            if (Kit is not null) Kit.Struck = value;
        }
    }

    /// <inheritdoc/>
    public override LivePressure Pressure
    {
        get => others.Pressure;
        set
        {
            others.Pressure = value;
            if (Kit is not null) Kit.Pressure = value;
        }
    }

    /// <inheritdoc/>
    public override void RollEvery(double seconds)
    {
        others.RollEvery(seconds);
        Kit?.RollEvery(seconds);
    }

    /// <inheritdoc/>
    public override void NoteOn(int channel, int pitch, int velocity, long ticks) => Of(pitch)?.NoteOn(channel, pitch, velocity, ticks);

    /// <inheritdoc/>
    public override void NoteOff(int channel, int pitch, long ticks) => Of(pitch)?.NoteOff(channel, pitch, ticks);

    /// <inheritdoc/>
    public override void Bend(int channel, double semitones, long ticks)
    {
        others.Bend(channel, semitones, ticks);
        Kit?.Bend(channel, semitones, ticks);
    }

    /// <inheritdoc/>
    public override void Control(int channel, int controller, int value, long ticks)
    {
        others.Control(channel, controller, value, ticks);
        Kit?.Control(channel, controller, value, ticks);
    }

    /// <inheritdoc/>
    public override void Press(int channel, int pitch, int value, long ticks)
    {
        if (pitch < 0) others.Press(channel, pitch, value, ticks);
        (pitch < 0 ? Kit : Of(pitch))?.Press(channel, pitch, value, ticks);
    }

    /// <inheritdoc/>
    public override void AllOff(long ticks)
    {
        others.AllOff(ticks);
        Kit?.AllOff(ticks);
    }

    /// <inheritdoc/>
    public override void Begin(long ticks, double frames)
    {
        others.Begin(ticks, frames);
        Kit?.Begin(ticks, frames);
    }

    /// <inheritdoc/>
    public override void Render(Span<float> interleaved, int frames, int channels)
    {
        others.Render(interleaved, frames, channels);
        Kit?.Render(interleaved, frames, channels);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        (others as IDisposable)?.Dispose();
        Kit?.Dispose();
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        // a note goes to one of the two, never to a queue of this one
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value)
    {
    }

    /// <inheritdoc/>
    protected override void Rest()
    {
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
    }

    /// <inheritdoc/>
    protected override int Count() => 0;

    private LiveEngine? Of(int pitch) => pitch is >= 0 and < 128 && own[pitch] ? Kit : others;
}
