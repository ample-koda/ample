using Ample.Audio.Streaming;

namespace Ample.Audio.Live;

/// <summary>A twin that renders ahead of what is heard, so a live note comes later than its key.</summary>
public interface ILateNotes
{
    /// <summary>Gets how many frames the last live note came after its key; 0 before there was one.</summary>
    long NoteLatencyFrames { get; }
}

/// <summary>A twin whose live voice is made ahead: the note then starts on the audio thread without allocating.</summary>
internal interface IPreparedNotes
{
    /// <summary>Makes the voice of a note (never the audio thread).</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <returns>The voice, or null when this twin plays no live note here.</returns>
    object? PrepareLive(int pitch, int velocity);

    /// <summary>Starts a voice that was made, at the next frame that is rendered (the audio thread).</summary>
    /// <param name="made">What <see cref="PrepareLive"/> gave.</param>
    void StartLive(object made);
}

/// <summary>
/// An instrument block of the song that is no SoundFont, played live through its streaming twin (plan M25, LK1): a synth, a bass, a piano, a sampler, a module. A
/// note starts on the frame of its key: the twin is rendered up to that frame and goes on with the note. The wheel, the vibrato and pressure on the pitch read the twin
/// faster or slower, pressure on volume and filter works on its sound; they are of the whole instrument, as these twins have one output. The strongest key counts.
/// </summary>
public sealed class LiveTwin : LivePreparedEngine
{
    private const double MostRatio = 16;
    private const int MostFrames = (int)(Piece * MostRatio) + 2;

    private Func<IStreamingInstrument?> make;
    private IStreamingInstrument? coming;   // the twin of other values, until the audio thread takes it
    private bool given;   // its twin plays in another one now
    private Func<IStreamingInstrument?>? tried;   // the maker whose notes it was tried with
    private bool fits;
    private readonly byte[] down = new byte[17 * 128];   // 1 the key is down, 2 it is up and the pedal holds it
    private readonly bool[] pedal = new bool[17];
    private readonly int[] wheel = new int[17];
    private readonly int[] presses = new int[17];
    private readonly int[] buffer = new int[MostFrames * 2];
    private IStreamingInstrument twin;
    private Renewed? renewed;
    private bool asked;
    private int held;
    private int channelNow = 1;
    private double phase, depth, gain = 1;
    private double part;   // how far the read place lies past the frame before
    private double beforeLeft, beforeRight, nowLeft, nowRight, lowLeft, lowRight;

    /// <summary>Initializes a new instance of the <see cref="LiveTwin"/> class.</summary>
    /// <param name="make">Makes the twin, without notes of its own and long enough for hours; called again when the first one is worn out.</param>
    /// <param name="rate">The rate it is made for.</param>
    /// <param name="ownThread">Whether a thread of its own makes the notes; a test calls <see cref="LivePreparedEngine.MakeNotes"/> itself.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    public LiveTwin(Func<IStreamingInstrument?> make, int rate, bool ownThread = true, long ticksPerSecond = 0)
        : base(rate, ticksPerSecond)
    {
        ArgumentNullException.ThrowIfNull(make);
        this.make = make;
        twin = make() ?? throw new ArgumentException("no twin", nameof(make));
        if (ownThread) StartWorker();
    }

    /// <summary>Gets the block type of the twin.</summary>
    public string BlockType => twin.BlockType;

    /// <inheritdoc/>
    public override long DelayFrames => (Volatile.Read(ref twin) as ILateNotes)?.NoteLatencyFrames ?? 0;

    /// <summary>Gets the notes that are held, by a key or the pedal.</summary>
    public int Held => Volatile.Read(ref held);

    /// <summary>Gets a value indicating whether the twin has one channel (the build gives this block a mono take).</summary>
    public override bool Mono => twin.Channels == 1;

    // with the newest values: they come in before the note does
    /// <inheritdoc/>
    protected override object? Prepare(int pitch, int velocity) => ((Volatile.Read(ref coming) ?? Volatile.Read(ref twin)) as IPreparedNotes)?.PrepareLive(pitch, velocity);

