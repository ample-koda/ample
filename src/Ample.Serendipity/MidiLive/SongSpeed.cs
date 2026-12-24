using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>A voice that can be the song: it plays at the speed of <see cref="SongSpeed"/> and waits for its start.</summary>
public interface ISongVoice
{
    /// <summary>Gets a value indicating whether this voice is the song (a preview or a listening voice is not).</summary>
    bool IsSong { get; }
}

/// <summary>A voice that has something to get ready before its first frame.</summary>
public interface IPreparedVoice
{
    /// <summary>Gets ready without giving a frame (the audio thread; no lock, no allocation).</summary>
    /// <returns>True when the next buffer has sound.</returns>
    bool Prepare();
}

/// <summary>
/// The speed and the start of the song, one for the whole output (the Fuse chain, Pulse and the player of a take alike): how many frames of the song go into a
/// buffer of the device, and the frame of the audio clock the song may begin at. At its own speed the song is not touched: its samples go to the device as they
/// are. The window's thread sets it; the audio thread reads it once per buffer, so every voice of the song moves by the same frames.
/// </summary>
public sealed class SongSpeed
{
    /// <summary>The slowest speed.</summary>
    public const double Slowest = 0.5;

    /// <summary>The fastest speed.</summary>
    public const double Fastest = 2;

    private const long None = long.MinValue;
    private const long Held = long.MaxValue;
    private const int HoldSeconds = 30;   // a start that nobody gives must not keep the song silent for good

    private readonly bool shared;
    private long speedBits = BitConverter.DoubleToInt64Bits(1);
    private long startAt = None;
    private long extra;
    private int follows;
    private int engaged;
    private int ready;
    private int delay;
    private int rate = 48000;

    // the audio thread's own
    private double owed;
    private int history;
    private long heldFrames;
    private bool allReady;

    /// <summary>Initializes a new instance of the <see cref="SongSpeed"/> class for one mix (a test).</summary>
    public SongSpeed()
        : this(false)
    {
    }

    private SongSpeed(bool shared) => this.shared = shared;

    /// <summary>Gets the one of the Studio's output.</summary>
    public static SongSpeed Shared { get; } = new(true);

    /// <summary>Gets the speed the song is asked to play at: 1 is its own.</summary>
    public double Speed => BitConverter.Int64BitsToDouble(Interlocked.Read(ref speedBits));

    /// <summary>Gets a value indicating whether something sets the speed (a clock that is followed).</summary>
    public bool Follows => Volatile.Read(ref follows) == 1;

    /// <summary>Gets a value indicating whether the song goes through the stretch: from the first other speed until it ends.</summary>
    public bool Engaged => Volatile.Read(ref engaged) == 1;

    /// <summary>Gets a value indicating whether the song waits for its start and has everything it needs for it.</summary>
    public bool HeldReady => Volatile.Read(ref ready) == 1;

    /// <summary>Gets how far the frames that went into the stretch are ahead of the ones that come out, in seconds (0 at the song's own speed).</summary>
    public double DelaySeconds => Volatile.Read(ref delay) / (double)Math.Max(1, Volatile.Read(ref rate));

    /// <summary>Gets how many frames of the device's rate the song played more than the device (negative: fewer), since the Studio started.</summary>
    public long ExtraFrames => Interlocked.Read(ref extra);

    /// <summary>Gets the frames of a buffer before the song starts.</summary>
    internal int Waiting { get; private set; }

    /// <summary>Gets the frames of a buffer the song sounds in.</summary>
    internal int Sounding { get; private set; }

    /// <summary>Gets the frames of the song that go into them.</summary>
    internal int Taken { get; private set; }

    /// <summary>Lets something set the speed: from now on the song keeps what the stretch needs.</summary>
    public void Follow() => Volatile.Write(ref follows, 1);

    /// <summary>Back to the song's own speed.</summary>
    public void Release()
    {
        Set(1);
        Volatile.Write(ref follows, 0);
    }

