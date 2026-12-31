namespace Ample.Audio.Live;

/// <summary>An instrument that runs once and plays the song and the keys together (a plugin). Every call but <see cref="IDisposable.Dispose"/> comes from the audio thread.</summary>
public interface ISharedKeys : IDisposable
{
    /// <summary>Gets the frames a key is heard after it was pressed.</summary>
    long DelayFrames { get; }

    /// <summary>Gets a value indicating whether the song plays the instrument now: the keys are then heard in the song, and <see cref="Render"/> gives silence.</summary>
    bool InSong { get; }

    /// <summary>Gets a value indicating whether a key sounds or rings out.</summary>
    bool Sounds { get; }

    /// <summary>Gets a value indicating whether a key sounds, also when the instrument runs for something else (its window).</summary>
    bool KeySounds => Sounds;

    /// <summary>Gets a value indicating whether the instrument was started: a key before that is silent.</summary>
    bool IsReady => true;

    /// <summary>Gets a value indicating whether the last try to start it failed; it can be tried again.</summary>
    bool HasFailed => false;

    /// <summary>A key goes down.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="ticks">When.</param>
    void NoteOn(int pitch, int velocity, long ticks);

    /// <summary>A key goes up.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="ticks">When.</param>
    void NoteOff(int pitch, long ticks);

    /// <summary>A controller moves.</summary>
    /// <param name="controller">The controller.</param>
    /// <param name="value">0 to 127.</param>
    /// <param name="ticks">When.</param>
    void Control(int controller, int value, long ticks);

    /// <summary>The wheel moves.</summary>
    /// <param name="semitones">Semitones.</param>
    /// <param name="ticks">When.</param>
    void Bend(double semitones, long ticks);

    /// <summary>Pressure.</summary>
    /// <param name="pitch">The key, or -1 for the channel.</param>
    /// <param name="value">0 to 127.</param>
    /// <param name="ticks">When.</param>
    void Press(int pitch, int value, long ticks);

    /// <summary>Every key goes up and every movement goes back.</summary>
    /// <param name="ticks">When.</param>
    void Rest(long ticks);

    /// <summary>Gives the sound of the keys while the song does not play the instrument.</summary>
    /// <param name="stereo">Two floats per frame.</param>
    /// <param name="frames">The frames.</param>
    void Render(Span<float> stereo, int frames);
}

/// <summary>
/// The keys on an instrument they share with the song (plan M25). The pedal stays with the keys: it holds their notes here, so it never holds a note of the song. The
/// wheel, the other controllers and pressure go to the instrument, and so also move the notes of the song that sound in it, as in other programs.
/// </summary>
public sealed class LiveShared : LiveEngine, IDisposable
{
    private const int BendEvery = 256;   // the frames between two steps of the wheel

    private readonly ISharedKeys keys;
    private readonly float[] sound = new float[Piece * 2];
    private readonly byte[] down = new byte[17 * 128];   // 1 the key is down, 2 it is up and the pedal holds it
    private readonly bool[] pedal = new bool[17];
    private int held;
    private int channelNow = 1;
    private double bent;
    private int sinceBend;

    /// <summary>Initializes a new instance of the <see cref="LiveShared"/> class.</summary>
    /// <param name="keys">The instrument.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    public LiveShared(ISharedKeys keys, int rate, long ticksPerSecond = 0)
        : base(rate, ticksPerSecond) => this.keys = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <inheritdoc/>
    public override long DelayFrames => keys.DelayFrames;

    /// <inheritdoc/>
    public override bool InSong => keys.InSong;

    /// <inheritdoc/>
    public override bool IsReady => keys.IsReady;

    /// <inheritdoc/>
    public override bool HasFailed => keys.HasFailed;

    /// <inheritdoc/>
    public override bool Busy => base.Busy || keys.Sounds;

    /// <inheritdoc/>
    public override bool NoteSounds => base.Busy || keys.KeySounds;

    /// <inheritdoc/>
    public void Dispose()
    {
        keys.Dispose();   // it lets go of what is down
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        int key = (channel * 128) + pitch;
        if (down[key] != 0) keys.NoteOff(pitch, NoteTicks);   // the same key again
        else held++;
        down[key] = 1;
        channelNow = channel;
        keys.NoteOn(pitch, velocity, NoteTicks);
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
        int key = (channel * 128) + pitch;
        if (down[key] == 0) return;
        if (pedal[channel]) down[key] = 2;
        else Up(key);
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        switch (controller)
        {
            case 64:
                pedal[channel] = value >= 64;
                if (!pedal[channel]) End(channel, 2);
                break;
            case 120:
            case 123:
                pedal[channel] = false;
                End(channel, 0);
                break;
            case 121:
                keys.Bend(0, NoteTicks);
                keys.Press(-1, 0, NoteTicks);
                break;
            default:
                keys.Control(controller, value, NoteTicks);
                break;
        }
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value) => keys.Press(pitch, value, NoteTicks);

    /// <inheritdoc/>
    protected override void PressedElse(int channel, int pitch, int value) => keys.Press(pitch, value, NoteTicks);   // its sound can be the song's: the plugin decides what pressure does

    /// <inheritdoc/>
    protected override void Rest()
    {
        Array.Clear(down);
        Array.Clear(pedal);
        (held, bent) = (0, 0);
        keys.Rest(NoteTicks);
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        sinceBend += frames;
        double wheel = BendOf(channelNow);
        if (wheel != bent && (sinceBend >= BendEvery || wheel == 0))
        {
            (bent, sinceBend) = (wheel, 0);
            keys.Bend(wheel, BufferTicks);
        }

        Span<float> piece = sound.AsSpan(0, frames * 2);
        keys.Render(piece, frames);
        for (int i = 0; i < frames; i++) Add(interleaved, i * channels, channels, piece[i * 2], piece[(i * 2) + 1]);
    }

    /// <inheritdoc/>
    protected override int Count() => held;

    private void Up(int key)
    {
        down[key] = 0;
        held--;
        keys.NoteOff(key % 128, NoteTicks);
    }

    // lets go of the notes of a channel: those the pedal holds (state 2), or all (state 0)
    private void End(int channel, byte state)
    {
        for (int key = channel * 128; key < (channel + 1) * 128; key++)
        {
            if (down[key] != 0 && (state == 0 || down[key] == state)) Up(key);
        }
    }
}
