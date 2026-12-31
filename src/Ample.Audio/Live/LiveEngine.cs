using System.Diagnostics;
using Ample.Audio.Engine;

namespace Ample.Audio.Live;

/// <summary>What the pressure on a pad or a key does while it is played live.</summary>
public enum LivePressure
{
    /// <summary>What the sound itself does with it (a SoundFont: its modulators, a vibrato by default).</summary>
    Sound,

    /// <summary>Louder, up to twice (6 dB).</summary>
    Volume,

    /// <summary>Darker.</summary>
    Filter,

    /// <summary>Higher, up to two semitones.</summary>
    Pitch,

    /// <summary>The note is struck again and again while the pad is pressed, as hard as the pressure.</summary>
    Roll,
}

/// <summary>
/// A sound that is played live, buffer by buffer (plan M25, LK1): what is common to every kind. Notes, wheels, controllers and pressure come from any thread through a
/// bounded queue without locks; the audio thread takes them, places each at its frame and mixes the voices in short pieces. Nothing is allocated after it is made.
/// Half of the queue is kept for notes: a burst of wheels, controllers and pressure can lose steps of a movement, never a note, and the last value always arrives.
/// </summary>
public abstract class LiveEngine
{
    /// <summary>The frames mixed at a time: the wheel and the pressure move once in a piece (0.7 ms at 48 kHz).</summary>
    protected const int Piece = 32;

    private const int Capacity = 1024;

    /// <summary>Gets the frames a note of now is heard after its own frame because of how the instrument works (a plugin renders ahead); 0 for the rest.</summary>
    public virtual long DelayFrames => 0;

    /// <summary>Gets a value indicating whether the song plays the same instrument now, so the keys are heard in the song and not here.</summary>
    public virtual bool InSong => false;

    /// <summary>Gets a value indicating whether a key sounds now: a plugin that still starts is silent.</summary>
    public virtual bool IsReady => true;

    /// <summary>Gets a value indicating whether it did not start: a plugin that is missing or stopped.</summary>
    public virtual bool HasFailed => false;
    private const int ForNotes = Capacity / 2;   // the places movements leave free
    private const int WholeChannel = 128;   // the place of the pressure of a channel, after its keys
    private const int PerChannel = 129;
    private const double BendSeconds = 0.015;   // the wheel glides this long, as LiveBend does
    private const double StaleSeconds = 0.5;   // a key pressed longer ago than this (the output stood still) is not played any more

    private readonly LiveMessages<LiveEvent> queue = new(Capacity);
    private readonly LivePlacement placement;
    private readonly long stale;
    private readonly double[] bendWanted = new double[17];
    private readonly double[] bendNow = new double[17];
    private readonly double[] ratios = new double[17];
    private readonly byte[] pressed = new byte[17 * 128];
    private readonly byte[] struck = new byte[17 * 128];   // the velocity of a key that is down, 0 when it is up
    private readonly int[] rollIn = new int[17 * 128];   // the frames until the next stroke of a roll
    // the newest value of every movement, written by the threads that send them, and what the audio thread has played of it (-1: nothing)
    private readonly long[] newestBend = new long[17];
    private readonly int[] newestControl = new int[17 * PerChannel];
    private readonly int[] newestPressure = new int[17 * PerChannel];
    private readonly int[] playedControl = new int[17 * PerChannel];
    private readonly int[] playedPressure = new int[17 * PerChannel];
    private int behind;   // a step of a movement was dropped: the newest values are taken when the queue is empty
    private int rollFrames;
    private int lost;
    private int sounding;
    private int pressure;
    private long now;   // the time of the buffer
    private long made;   // the frames made in all
    private long opened;   // the frames made when the buffer started

    /// <summary>Initializes a new instance of the <see cref="LiveEngine"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine (a test gives its own).</param>
    protected LiveEngine(int rate, long ticksPerSecond = 0)
    {
        Rate = Math.Clamp(rate, 8000, 384_000);
        long frequency = ticksPerSecond > 0 ? ticksPerSecond : Stopwatch.Frequency;
        placement = new LivePlacement(Rate, frequency);
        stale = (long)(frequency * StaleSeconds);
        rollFrames = Rate / 8;
        Array.Fill(ratios, 1.0);
        Array.Fill(newestControl, -1);
        Array.Fill(newestPressure, -1);
        Array.Fill(playedControl, -1);
        Array.Fill(playedPressure, -1);
    }

