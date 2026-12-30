using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The twin of an instrument whose notes carry a bend. Build renders the block straight and then moves the pitch of its whole take along the curve of the notes
/// (<see cref="PitchBend.Apply"/>). This does the same while it plays: it reads the straight twin a frame of the spectral method ahead and runs the very same steps
/// (<see cref="SpectralMover"/>) with the very same curve (<see cref="PitchBend.CurveOf"/>), so from the start of the take on its samples are the take's. The phases build up from
/// frame 0, so a start inside the take needs the saved state (<see cref="SaveState"/>); without it the start is close, not the take. Notes that are played live are not bent by the
/// clip: they sound on a twin of their own, made at the first of them. What it gives is 16 bits, as the bent take is, also in ample 3.
/// </summary>
internal sealed class BentInstrument : ISeekableInstrument
{
    private const int Piece = 1024;

    private readonly ISeekableInstrument inner;
    private readonly Func<IStreamingInstrument?> makeLive;
    private readonly double[] semitones;   // the bend of every frame of the spectral method
    private readonly Channel[] channels;
    private readonly int size, hop, mask;
    private readonly double[] input;
    private readonly int[] read = new int[2 * Piece], liveRead = new int[2 * Piece];
    private readonly Lock making = new();
    private IStreamingInstrument? live;
    private long next;      // where the next frame of the spectral method starts
    private long ready;     // how many samples of the straight twin were read

    private BentInstrument(ISeekableInstrument inner, double[] curve, int rate, SampleMath math, Func<IStreamingInstrument?> makeLive)
    {
        this.inner = inner;
        this.makeLive = makeLive;
        channels = [.. Enumerable.Range(0, Math.Clamp(inner.Channels, 1, 2)).Select(_ => new Channel(new SpectralMover(rate, false, math)))];
        size = channels[0].Mover.Size;
        hop = channels[0].Mover.Hop;
        mask = (2 * size) - 1;
        input = new double[size];
        // only the value in the middle of each frame is used: as the build reads the curve, held at its ends
        long frames = (inner.LengthFrames + size - hop + hop - 1) / hop;
        semitones = new double[Math.Max(1, frames)];
        for (long f = 0; f < frames; f++) semitones[f] = curve[(int)Math.Clamp(((f + 1) * hop) - size + (size / 2), 0, curve.Length - 1)];
        Clear(0);
    }

    /// <summary>Makes the twin of a block with bent notes.</summary>
    /// <param name="straight">The twin that plays the notes without their bends.</param>
    /// <param name="notes">The notes with their bends.</param>
    /// <param name="request">The request of the block.</param>
    /// <param name="makeLive">Makes a twin without notes, for what is played live.</param>
    /// <returns>The twin; the straight one when nothing bends.</returns>
    public static IStreamingInstrument Of(ISeekableInstrument straight, byte[] notes, RenderRequest request, Func<IStreamingInstrument?> makeLive)
    {
        if (straight.LengthFrames is <= 0 or > int.MaxValue) return straight;
        double[]? curve = PitchBend.CurveOf(notes, request, request.SampleRate, (int)straight.LengthFrames);
        return curve is null ? straight : new BentInstrument(straight, curve, request.SampleRate, SampleMath.Of(request), makeLive);
    }

    /// <summary>Gets the straight twin that plays the notes without their bends.</summary>
    internal ISeekableInstrument Inner => inner;

    /// <summary>Gets how many frames after a sample are read of the straight twin before that sample is given.</summary>
    internal int Ahead => size;

    /// <inheritdoc/>
    public string BlockType => inner.BlockType;

    /// <inheritdoc/>
    public int Channels => inner.Channels;

    /// <inheritdoc/>
    public long LengthFrames => inner.LengthFrames;

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        int last = this.channels.Length - 1;
        for (int f = 0; f < frames; f++)
        {
            if (Position < LengthFrames) Prepare();
            int at = (int)(Position & mask);
            for (int c = 0; c < channels; c++)
            {
                Channel from = this.channels[Math.Min(c, last)];
                interleaved[(f * channels) + c] = Position < LengthFrames ? PitchBend.Rounded(from.Norm[at] > 1e-6 ? from.Sum[at] / from.Norm[at] : from.Input[at]) : 0;
            }

            foreach (Channel done in this.channels) done.Sum[at] = done.Norm[at] = 0;
            Position++;
        }

