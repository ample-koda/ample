using Ample.Engine.Segments;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The sound of a <see cref="PulseSession"/> through the output (plan/pulse/quick-start.md): it pulls the master's frames from the session's input, turns them
/// into the device's rate and channels and adds them into the mix. Everything is allocated in the constructor; <see cref="Render"/> does not allocate or lock.
/// </summary>
public sealed class SegmentVoice : IAudioVoice, MidiLive.ISongVoice, MidiLive.IPreparedVoice
{
    /// <inheritdoc/>
    public bool IsSong => true;

    /// <inheritdoc/>
    public bool Prepare()
    {
        Render([], 0);   // takes a jump over and looks whether the reserve is there, without giving a frame
        return !filling && !paused;
    }

    private const int Chunk = 2048;
    private readonly SegmentInput input;
    private readonly SongRateResampler? resampler;
    private readonly int channels;
    private readonly short[] left = new short[Chunk], right = new short[Chunk];
    private readonly int[] whole = new int[2 * Chunk];
    private readonly float[] wholeF = new float[2 * Chunk];
    private readonly float[] made = new float[2 * Chunk];
    private readonly float[] leftF = new float[Chunk], rightF = new float[Chunk];
    private int seeks;
    private volatile bool paused;
    private int seen;
    private readonly long reserve;   // song frames that wait in the input before the sound goes on after a start, a jump or a gap
    private bool filling;
    private long fillingSince;
    private readonly long patience;   // a slow supply is waited for this long, in milliseconds
    private readonly Func<long> millis;

    /// <summary>Gets why the sound went on the last time it waited (the audio thread writes it).</summary>
    public PulseStartReason LastStartReason => (PulseStartReason)Volatile.Read(ref lastReason);

    /// <summary>Gets the song frames that were ready when the sound went on the last time.</summary>
    public long LastStartFrames => Volatile.Read(ref lastFrames);

    /// <summary>Gets the milliseconds the sound waited the last time, from the start, the jump or the gap.</summary>
    public long LastWaitMs => Volatile.Read(ref lastWaitMs);

    /// <summary>Gets how many times the sound went on after a wait (a host compares it to log each start once).</summary>
    public int Starts => Volatile.Read(ref starts);

    private int lastReason, starts;
    private long lastFrames, lastWaitMs, waitSince;

    /// <summary>Initializes a new instance of the <see cref="SegmentVoice"/> class.</summary>
    /// <param name="input">The session's input.</param>
    /// <param name="songRate">The rate of its frames.</param>
    /// <param name="deviceRate">The rate of the output.</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="reserveMs">How much sound must be ready before it goes on after a start, a jump or a gap (0: at once).</param>
    public SegmentVoice(SegmentInput input, int songRate, int deviceRate, int channels, int reserveMs = 0)
        : this(input, songRate, deviceRate, channels, reserveMs, null)
    {
    }

    // a test passes a fake clock in milliseconds
    internal SegmentVoice(SegmentInput input, int songRate, int deviceRate, int channels, int reserveMs, Func<long>? millis)
    {
        this.millis = millis ?? (static () => Environment.TickCount64);
        reserve = Math.Max(0, reserveMs) * (long)songRate / 1000;
        filling = reserve > 0;
        fillingSince = -1;
        waitSince = this.millis();
        patience = Math.Max(3000, 2L * reserveMs);
        this.input = input ?? throw new ArgumentNullException(nameof(input));
        this.channels = Math.Max(1, channels);
        resampler = songRate == deviceRate ? null : new SongRateResampler(songRate, deviceRate, 2);
    }

    /// <summary>Gets or sets whether the sound holds still where it is.</summary>
    public bool Paused
    {
        get => paused;
        set => paused = value;
    }

    /// <inheritdoc/>
    public string Name => "pulse segments";

    /// <summary>Gets the input it plays (a hand-over reads its place).</summary>
    internal SegmentInput Input => input;

    /// <summary>Gets the song frames that must be ready before the sound goes on after a start, a jump or a gap.</summary>
    internal long ReserveFrames => reserve;