    /// <summary>Gets the rate it plays at.</summary>
    public int Rate { get; }

    /// <summary>Gets the notes that sound, their releases too (for a meter and the tests).</summary>
    public virtual int Sounding => Volatile.Read(ref sounding);

    /// <summary>Gets a value indicating whether a note sounds or a message waits: while it is not, the sound is silence.</summary>
    public virtual bool Busy => Sounding > 0 || queue.TryPeek(out _);

    /// <summary>Gets a value indicating whether a note of the keys sounds or waits. An instrument can be busy without one: a plugin with its window open.</summary>
    public virtual bool NoteSounds => Busy;

    /// <summary>Gets a value indicating whether the build gives this block one channel: both sides are then the same, and what follows reads it as mono.</summary>
    public virtual bool Mono => false;

    /// <summary>Gets how many messages did not fit in the queue: steps of a movement, or a note, and then every note is let go.</summary>
    public long Refused => queue.Refused;

    /// <summary>
    /// Gets or sets who hears the strokes of a roll: the channel, the pitch, the velocity and the moment, on the same clock as the notes. It is called on the
    /// audio thread: it returns at once, takes no lock and allocates nothing.
    /// </summary>
    public virtual Action<int, int, int, long>? Struck { get; set; }

    /// <summary>Gets or sets what pressure does (any thread).</summary>
    public virtual LivePressure Pressure
    {
        get => (LivePressure)Volatile.Read(ref pressure);
        set => Volatile.Write(ref pressure, (int)value);
    }

    /// <summary>Sets the time between two strokes of a roll (any thread).</summary>
    /// <param name="seconds">The seconds: a sixteenth at 120 is 0.125.</param>
    public virtual void RollEvery(double seconds) =>
        Volatile.Write(ref rollFrames, (int)Math.Clamp((double.IsFinite(seconds) ? seconds : 0.125) * Rate, Rate / 100, Rate * 4));

    /// <summary>Starts a note (any thread).</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity, 1 to 127.</param>
    /// <param name="ticks">When it was played.</param>
    public virtual void NoteOn(int channel, int pitch, int velocity, long ticks)
    {
        Volatile.Write(ref newestPressure[(ChannelOf(channel) * PerChannel) + Seven(pitch)], -1);   // the pressure of the note before it on this key
        Send(new LiveEvent(LiveEventKind.On, ticks, ChannelOf(channel), Seven(pitch), Math.Clamp(velocity, 1, 127), 0));
    }

    /// <summary>Lets go of a note (any thread).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="ticks">When it was let go.</param>
    public virtual void NoteOff(int channel, int pitch, long ticks) => Send(new LiveEvent(LiveEventKind.Off, ticks, ChannelOf(channel), Seven(pitch), 0, 0));

    /// <summary>Bends a channel (any thread).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="semitones">Semitones, up to <see cref="LiveExpression.MostBend"/> either way.</param>
    /// <param name="ticks">When.</param>
    public virtual void Bend(int channel, double semitones, long ticks)
    {
        double held = LiveExpression.Bend(semitones);
        Interlocked.Exchange(ref newestBend[ChannelOf(channel)], BitConverter.DoubleToInt64Bits(held));
        Move(new LiveEvent(LiveEventKind.Bend, ticks, ChannelOf(channel), 0, 0, held));
    }

    /// <summary>Moves a controller (any thread).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="controller">The controller, 0 to 127.</param>
    /// <param name="value">0 to 127.</param>
    /// <param name="ticks">When.</param>
    public virtual void Control(int channel, int controller, int value, long ticks)
    {
        if (controller is < 0 or > 127) return;
        LiveEvent e = new(LiveEventKind.Control, ticks, ChannelOf(channel), controller, Seven(value), 0);
        if (controller is 64 or 120 or 121 or 123)
        {
            Send(e);   // these let notes go: they are as sure as a note
            return;
        }

        Volatile.Write(ref newestControl[(e.Channel * PerChannel) + controller], e.Value);
        Move(e);
    }

    /// <summary>Presses on a key or on the whole channel (any thread).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch, or -1 for the whole channel.</param>
    /// <param name="value">0 to 127.</param>
    /// <param name="ticks">When.</param>
    public virtual void Press(int channel, int pitch, int value, long ticks)
    {
        LiveEvent e = new(LiveEventKind.Pressure, ticks, ChannelOf(channel), pitch < 0 ? -1 : Seven(pitch), Seven(value), 0);
        Volatile.Write(ref newestPressure[PressurePlace(e.Channel, e.Number)], e.Value);
        Move(e);
    }