    /// <summary>
    /// Plays the same block with other values from the next buffer on; the notes that sound go on (not on the audio thread). Some instruments take a value in a note that
    /// sounds (the gain of a synth, a piano), others play it from the next key on.
    /// </summary>
    /// <param name="next">The instrument made from the block now; it never played. Its twin plays here afterwards, so it is only disposed of.</param>
    /// <returns>False when the notes cannot go on in it: this one plays on as it was.</returns>
    public bool Become(LiveTwin next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!CanBecome(next)) return false;
        IStreamingInstrument fresh = next.twin;
        next.given = true;
        Volatile.Write(ref make, next.make);
        (Interlocked.Exchange(ref coming, fresh) as IDisposable)?.Dispose();   // values that never played
        return true;
    }

    /// <summary>
    /// Whether the notes of this one can go on in another (<see cref="Become"/>): tried on two twins that are thrown away, as the audio thread cannot say no any more.
    /// That takes as long as making two; the answer is kept, so it is asked once before a lock is taken.
    /// </summary>
    /// <param name="next">The instrument made from the block now.</param>
    /// <returns>True when they can.</returns>
    public bool CanBecome(LiveTwin next)
    {
        ArgumentNullException.ThrowIfNull(next);
        IStreamingInstrument now = Volatile.Read(ref twin), fresh = next.twin;
        if (now is not IRetunableInstrument || fresh is not IRetunableInstrument || now.BlockType != fresh.BlockType || now.Channels != fresh.Channels) return false;
        Func<IStreamingInstrument?> maker = Volatile.Read(ref make);
        if (ReferenceEquals(next.tried, maker)) return next.fits;
        next.fits = CanGoOver(maker, next.make);
        next.tried = maker;
        return next.fits;
    }

    private static bool CanGoOver(Func<IStreamingInstrument?> from, Func<IStreamingInstrument?> to)
    {
        IStreamingInstrument? old = from(), fresh = to();
        try
        {
            return old is not null && fresh is IRetunableInstrument able && able.TakeOver(old);
        }
        finally
        {
            (old as IDisposable)?.Dispose();
            (fresh as IDisposable)?.Dispose();
        }
    }

    // before the keys of the buffer. A twin that has no room for all the notes that sound now is tried again at the next buffer
    /// <inheritdoc/>
    protected override void Opening(int frames)
    {
        if (Volatile.Read(ref coming) is null || Interlocked.Exchange(ref coming, null) is not { } fresh) return;
        if (!((IRetunableInstrument)fresh).TakeOver(twin))
        {
            if (Interlocked.CompareExchange(ref coming, fresh, null) is not null) Trash(fresh);   // newer values came
            return;
        }

        Trash(twin);
        Volatile.Write(ref twin, fresh);
        asked = false;
    }

    /// <inheritdoc/>
    protected override void Serve(object item)
    {
        // the audio thread asked for a new twin
        Func<IStreamingInstrument?> maker = Volatile.Read(ref make);
        if (maker() is { } made) Volatile.Write(ref renewed, new Renewed(made, maker));
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        int key = (channel * 128) + pitch;
        if (down[key] != 0) twin.NoteOff(pitch);   // the same key again
        if (twin is IPreparedNotes ready)
        {
            if (Item is not { } made) return;
            ready.StartLive(made);
        }
        else if (!twin.NoteOn(pitch, velocity))
        {
            return;
        }

        channelNow = channel;
        Mark(key, 1);
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
        int key = (channel * 128) + pitch;
        if (down[key] == 0) return;
        if (pedal[channel])
        {
            Mark(key, 2);
            return;
        }

        Mark(key, 0);
        twin.NoteOff(pitch);
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        switch (controller)
        {
            case 1:
                wheel[channel] = value;
                break;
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
                wheel[channel] = 0;
                presses[channel] = 0;
                break;
        }
    }

    /// <summary>These twins have no pressure of their own: it deepens the vibrato, as a SoundFont does with it.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch, or -1.</param>
    /// <param name="value">0 to 127.</param>
    protected override void PressedSound(int channel, int pitch, int value) => presses[channel] = value;

    /// <inheritdoc/>
    protected override void Rest()
    {
        Array.Clear(wheel);
        Array.Clear(presses);
        Array.Clear(pedal);
        for (int c = 1; c <= 16; c++) End(c, 0);
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        LivePressure mode = Pressure;
        int pressed = mode is LivePressure.Volume or LivePressure.Filter or LivePressure.Pitch ? Strongest() : 0;
        double ratio = Sway(frames) * (mode == LivePressure.Pitch ? LiveExpression.Ratio(LiveExpression.PressureBend(pressed)) : 1);
        ratio = Math.Clamp(ratio, 1 / MostRatio, MostRatio);
        int sides = twin.Channels == 1 ? 1 : 2;
        bool plain = ratio == 1;
        if (plain) part = 0;
        int need = plain ? frames : (int)(part + (frames * ratio));
        Render(need, sides);
        double from = gain, to = mode == LivePressure.Volume ? LiveExpression.PressureGain(pressed) : 1, slope = (to - from) / frames;
        double open = mode == LivePressure.Filter ? LiveExpression.PressureLowPass(pressed) : 1;
        gain = to;
        for (int i = 0, read = 0; i < frames; i++)
        {
            if (plain)
            {
                Next(read++, sides);
                (beforeLeft, beforeRight) = (nowLeft, nowRight);
            }
            else
            {
                part += ratio;
                while (part >= 1 && read < need)
                {
                    (beforeLeft, beforeRight) = (nowLeft, nowRight);
                    Next(read++, sides);
                    part -= 1;
                }
            }

            double l = plain ? nowLeft : beforeLeft + ((nowLeft - beforeLeft) * part), r = plain ? nowRight : beforeRight + ((nowRight - beforeRight) * part);
            lowLeft += (l - lowLeft) * open;
            lowRight += (r - lowRight) * open;
            double g = (from + (slope * (i + 1))) / 32768;
            Add(interleaved, i * channels, channels, lowLeft * g, lowRight * g);
        }

        Renew();
    }

    /// <inheritdoc/>
    protected override int Count() => held;

    /// <inheritdoc/>
    protected override void LetGoOfAll()
    {
        if (!given) (twin as IDisposable)?.Dispose();
        (Interlocked.Exchange(ref coming, null) as IDisposable)?.Dispose();
        (Interlocked.Exchange(ref renewed, null)?.Twin as IDisposable)?.Dispose();
    }

    private void Next(int frame, int sides)
    {
        nowLeft = buffer[frame * sides];
        nowRight = buffer[(frame * sides) + sides - 1];
    }

    // the next frames of the twin; past the end of its take (hours) it is silent until the new one is there
    private void Render(int frames, int sides)
    {
        Span<int> made = buffer.AsSpan(0, frames * sides);
        made.Clear();
        int there = (int)Math.Clamp(twin.LengthFrames - twin.Position, 0, frames);
        if (there > 0) twin.Render(made[..(there * sides)], there, sides);
    }

    // a twin past the half of its take is replaced by a new one the thread made, at a moment no key is down: nothing starts again on the audio thread
    private void Renew()
    {
        if (twin.Position < twin.LengthFrames / 2) return;
        if (!asked)
        {
            asked = true;
            AskFor(this);
            return;
        }

        if (held != 0 || Volatile.Read(ref renewed) is null || Interlocked.Exchange(ref renewed, null) is not { } next) return;
        asked = false;
        if (!ReferenceEquals(next.Make, Volatile.Read(ref make)))
        {
            Trash(next.Twin);   // of the values of before: another one is asked for
            return;
        }

        Trash(twin);
        Volatile.Write(ref twin, next.Twin);
    }

    // a twin with what it was made by
    private sealed record Renewed(IStreamingInstrument Twin, Func<IStreamingInstrument?> Make);

    private int Strongest()
    {
        int most = 0;
        for (int key = 128; key < down.Length && held > 0; key++)
        {
            if (down[key] != 0) most = Math.Max(most, PressureOf(key / 128, key % 128));
        }

        return most;
    }

    // the wheel and the vibrato of the channel that played last
    private double Sway(int frames)
    {
        double wanted = LiveExpression.VibratoDepth(Math.Max(wheel[channelNow], presses[channelNow]));
        depth += (wanted - depth) * 0.1;
        if (wanted == 0 && depth < 1e-4) depth = 0;
        phase = (phase + (LiveExpression.VibratoHz * frames / Rate)) % 1;
        double ratio = RatioOf(channelNow);
        return depth == 0 ? ratio : ratio * LiveExpression.Ratio(LiveExpression.Vibrato(depth, phase));
    }

    // lets go of the notes of a channel: those the pedal holds (state 2), or all (state 0)
    private void End(int channel, byte state)
    {
        for (int p = 0; p < 128; p++)
        {
            int key = (channel * 128) + p;
            if (down[key] == 0 || (state != 0 && down[key] != state)) continue;
            Mark(key, 0);
            twin.NoteOff(p);
        }
    }

    private void Mark(int key, byte state)
    {
        if (down[key] == 0 && state != 0) Volatile.Write(ref held, held + 1);
        else if (down[key] != 0 && state == 0) Volatile.Write(ref held, held - 1);
        down[key] = state;
    }
}