    /// <summary>Sets the speed (any thread but the audio thread).</summary>
    /// <param name="speed">The speed, held between <see cref="Slowest"/> and <see cref="Fastest"/>.</param>
    public void Set(double speed) =>
        Interlocked.Exchange(ref speedBits, BitConverter.DoubleToInt64Bits(double.IsFinite(speed) ? Math.Clamp(speed, Slowest, Fastest) : 1));

    /// <summary>The song that starts next waits, silent at its first frame, until <see cref="StartAt"/>.</summary>
    public void Hold()
    {
        Volatile.Write(ref ready, 0);
        Interlocked.Exchange(ref startAt, Held);
    }

    /// <summary>The song that waits begins at a frame of the audio clock, on that very sample.</summary>
    /// <param name="frame">The frame.</param>
    public void StartAt(long frame) => Interlocked.CompareExchange(ref startAt, frame, Held);

    /// <summary>The song does not wait (any more).</summary>
    public void LetGo() => Interlocked.Exchange(ref startAt, None);

    /// <summary>The place that leaves the mix now for a voice that says how far it has read: less what is still in the stretch.</summary>
    /// <param name="seconds">How far it has read.</param>
    /// <param name="loop">The loop it plays, or null.</param>
    /// <returns>The place in seconds.</returns>
    public double PlaceOf(double seconds, (double From, double To)? loop = null)
    {
        double behind = DelaySeconds;
        if (behind <= 0) return seconds;
        double at = seconds - behind;
        if (loop is { } l && l.To - l.From > behind && seconds >= l.From && at < l.From) return at + l.To - l.From;   // it just came round
        return Math.Max(0, at);
    }

    /// <summary>Works out the next buffer (the audio thread, once per buffer).</summary>
    /// <param name="clock">The frame of the audio clock it starts at.</param>
    /// <param name="frames">Its frames.</param>
    /// <param name="sampleRate">The rate of the device.</param>
    /// <param name="stretchFrames">The frames the stretch keeps.</param>
    /// <param name="songs">Whether the song is in the mix.</param>
    internal void Begin(long clock, int frames, int sampleRate, int stretchFrames, bool songs)
    {
        (Waiting, Sounding, Taken) = (0, frames, frames);
        allReady = songs;
        if (!songs)
        {
            (owed, history, heldFrames) = (0, 0, 0);
            Volatile.Write(ref engaged, 0);
            Volatile.Write(ref delay, 0);
            return;
        }

        Volatile.Write(ref rate, sampleRate);
        long at = Interlocked.Read(ref startAt);
        if (at == Held)
        {
            heldFrames += frames;
            if (heldFrames > (long)HoldSeconds * sampleRate) Interlocked.CompareExchange(ref startAt, None, Held);
        }
        else
        {
            heldFrames = 0;
        }

        if (at != None)
        {
            Waiting = (int)Math.Clamp(at == Held ? frames : at - clock, 0, frames);
            Sounding = frames - Waiting;
            if (Sounding > 0) Interlocked.CompareExchange(ref startAt, None, at);
        }

        double speed = Speed;
        bool on = Follows;
        if (on && speed != 1 && history >= sampleRate / 10) Volatile.Write(ref engaged, 1);
        history = on ? Math.Min(sampleRate, history + Sounding) : 0;
        bool stretched = Engaged;
        Volatile.Write(ref delay, stretched ? stretchFrames : 0);
        Taken = Sounding;
        if (stretched)
        {
            owed += Sounding * speed;
            Taken = (int)owed;
            owed -= Taken;
        }

        int more = Taken - frames;
        if (more == 0 && !(shared && stretched)) return;
        Interlocked.Add(ref extra, more);
        if (shared) StudioTransport.Shift(clock + frames, more, stretched ? speed : 1);
    }

    /// <summary>A voice of the song that waits is not ready yet (the audio thread).</summary>
    internal void NotReady() => allReady = false;

