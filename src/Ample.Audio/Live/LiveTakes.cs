using Ample.Audio.Streaming;

namespace Ample.Audio.Live;

/// <summary>Makes the take of one note.</summary>
/// <param name="pitch">The pitch.</param>
/// <param name="velocity">The velocity.</param>
/// <param name="held">The frames the key is held, or -1 while that is not known (as long as the maker allows).</param>
/// <returns>The take from the start of the note, or null when it has none.</returns>
public delegate IStreamingInstrument? LiveTakeMaker(int pitch, int velocity, long held);

/// <summary>
/// An instrument block that has no live notes of its own, played live as the build plays it (plan M25, round 2): each key gets the take of its own note, held long.
/// When the key goes up the take is made again with the length the key had, run up to the same place off the audio thread, and it takes over there: until that place
/// the two are the same samples, after it the release sounds as in a build. A sung line (a take without a release of its own) fades. Every note has its own wheel,
/// volume and filter.
/// </summary>
public sealed class LiveTakes : LivePreparedEngine
{
    private const int Places = 48;
    private const int MostFrames = (Piece * 16) + 2;
    private const double Margin = 0.03;   // the seconds ahead a release is made for
    private const double FadeSeconds = 0.01;
    private const double QuietSeconds = 0.5;   // a released note that is silent this long is over

    private const double LevelSeconds = 0.02;   // a level that is turned glides this long

    private Source source;   // of the values of now: a note that sounds keeps the one it was struck with
    private readonly bool releases;
    private readonly bool followsVelocity;
    private readonly IReadOnlyList<int> ahead;
    private readonly Voice[] voices = new Voice[Places];
    private readonly int[] buffer = new int[MostFrames * 2];
    private readonly bool[] pedal = new bool[17];
    private readonly int[] wheel = new int[17];
    private readonly int fade;
    private readonly int margin;
    private readonly int glide;
    private double phase;
    private long struck;
    private int nextAhead;

    /// <summary>Initializes a new instance of the <see cref="LiveTakes"/> class.</summary>
    /// <param name="make">Makes the take of a note.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="mono">Whether the build gives the block a mono take.</param>
    /// <param name="releases">Whether the block has a release of its own; false: a key that goes up fades the sound.</param>
    /// <param name="followsVelocity">Whether the take is softer for a softer note; false: the level is turned down here.</param>
    /// <param name="ahead">Pitches whose take is asked for before they are played, for a maker that keeps them.</param>
    /// <param name="ownThread">Whether a thread of its own makes the notes.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    /// <param name="level">The level of the block that is in every take (its gain as a factor), or 0 when it is not known: other values then need another sound.</param>
    public LiveTakes(
        LiveTakeMaker make, int rate, bool mono, bool releases = true, bool followsVelocity = true, IReadOnlyList<int>? ahead = null,
        bool ownThread = true, long ticksPerSecond = 0, double level = 0)
        : base(rate, ticksPerSecond)
    {
        ArgumentNullException.ThrowIfNull(make);
        source = new Source(make, level);
        this.releases = releases;
        this.followsVelocity = followsVelocity;
        this.ahead = ahead ?? [];
        Mono = mono;
        fade = Math.Max(1, (int)(Rate * FadeSeconds));
        margin = (int)(Rate * Margin);
        glide = Math.Max(1, (int)(Rate * LevelSeconds));
        for (int i = 0; i < voices.Length; i++) voices[i] = new Voice();
        if (ownThread) StartWorker();
    }

    /// <inheritdoc/>
    public override bool Mono { get; }

    /// <summary>
    /// Whether <see cref="Become"/> can play the values of another: both say their level, and the block gives the same kind of take.
    /// </summary>
    /// <param name="next">The instrument made from the block now.</param>
    /// <returns>True when it can.</returns>
    public bool CanBecome(LiveTakes next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return Volatile.Read(ref source).Level > 0 && Volatile.Read(ref next.source).Level > 0
            && next.Mono == Mono && next.releases == releases && next.followsVelocity == followsVelocity && next.Rate == Rate && ahead.Count + next.ahead.Count == 0;
    }