    /// <summary>Goes on from a frame of the song (any thread but the audio thread).</summary>
    /// <param name="frame">The frame.</param>
    public void Seek(long frame)
    {
        input.Seek(Math.Clamp(frame, 0, input.Length));
        Interlocked.Increment(ref seeks);   // the audio thread empties the resampler itself
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (paused) return true;   // nothing is pulled, so it goes on where it stopped
        int now = Volatile.Read(ref seeks);
        if (now != seen)
        {
            seen = now;
            resampler?.Reset();
            (filling, fillingSince, waitSince) = (reserve > 0, -1, millis());
        }

        if (filling && !Filled()) return true;

        int done = 0;
        while (done < frames)
        {
            int want = Math.Min(Chunk, frames - done);
            int output = resampler is null ? Direct(want) : Resampled(want);
            if (output == 0)
            {
                // not ready: the rest of the buffer stays silent, and a reserve is built again before it goes on
                if (reserve > 0 && !input.Finished)
                {
                    if (input.Primed) waitSince = millis();   // a gap; a start the input still holds keeps the time it began to wait
                    (filling, fillingSince) = (true, -1);
                }

                break;
            }

            for (int f = 0; f < output; f++)
            {
                int at = (done + f) * channels;
                if (channels == 1)
                {
                    interleaved[at] += (made[2 * f] + made[(2 * f) + 1]) / 2;
                    continue;
                }

                interleaved[at] += made[2 * f];
                interleaved[at + 1] += made[(2 * f) + 1];
            }

            done += output;
        }

        return true;   // it stays until it is taken out: a seek brings it back after the end
    }

    // One start criterion that can be reached: the reserve is ready, or the rest of the song is, or every producer stopped because the ring is full or its lead
    // is reached (waiting brings nothing more), or a slow supply was waited for as long as the patience allows. The input's own start rule (priming) still holds
    // the first frames of a place until its producer can keep up; that rule ends at a full ring too.
    private bool Filled()
    {
        input.Pull(left.AsSpan(0, 0), right.AsSpan(0, 0));   // takes over the new place without reading from it
        long held = input.BufferedFrames;
        long now = millis();
        if (held > 0 && fillingSince < 0) fillingSince = now;
        PulseStartReason why = held >= reserve ? PulseStartReason.Reserve
            : input.FedToEnd ? PulseStartReason.End
            : held > 0 && input.Saturated ? PulseStartReason.Ceiling
            : held > 0 && now - fillingSince >= patience ? PulseStartReason.Patience
            : PulseStartReason.None;
        if (why == PulseStartReason.None) return false;
        filling = false;
        Volatile.Write(ref lastFrames, held);
        Volatile.Write(ref lastWaitMs, now - waitSince);
        Volatile.Write(ref lastReason, (int)why);
        Interlocked.Increment(ref starts);
        return true;
    }

    private int Direct(int want)
    {
        if (input.HasFloat)
        {
            int got = input.PullFloat(leftF.AsSpan(0, want), rightF.AsSpan(0, want));   // ample 3: the floats of the float take, no 16-bit step
            for (int f = 0; f < got; f++)
            {
                made[2 * f] = leftF[f];
                made[(2 * f) + 1] = rightF[f];
            }

            return got;
        }

        int n = input.Pull(left.AsSpan(0, want), right.AsSpan(0, want));
        for (int f = 0; f < n; f++)
        {
            made[2 * f] = left[f] / 32768f;
            made[(2 * f) + 1] = right[f] / 32768f;
        }

        return n;
    }

    private int Resampled(int want)
    {
        int needed = Math.Min(Chunk, resampler!.Wanted(want));
        if (needed > 0 && input.HasFloat)
        {
            int got = input.PullFloat(leftF.AsSpan(0, needed), rightF.AsSpan(0, needed));
            for (int f = 0; f < got; f++)
            {
                wholeF[2 * f] = leftF[f];
                wholeF[(2 * f) + 1] = rightF[f];
            }

            resampler.Append(wholeF, got);
        }
        else if (needed > 0)
        {
            int n = input.Pull(left.AsSpan(0, needed), right.AsSpan(0, needed));
            for (int f = 0; f < n; f++)
            {
                whole[2 * f] = left[f];
                whole[(2 * f) + 1] = right[f];
            }

            resampler.Append(whole, n);
        }

        Array.Clear(made, 0, 2 * want);
        return resampler.Render(made.AsSpan(0, 2 * want), want);
    }
}

/// <summary>Why the sound of a <see cref="SegmentVoice"/> went on after a start, a jump or a gap.</summary>
public enum PulseStartReason
{
    /// <summary>It has not waited yet.</summary>
    None,

    /// <summary>The reserve of <c>pulse.buffer</c> was ready.</summary>
    Reserve,

    /// <summary>The producers stopped with less than the reserve ready: the ring is full or the lead is reached, so waiting brings nothing more.</summary>
    Ceiling,

    /// <summary>The rest of the song is ready.</summary>
    End,

    /// <summary>A slow supply was waited for as long as the patience allows.</summary>
    Patience,
}