    /// <summary>The buffer is done (the audio thread).</summary>
    internal void End() => Volatile.Write(ref ready, allReady && Interlocked.Read(ref startAt) == Held ? 1 : 0);
}

/// <summary>
/// The song at another speed with its own pitch: it is read frame by frame, as it is, from a short memory, and when the place that should be heard is 10 ms away
/// from the one that is read, the reading jumps 10 to 20 ms to the place that looks most like what comes next, over a crossfade of 12 ms: the splice of the key
/// lock of a deck (<see cref="KeyLock"/>), without its resampling. Between two splices, and always at speed 1, every sample is a sample of the song.
/// What is heard is never further than about 10 ms from its place. Everything is allocated in the constructor.
/// </summary>
internal sealed class SongStretch
{
    private const double Trigger = 0.010;
    private const double Shortest = 0.010;
    private const double Longest = 0.020;
    private const double FarLongest = 0.030;

    private readonly int channels;
    private readonly int fade;
    private readonly int trigger;
    private readonly int shortest;
    private readonly int longest;
    private readonly int farLongest;
    private readonly long mask;
    private readonly float[] memory;
    private readonly double[] mono;
    private readonly double[] reference;
    private long written;
    private long head;
    private long oldHead;
    private int fading;

    /// <summary>Initializes a new instance of the <see cref="SongStretch"/> class.</summary>
    /// <param name="rate">The rate.</param>
    /// <param name="channels">The channels.</param>
    public SongStretch(int rate, int channels)
    {
        this.channels = channels;
        fade = Math.Max(8, (int)Math.Round(rate * KeyLock.FadeSeconds));
        trigger = (int)Math.Round(rate * Trigger);
        shortest = (int)Math.Round(rate * Shortest);
        longest = (int)Math.Round(rate * Longest);
        farLongest = (int)Math.Round(rate * FarLongest);
        Lead = LeadOf(rate);
        long size = 1024;
        while (size < rate / 4) size *= 2;
        mask = size - 1;
        memory = new float[size * channels];
        mono = new double[size];
        reference = new double[(fade / 2) + 2];
    }

    /// <summary>Gets how many frames the reading stays behind the writing.</summary>
    public int Lead { get; }

    /// <summary>Gets how many splices were made.</summary>
    public long Splices { get; private set; }

    /// <summary>Gets how far what is read is from its place, in frames.</summary>
    public double Off { get; private set; }

    /// <summary>The frames the stretch keeps at a rate.</summary>
    /// <param name="rate">The rate.</param>
    /// <returns>30 ms of them.</returns>
    public static int LeadOf(int rate) => (int)Math.Round(rate * 0.030);

    /// <summary>Keeps frames that were heard already, so there is something behind the reading when the stretch begins.</summary>
    /// <param name="samples">The frames.</param>
    /// <param name="frames">How many.</param>
    public void Pass(ReadOnlySpan<float> samples, int frames)
    {
        Write(samples, frames);
        head = written;
        fading = 0;
    }

    /// <summary>Takes frames of the song.</summary>
    /// <param name="samples">The frames.</param>
    /// <param name="frames">How many.</param>
    public void Write(ReadOnlySpan<float> samples, int frames)
    {
        for (int f = 0; f < frames; f++)
        {
            long at = written & mask;
            double sum = 0;
            for (int c = 0; c < channels; c++)
            {
                float v = samples[(f * channels) + c];
                memory[(at * channels) + c] = v;
                sum += v;
            }

            mono[at] = sum;
            written++;
        }
    }

    /// <summary>Adds the next frames to a buffer.</summary>
    /// <param name="into">The buffer.</param>
    /// <param name="frames">How many.</param>
    /// <param name="fed">The frames of the song that were written for them.</param>
    public void Read(Span<float> into, int frames, int fed)
    {
        double each = fed / (double)frames;
        for (int f = 0; f < frames; f++)
        {
            double t = fading > 0 ? 1 - (fading / (double)fade) : 1;
            for (int c = 0; c < channels; c++)
            {
                float v = memory[((head & mask) * channels) + c];
                if (fading > 0) v = (float)(((1 - t) * memory[((oldHead & mask) * channels) + c]) + (t * v));
                into[(f * channels) + c] += v;
            }

            head++;
            if (fading > 0)
            {
                oldHead++;
                fading--;
            }

            Off = written - (each * (frames - f - 1)) - head - Lead;
            if (fading == 0 && Math.Abs(Off) > trigger) Splice(Off < 0);
        }
    }