        AddLive(interleaved, frames, channels);
    }

    /// <inheritdoc/>
    public void Restart()
    {
        inner.Restart();
        Clear(0);
    }

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        if (frame <= 0)
        {
            Restart();
            return true;
        }

        // the frames that lie over the place, without the phases of what came before
        Clear(frame);
        next = (((frame - size) / hop) + 1) * hop;
        if (frame < size) next = -size + hop;
        ready = Math.Min(Math.Max(0, next), LengthFrames);
        inner.SkipTo(ready);
        return false;
    }

    /// <inheritdoc/>
    public bool StartNear(long frame)
    {
        SkipTo(frame);
        return true;
    }

    /// <inheritdoc/>
    public void LetGo() => inner.LetGo();

    /// <inheritdoc/>
    public long[] SaveState()
    {
        long[] own = inner.SaveState();
        int span = 2 * size, each = channels[0].Mover.StateLength + (3 * span);
        long[] state = new long[4 + own.Length + (channels.Length * each)];
        (state[0], state[1], state[2], state[3]) = (Position, next, ready, own.Length);
        own.CopyTo(state, 4);
        int at = 4 + own.Length;
        foreach (Channel c in channels)
        {
            c.Mover.Save(state.AsSpan(at));
            at += c.Mover.StateLength;
            for (int k = 0; k < span; k++)
            {
                // only what is still to be heard: a sample that was read before, or on another way to this place, is no part of the state
                long i = Position + k;
                int slot = (int)(i & mask);
                state[at + k] = i < ready ? BitConverter.DoubleToInt64Bits(c.Input[slot]) : 0;
                state[at + span + k] = BitConverter.DoubleToInt64Bits(c.Sum[slot]);
                state[at + (2 * span) + k] = BitConverter.DoubleToInt64Bits(c.Norm[slot]);
            }

            at += 3 * span;
        }

        return state;
    }

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int span = 2 * size, each = channels[0].Mover.StateLength + (3 * span);
        if (values.Length < 4 || values[3] < 0 || values.Length != 4 + values[3] + (channels.Length * each)) throw new ArgumentException("not a state of this instrument", nameof(values));
        int own = (int)values[3];
        Clear(values[0]);
        (next, ready) = (values[1], values[2]);
        if (!inner.SkipTo(ready)) inner.RestoreState(values[4..(4 + own)]);
        int at = 4 + own;
        foreach (Channel c in channels)
        {
            c.Mover.Restore(values.AsSpan(at, c.Mover.StateLength));
            at += c.Mover.StateLength;
            for (int k = 0; k < span; k++)
            {
                int slot = (int)((Position + k) & mask);
                c.Input[slot] = BitConverter.Int64BitsToDouble(values[at + k]);
                c.Sum[slot] = BitConverter.Int64BitsToDouble(values[at + span + k]);
                c.Norm[slot] = BitConverter.Int64BitsToDouble(values[at + (2 * span) + k]);
            }

            at += 3 * span;
        }
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        // never the audio thread: the first live note makes the twin it sounds on
        lock (making)
        {
            if (live is null) Volatile.Write(ref live, makeLive());
        }

        return live?.NoteOn(pitch, velocity) == true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch) => Volatile.Read(ref live)?.NoteOff(pitch);

    /// <inheritdoc/>
    public void Bend(double semitones) => Volatile.Read(ref live)?.Bend(semitones);

    private void Clear(long position)
    {
        Position = position;
        next = -size + hop;
        ready = 0;
        foreach (Channel c in channels)
        {
            c.Mover.Clear();
            Array.Clear(c.Input);
            Array.Clear(c.Sum);
            Array.Clear(c.Norm);
        }
    }

    // lays every frame that touches the sample at Position
    private void Prepare()
    {
        while (next <= Position)
        {
            ReadTo(Math.Min(LengthFrames, next + size));
            double moved = semitones[(int)Math.Clamp((next + size - hop) / hop, 0, semitones.Length - 1)];
            foreach (Channel c in channels)
            {
                for (int j = 0; j < size; j++)
                {
                    long i = next + j;
                    input[j] = i >= 0 && i < LengthFrames ? c.Input[(int)(i & mask)] : 0;
                }

                c.Mover.Move(input, moved);
                for (int j = 0; j < size; j++)
                {
                    long i = next + j;
                    if (i < Position || i >= LengthFrames) continue;   // heard already, or outside the take
                    c.Sum[(int)(i & mask)] += c.Mover.Output[j];
                    c.Norm[(int)(i & mask)] += c.Mover.Weight[j];
                }
            }

            next += hop;
        }
    }

    private void ReadTo(long end)
    {
        while (ready < end)
        {
            int n = (int)Math.Min(Piece, end - ready), wide = channels.Length;
            inner.Render(read, n, wide);
            for (int f = 0; f < n; f++, ready++)
            {
                // the take the build bends holds 16 bits
                for (int c = 0; c < wide; c++) channels[c].Input[(int)(ready & mask)] = Math.Clamp(read[(f * wide) + c], short.MinValue, short.MaxValue);
            }
        }
    }

    private void AddLive(Span<int> interleaved, int frames, int channels)
    {
        if (Volatile.Read(ref live) is not { } played) return;
        for (int done = 0; done < frames;)
        {
            if (played.Position >= played.LengthFrames) played.Restart();   // it only counts the frames of a lap of its own
            int n = (int)Math.Min(Math.Min(frames - done, (2 * Piece) / channels), played.LengthFrames - played.Position);
            Span<int> piece = liveRead.AsSpan(0, n * channels);
            played.Render(piece, n, channels);
            for (int i = 0; i < piece.Length; i++) interleaved[(done * channels) + i] += piece[i];
            done += n;
        }
    }

    // a channel: what was read of the straight twin and what the frames laid down so far, each in a ring of two frames of the method
    private sealed class Channel(SpectralMover mover)
    {
        public SpectralMover Mover { get; } = mover;

        public double[] Input { get; } = new double[2 * mover.Size];

        public double[] Sum { get; } = new double[2 * mover.Size];

        public double[] Norm { get; } = new double[2 * mover.Size];
    }
}