    /// <summary>
    /// Plays the same block with other values from the next key on (not on the audio thread). A note that sounds goes on as it was struck, its release too, and glides
    /// to the level of now.
    /// </summary>
    /// <param name="next">The instrument made from the block now; only its maker is used, so it can be disposed of.</param>
    /// <returns>False when it cannot: this one plays on as it was.</returns>
    public bool Become(LiveTakes next)
    {
        if (!CanBecome(next)) return false;
        Volatile.Write(ref source, Volatile.Read(ref next.source));
        return true;
    }

    /// <inheritdoc/>
    protected override object? Prepare(int pitch, int velocity)
    {
        Source from = Volatile.Read(ref source);
        return from.Make(pitch, velocity, -1) is { } take ? new Made(take, from) : null;
    }

    /// <inheritdoc/>
    protected override bool Ahead()
    {
        if (nextAhead >= ahead.Count) return false;
        (Volatile.Read(ref source).Make(ahead[nextAhead++], 100, -1) as IDisposable)?.Dispose();
        return nextAhead < ahead.Count;
    }

    /// <inheritdoc/>
    protected override void Serve(object item)
    {
        if (item is not Voice v) return;
        // the audio thread wrote these before it asked, and leaves them alone until the answer is taken
        IStreamingInstrument? ending = v.From!.Make(v.Pitch, v.Velocity, v.EndAt);
        if (ending is ISeekableInstrument seekable && v.EndAt > 1)
        {
            // up to one frame before the place, and that frame rendered here: the silent steps of a long note are not made on the audio thread
            seekable.SkipTo(v.EndAt - 1);
            Span<int> scratch = stackalloc int[2];
            seekable.Render(scratch[..seekable.Channels], 1, seekable.Channels);
        }

        Volatile.Write(ref v.Answer, ending ?? (object)NoRelease.Instance);
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        if (Item is not Made { Take: { } take, From: { } from }) return;
        foreach (Voice v in voices)
        {
            if (v.On && v.Held && v.Channel == channel && v.Pitch == pitch) Release(v);
        }

        Voice free = Free();
        Clear(free);
        (free.Take, free.From, free.Channel, free.Pitch, free.Velocity, free.Order) = (take, from, channel, pitch, velocity, ++struck);
        free.Turned = free.TurnTo = TurnOf(from);
        free.TurnLeft = 0;
        free.Level = followsVelocity ? 1 : velocity / 100.0;
        free.On = free.Held = true;
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch)
    {
        foreach (Voice v in voices)
        {
            if (!v.On || !v.Held || v.Channel != channel || v.Pitch != pitch) continue;
            if (pedal[channel]) v.Waiting = true;
            else Release(v);
        }
    }

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        if (controller == 1) wheel[channel] = value;
        else if (controller == 121) wheel[channel] = 0;
        else if (controller == 64) pedal[channel] = value >= 64;
        bool all = controller is 120 or 123;
        if (all) pedal[channel] = false;
        if (!all && (controller != 64 || pedal[channel])) return;
        foreach (Voice v in voices)
        {
            if (v.On && v.Held && v.Channel == channel && (all || v.Waiting)) Release(v);
        }
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value)
    {
        foreach (Voice v in voices)
        {
            if (v.On && v.Channel == channel && (pitch < 0 || v.Pitch == pitch)) v.Sway = value;
        }
    }

    /// <inheritdoc/>
    protected override void Rest()
    {
        Array.Clear(pedal);
        Array.Clear(wheel);
        foreach (Voice v in voices)
        {
            if (v.On && v.Held) Release(v);
        }
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        phase = (phase + (LiveExpression.VibratoHz * frames / Rate)) % 1;
        foreach (Voice v in voices)
        {
            if (v.On) Play(v, interleaved, frames, channels);
        }
    }

    /// <inheritdoc/>
    protected override int Count()
    {
        int n = 0;
        foreach (Voice v in voices)
        {
            if (v.On) n++;
        }

        return n;
    }

    /// <inheritdoc/>
    protected override void LetGoOfAll()
    {
        foreach (Voice v in voices)
        {
            (v.Take as IDisposable)?.Dispose();
            (v.Ending as IDisposable)?.Dispose();
            (v.Answer as IDisposable)?.Dispose();
        }
    }

    // from the level a note was struck at to the one of now
    private double TurnOf(Source from)
    {
        double now = Volatile.Read(ref source).Level;
        return now == from.Level || from.Level <= 0 ? 1 : now / from.Level;
    }

    private void Release(Voice v)
    {
        v.Held = false;
        v.Waiting = false;
        if (!releases)
        {
            v.FadeLeft = fade;
            return;
        }

        v.EndAt = v.Take!.Position + margin;
        v.Asked = true;
        AskFor(v);
    }

    private Voice Free()
    {
        Voice? oldest = null;
        foreach (Voice v in voices)
        {
            if (v.Asked) continue;   // the thread still works for it
            if (!v.On) return v;
            if (oldest is null || (!v.Held && oldest.Held) || (v.Held == oldest.Held && v.Order < oldest.Order)) oldest = v;
        }

        return oldest ?? voices[0];
    }

    private void Clear(Voice v)
    {
        Trash(v.Take);
        Trash(v.Ending);
        v.Take = v.Ending = null;
        v.On = v.Held = v.Waiting = false;
        v.FadeLeft = v.CrossLeft = 0;
        v.Quiet = v.Sway = 0;
        v.Part = v.BeforeLeft = v.BeforeRight = v.NowLeft = v.NowRight = v.LowLeft = v.LowRight = 0;
        v.Gain = 1;
    }

    private void Play(Voice v, Span<float> interleaved, int frames, int channels)
    {
        if (v.Asked && Volatile.Read(ref v.Answer) is { } answer)
        {
            v.Answer = null;
            v.Asked = false;
            if (answer is IStreamingInstrument ending) v.Ending = ending;
            else v.FadeLeft = fade;
        }

        LivePressure mode = Pressure;
        int pressed = v.Held && mode is LivePressure.Volume or LivePressure.Filter or LivePressure.Pitch ? PressureOf(v.Channel, v.Pitch) : 0;
        double depth = LiveExpression.VibratoDepth(Math.Max(wheel[v.Channel], v.Sway));
        double ratio = RatioOf(v.Channel) * LiveExpression.Ratio(
            LiveExpression.Vibrato(depth, phase) + (mode == LivePressure.Pitch ? LiveExpression.PressureBend(pressed) : 0));
        ratio = Math.Clamp(ratio, 1.0 / 16, 16);
        double from = v.Gain, to = mode == LivePressure.Volume ? LiveExpression.PressureGain(pressed) : 1, slope = (to - from) / frames;
        double open = mode == LivePressure.Filter ? LiveExpression.PressureLowPass(pressed) : 1;
        v.Gain = to;
        double turnTo = TurnOf(v.From!), turned = v.Turned;
        if (turnTo != v.TurnTo) (v.TurnTo, v.TurnLeft) = (turnTo, glide);
        v.Turned = v.TurnLeft <= frames ? turnTo : turned + ((turnTo - turned) * frames / v.TurnLeft);
        v.TurnLeft = Math.Max(0, v.TurnLeft - frames);
        double turn = (v.Turned - turned) / frames;
        int sides = v.Take!.Channels == 1 ? 1 : 2;
        bool plain = ratio == 1;
        if (plain) v.Part = 0;
        int need = plain ? frames : (int)(v.Part + (frames * ratio));
        Render(v, need, sides);
        bool heard = false;
        for (int i = 0, read = 0; i < frames; i++)
        {
            v.Part += plain ? 1 : ratio;
            while (v.Part >= 1 && read < need)
            {
                (v.BeforeLeft, v.BeforeRight) = (v.NowLeft, v.NowRight);
                v.NowLeft = buffer[read * sides];
                v.NowRight = buffer[(read * sides) + sides - 1];
                heard |= v.NowLeft != 0 || v.NowRight != 0;
                read++;
                v.Part -= 1;
            }

            double l = plain ? v.NowLeft : v.BeforeLeft + ((v.NowLeft - v.BeforeLeft) * v.Part);
            double r = plain ? v.NowRight : v.BeforeRight + ((v.NowRight - v.BeforeRight) * v.Part);
            v.LowLeft += (l - v.LowLeft) * open;
            v.LowRight += (r - v.LowRight) * open;
            double g = (from + (slope * (i + 1))) * v.Level * (turned + (turn * (i + 1))) / 32768;
            if (v.FadeLeft > 0) g *= v.FadeLeft / (double)fade;
            Add(interleaved, i * channels, channels, v.LowLeft * g, v.LowRight * g);
            if (v.FadeLeft > 0 && --v.FadeLeft == 0)
            {
                Clear(v);
                return;
            }
        }

        v.Quiet = heard || v.Held ? 0 : v.Quiet + frames;
        bool over = v.Take.Position >= v.Take.LengthFrames && v.Ending is null;
        if (!v.Asked && (over || v.Quiet > Rate * QuietSeconds)) Clear(v);
    }

    // the next frames of the note: its long take, from the place the key went up the take that ends there (a short cross-fade when that one came too late)
    private void Render(Voice v, int frames, int sides)
    {
        for (int done = 0; done < frames;)
        {
            if (v.Ending is { } ending && v.Take!.Position >= v.EndAt)
            {
                v.CrossLeft = v.Take.Position == v.EndAt ? 0 : fade;
                v.Leaving = v.CrossLeft > 0 ? v.Take : null;
                if (v.CrossLeft == 0) Trash(v.Take);
                v.Take = ending;
                v.Ending = null;
            }

            int count = frames - done;
            if (v.Ending is not null) count = (int)Math.Min(count, v.EndAt - v.Take!.Position);
            Span<int> made = buffer.AsSpan(done * sides, count * sides);
            made.Clear();
            int there = (int)Math.Clamp(v.Take!.LengthFrames - v.Take.Position, 0, count);
            if (there > 0) v.Take.Render(made[..(there * sides)], there, sides);
            if (v.CrossLeft > 0) Cross(v, made, count, sides);
            done += count;
        }
    }

    private void Cross(Voice v, Span<int> made, int frames, int sides)
    {
        Span<int> old = stackalloc int[2];
        for (int i = 0; i < frames && v.CrossLeft > 0; i++, v.CrossLeft--)
        {
            old.Clear();
            if (v.Leaving is { } leaving && leaving.Position < leaving.LengthFrames) leaving.Render(old[..sides], 1, sides);
            for (int c = 0; c < sides; c++)
            {
                int at = (i * sides) + c;
                made[at] = (int)(((old[c] * (long)v.CrossLeft) + (made[at] * (long)(fade - v.CrossLeft))) / fade);
            }
        }

        if (v.CrossLeft > 0) return;
        Trash(v.Leaving);
        v.Leaving = null;
    }

    // the answer for a block that gives no take for the shorter note: the note fades
    private sealed class NoRelease
    {
        public static readonly NoRelease Instance = new();
    }

    private sealed record Source(LiveTakeMaker Make, double Level);

    // the take of a note and what made it: its release is made by the same
    private sealed record Made(IStreamingInstrument Take, Source From) : IDisposable
    {
        public void Dispose() => (Take as IDisposable)?.Dispose();
    }

    private sealed class Voice
    {
        public object? Answer;   // the take that ends, from the thread to the audio thread

        public IStreamingInstrument? Take { get; set; }

        public Source? From { get; set; }

        public double Turned { get; set; } = 1;

        public double TurnTo { get; set; } = 1;

        public int TurnLeft { get; set; }

        public IStreamingInstrument? Ending { get; set; }

        public IStreamingInstrument? Leaving { get; set; }

        public bool On { get; set; }

        public bool Held { get; set; }

        public bool Waiting { get; set; }

        public bool Asked { get; set; }

        public long EndAt { get; set; }

        public int Channel { get; set; }

        public int Pitch { get; set; }

        public int Velocity { get; set; }

        public long Order { get; set; }

        public double Level { get; set; } = 1;

        public double Gain { get; set; } = 1;

        public int FadeLeft { get; set; }

        public int CrossLeft { get; set; }

        public int Quiet { get; set; }

        public int Sway { get; set; }

        public double Part { get; set; }

        public double BeforeLeft { get; set; }

        public double BeforeRight { get; set; }

        public double NowLeft { get; set; }

        public double NowRight { get; set; }

        public double LowLeft { get; set; }

        public double LowRight { get; set; }
    }
}