    private void Splice(bool back)
    {
        int most = Math.Abs(Off) > 1.5 * trigger ? farLongest : longest;
        if (!back) most = (int)Math.Min(most, written - head - fade - 2);   // what the crossfade reads has to be there
        if (most < shortest) return;
        int jump = KeyLock.BestJump(mono, mask, reference, head, back, shortest, most);
        oldHead = head;
        head += back ? -jump : jump;
        fading = fade;
        Splices++;
    }
}

/// <summary>What stands between a voice of the song and the mix: its start on the clock and its speed. One per voice; the audio thread uses it.</summary>
/// <param name="rate">The rate of the mix.</param>
/// <param name="channels">Its channels.</param>
internal sealed class SongStage(int rate, int channels)
{
    private const int Chunk = 1024;

    private readonly SongStretch stretch = new(rate, channels);
    private readonly float[] scratch = new float[((2 * Chunk) + SongStretch.LeadOf(rate) + 8) * channels];
    private bool running;
    private bool ended;
    private int drained;

    /// <summary>Gets the stretch (a test reads it).</summary>
    public SongStretch Stretch => stretch;

    /// <summary>Adds the next frames of a voice.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="buffer">The mix.</param>
    /// <param name="clock">The frame of the audio clock the buffer starts at.</param>
    /// <param name="song">The speed and the start.</param>
    /// <returns>False when the voice ended.</returns>
    public bool Render(IAudioVoice voice, Span<float> buffer, long clock, SongSpeed song)
    {
        if (song.Waiting > 0 && voice is IPreparedVoice waiting && !waiting.Prepare()) song.NotReady();
        int frames = song.Sounding;
        if (frames == 0) return true;
        Span<float> into = buffer.Slice(song.Waiting * channels, frames * channels);
        long from = clock + song.Waiting;
        if (song.Engaged) return Stretched(voice, into, frames, from, song.Taken);
        if (!song.Follows) return Give(voice, into, frames, from);   // nothing between the song and the device
        bool on = true;
        for (int done = 0; done < frames && on;)
        {
            int n = Math.Min(Chunk, frames - done);
            Span<float> own = scratch.AsSpan(0, n * channels);
            own.Clear();
            on = Give(voice, own, n, from + done);
            stretch.Pass(own, n);
            Span<float> to = into.Slice(done * channels, n * channels);
            for (int i = 0; i < own.Length; i++) to[i] += own[i];
            done += n;
        }

        return on;
    }

    private static bool Give(IAudioVoice voice, Span<float> into, int frames, long clock)
    {
        if (voice is IClockedVoice clocked) clocked.BufferStartsAt(clock);
        return voice.Render(into, frames);
    }

    private bool Stretched(IAudioVoice voice, Span<float> into, int frames, long clock, int taken)
    {
        int given = 0;
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(Chunk, frames - done);
            int fed = (int)((long)taken * (done + n) / frames) - given;
            given += fed;
            int pull = fed + (running ? 0 : stretch.Lead);   // at its beginning the stretch reads its lead ahead, so nothing is heard twice or missing
            Span<float> own = scratch.AsSpan(0, pull * channels);
            own.Clear();
            if (!ended) ended = !Give(voice, own, pull, clock + done + (running ? stretch.Lead : 0));
            running = true;
            stretch.Write(own, pull);
            stretch.Read(into[(done * channels)..], n, fed);
            done += n;
        }

        if (!ended) return true;
        drained += frames;
        return drained <= stretch.Lead;   // what it still holds is heard first
    }
}