    /// <summary>Lets go of every note and puts the wheels, controllers and pressure back (any thread).</summary>
    /// <param name="ticks">When.</param>
    public virtual void AllOff(long ticks)
    {
        RestMovements();
        Send(new LiveEvent(LiveEventKind.AllOff, ticks, 1, 0, 0, 0));
    }

    /// <summary>Forgets the newest values of the wheels, controllers and pressure (any thread): part of all notes off.</summary>
    protected void RestMovements()
    {
        for (int c = 1; c <= 16; c++) Interlocked.Exchange(ref newestBend[c], 0);
        for (int i = 0; i < newestControl.Length; i++)
        {
            Volatile.Write(ref newestControl[i], -1);
            Volatile.Write(ref newestPressure[i], -1);
        }
    }

    /// <summary>Adds the next frames into a buffer (the audio thread).</summary>
    /// <param name="interleaved">The buffer to add into.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The channels of the buffer; the sound goes into the first two.</param>
    /// <param name="ticks">The time now.</param>
    public void Render(Span<float> interleaved, int frames, int channels, long ticks)
    {
        Begin(ticks, frames);
        Render(interleaved, frames, channels);
    }

    /// <summary>Starts a buffer of the device (the audio thread): the notes that came in since the last one get their places in it.</summary>
    /// <param name="ticks">The time now.</param>
    /// <param name="frames">The frames of the buffer at the rate of this sound; not whole when the device has another rate.</param>
    public virtual void Begin(long ticks, double frames)
    {
        placement.Begin(ticks, frames);
        now = ticks;
        opened = made;
        if (Interlocked.Exchange(ref lost, 0) != 0) Recover();
    }

    /// <summary>Adds the next frames of the buffer that <see cref="Begin"/> started; a chain that reads this sound may ask for them in parts.</summary>
    /// <param name="interleaved">The buffer to add into.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The channels of the buffer.</param>
    public virtual void Render(Span<float> interleaved, int frames, int channels)
    {
        int before = (int)Math.Min(int.MaxValue, made - opened);
        Opening(frames);
        for (int at = 0; at < frames;)
        {
            int until = Math.Min(frames, at + Piece);
            bool empty = true;
            while (queue.TryPeek(out LiveEvent e))
            {
                int frame = placement.FrameOf(e.Ticks) - before;
                if (frame > at)
                {
                    until = Math.Min(until, frame);
                    empty = false;
                    break;
                }

                queue.Skip();
                if (e.Kind != LiveEventKind.On || now - e.Ticks <= stale) Take(e);
                else Discard(e.Item);
            }

            if (empty && Interlocked.Exchange(ref behind, 0) != 0) CatchUp();
            int count = until - at;
            Glide(count);
            Roll(before + at, count);
            Mix(interleaved.Slice(at * channels, count * channels), count, channels);
            at = until;
        }

        made += frames;
        Volatile.Write(ref sounding, Count());
    }

    /// <summary>What a key becomes on its way to the audio thread.</summary>
    protected enum LiveNote
    {
        /// <summary>It starts.</summary>
        On,

        /// <summary>It is let go.</summary>
        Off,

        /// <summary>It is struck again by a roll.</summary>
        Stroke,

        /// <summary>Every note is let go.</summary>
        AllOff,
    }

    /// <summary>Gets what was made for the note that starts now (<see cref="Start"/> reads it), or null.</summary>
    protected object? Item { get; private set; }

    /// <summary>Passes a note on to the audio thread (for an engine that makes something for each note first).</summary>
    /// <param name="what">What happens.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="ticks">When.</param>
    /// <param name="item">What was made for it, or null.</param>
    protected void Pass(LiveNote what, int channel, int pitch, int velocity, long ticks, object? item)
    {
        LiveEventKind kind = what switch
        {
            LiveNote.On => LiveEventKind.On,
            LiveNote.Off => LiveEventKind.Off,
            LiveNote.Stroke => LiveEventKind.Stroke,
            _ => LiveEventKind.AllOff,
        };
        if (what == LiveNote.On) Volatile.Write(ref newestPressure[PressurePlace(channel, pitch)], -1);
        Send(new LiveEvent(kind, ticks, channel, pitch, velocity, 0) { Item = item });
    }

    /// <summary>Something that was made for a note is not used (the audio thread).</summary>
    /// <param name="item">The item, or null.</param>
    protected virtual void Discard(object? item)
    {
    }

    /// <summary>The next frames start (before their first piece).</summary>
    /// <param name="frames">How many.</param>
    protected virtual void Opening(int frames)
    {
    }

    /// <summary>A roll strikes a pad that is pressed.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="ticks">The time of the buffer.</param>
    protected virtual void Strike(int channel, int pitch, int velocity, long ticks) => Start(channel, pitch, velocity);

    /// <summary>Adds a frame into the first two channels of a buffer.</summary>
    /// <param name="interleaved">The buffer.</param>
    /// <param name="at">The place of the frame.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="left">The left sample.</param>
    /// <param name="right">The right sample.</param>
    protected static void Add(Span<float> interleaved, int at, int channels, double left, double right)
    {
        if (channels == 1)
        {
            interleaved[at] += (float)((left + right) * 0.5);
            return;
        }

        interleaved[at] += (float)left;
        interleaved[at + 1] += (float)right;
    }

    /// <summary>The pitch ratio of the wheel of a channel in this piece.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The ratio, 1 in the middle.</returns>
    protected double RatioOf(int channel) => ratios[channel];

    /// <summary>The wheel of a channel in this piece.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Semitones.</returns>
    protected double BendOf(int channel) => bendNow[channel];

    /// <summary>Gets when the act that is handed on now was played.</summary>
    protected long NoteTicks { get; private set; }

    /// <summary>Gets the time of the buffer.</summary>
    protected long BufferTicks => now;

    /// <summary>Pressure that this engine turns into volume, a filter or the pitch: for a sound that does it some other way.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch, or -1.</param>
    /// <param name="value">0 to 127.</param>
    protected virtual void PressedElse(int channel, int pitch, int value)
    {
    }

    /// <summary>The pressure on a key.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <returns>0 to 127.</returns>
    protected int PressureOf(int channel, int pitch) => pressed[(channel * 128) + pitch];

    /// <summary>A note starts.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    protected abstract void Start(int channel, int pitch, int velocity);

    /// <summary>A key goes up.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    protected abstract void LetGo(int channel, int pitch);

    /// <summary>A controller moved.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="controller">The controller.</param>
    /// <param name="value">0 to 127.</param>
    protected abstract void Moved(int channel, int controller, int value);

    /// <summary>Pressure on a key (every key of the channel for -1) that goes to the sound itself (<see cref="LivePressure.Sound"/>).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch, or -1.</param>
    /// <param name="value">0 to 127.</param>
    protected abstract void PressedSound(int channel, int pitch, int value);

    /// <summary>Everything is let go and back to rest.</summary>
    protected abstract void Rest();

    /// <summary>Adds the voices of a piece.</summary>
    /// <param name="interleaved">The piece of the buffer.</param>
    /// <param name="frames">Its frames, at most <see cref="Piece"/>.</param>
    /// <param name="channels">The channels of the buffer.</param>
    protected abstract void Mix(Span<float> interleaved, int frames, int channels);

    /// <summary>Counts the notes that sound.</summary>
    /// <returns>The number.</returns>
    protected abstract int Count();

    private static int ChannelOf(int channel) => Math.Clamp(channel, 1, 16);

    private static int Seven(int value) => Math.Clamp(value, 0, 127);

    private static int PressurePlace(int channel, int pitch) => (channel * PerChannel) + (pitch < 0 ? WholeChannel : pitch);

    // a step of a movement: dropped when half of the queue is taken; the newest value then follows by itself
    private void Move(in LiveEvent e)
    {
        if (!queue.TryWrite(e, ForNotes)) Volatile.Write(ref behind, 1);
    }

    // the queue is empty and steps were dropped: every movement goes to its newest value
    private void CatchUp()
    {
        for (int c = 1; c <= 16; c++)
        {
            bendWanted[c] = BitConverter.Int64BitsToDouble(Interlocked.Read(ref newestBend[c]));
            for (int n = 0; n < PerChannel; n++)
            {
                int place = (c * PerChannel) + n;
                int control = Volatile.Read(ref newestControl[place]), press = Volatile.Read(ref newestPressure[place]);
                if (control >= 0 && control != playedControl[place]) Take(new LiveEvent(LiveEventKind.Control, 0, c, n, control, 0));
                if (press < 0 || press == playedPressure[place]) continue;
                Take(new LiveEvent(LiveEventKind.Pressure, 0, c, n == WholeChannel ? -1 : n, press, 0));
            }
        }
    }

    private void Send(in LiveEvent e)
    {
        if (!queue.TryWrite(e)) Volatile.Write(ref lost, 1);
    }

    // a message was lost, and it may have been a key that went up: nothing of what is in the queue is played and every note is let go, so none hangs
    private void Recover()
    {
        for (int i = 0; i < Capacity && queue.TryPeek(out LiveEvent gone); i++)
        {
            queue.Skip();
            Discard(gone.Item);
        }

        AllAtRest();
    }

    private void AllAtRest()
    {
        NoteTicks = now;
        Array.Clear(bendWanted);
        Array.Clear(pressed);
        Array.Clear(struck);
        Array.Fill(playedControl, -1);
        Array.Fill(playedPressure, -1);
        Rest();
    }

    private void Take(in LiveEvent e)
    {
        int key = (e.Channel * 128) + Math.Max(0, e.Number);
        NoteTicks = e.Ticks > 0 ? e.Ticks : now;
        switch (e.Kind)
        {
            case LiveEventKind.On:
                struck[key] = (byte)e.Value;
                pressed[key] = 0;
                playedPressure[PressurePlace(e.Channel, e.Number)] = -1;
                Item = e.Item;
                Start(e.Channel, e.Number, e.Value);
                Item = null;
                break;
            case LiveEventKind.Stroke:
                Item = e.Item;
                if (pressed[key] > 0) Start(e.Channel, e.Number, e.Value);
                else Discard(e.Item);   // the pad was let go meanwhile
                Item = null;
                break;
            case LiveEventKind.Off:
                struck[key] = 0;
                pressed[key] = 0;
                LetGo(e.Channel, e.Number);
                break;
            case LiveEventKind.Bend:
                bendWanted[e.Channel] = e.Bend;
                break;
            case LiveEventKind.Control:
                playedControl[(e.Channel * PerChannel) + e.Number] = e.Value;
                Moved(e.Channel, e.Number, e.Value);
                break;
            case LiveEventKind.Pressure:
                playedPressure[PressurePlace(e.Channel, e.Number)] = e.Value;
                PressTaken(e.Channel, e.Number, e.Value);
                break;
            default:
                AllAtRest();
                break;
        }
    }

    private void PressTaken(int channel, int pitch, int value)
    {
        if (Pressure == LivePressure.Sound)
        {
            PressedSound(channel, pitch, value);
            return;
        }

        if (Pressure != LivePressure.Roll) PressedElse(channel, pitch, value);

        int first = pitch < 0 ? 0 : pitch, last = pitch < 0 ? 127 : pitch;
        for (int p = first; p <= last; p++)
        {
            int key = (channel * 128) + p;
            if (struck[key] == 0) continue;   // pressure on a key that is up has nothing to press on
            if (pressed[key] == 0 && value > 0) rollIn[key] = Volatile.Read(ref rollFrames);   // the stroke of the pad itself was the first
            pressed[key] = (byte)value;
        }
    }

    private void Glide(int frames)
    {
        double step = 1 - EngineMath.Exp(-frames / (BendSeconds * Rate));
        for (int c = 1; c <= 16; c++)
        {
            double wanted = bendWanted[c], at = bendNow[c];
            if (wanted == at) continue;
            at += (wanted - at) * step;
            if (Math.Abs(wanted - at) < 1e-4) at = wanted;
            bendNow[c] = at;
            ratios[c] = LiveExpression.Ratio(at);
        }
    }

    // the strokes of the pads that are pressed; a stroke falls on the piece its time is in; `at` is its frame in the buffer of the device
    private void Roll(int at, int frames)
    {
        if (Pressure != LivePressure.Roll) return;
        int every = Volatile.Read(ref rollFrames);
        for (int key = 128; key < pressed.Length; key++)
        {
            if (pressed[key] == 0) continue;
            if (rollIn[key] <= 0)
            {
                rollIn[key] += every;
                Strike(key / 128, key % 128, pressed[key], now);
                Struck?.Invoke(key / 128, key % 128, pressed[key], placement.TicksOf(at));
            }

            rollIn[key] -= frames;
        }
    }

    private enum LiveEventKind : byte
    {
        On,
        Off,
        Stroke,
        Bend,
        Control,
        Pressure,
        AllOff,
    }

    private readonly record struct LiveEvent(LiveEventKind Kind, long Ticks, int Channel, int Number, int Value, double Bend)
    {
        public object? Item { get; init; }
    }
}
