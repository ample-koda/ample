using System.Collections.Concurrent;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The mda-piano block as a streaming twin (plan/pulse-live P3): <see cref="MdaPianoEngine"/>, the stepper Build runs over the whole take, run a buffer at
/// a time, then the gain and the rounding Build applies. The arithmetic is the same single-precision float in the same order, so the samples are the take's
/// bit for bit. A knob takes over the sounding voices (<see cref="TakeOver"/>): they keep what their note-on gave them, the next notes and releases take the new
/// values, as when a knob of the original turns. Live notes are struck at the next frame.
/// </summary>
internal sealed class MdaPianoStream : IRetunableInstrument
{
    private readonly MdaPianoRenderer.Knobs knobs;
    private readonly (long Start, long Held, int Pitch, int Velocity)[] notes;
    private readonly int rate;
    private readonly long length;
    private readonly bool silent;
    private readonly double gain;
    private readonly ConcurrentQueue<(int Pitch, int Velocity)> live = new();
    private MdaPianoEngine engine;

    private MdaPianoStream(MdaPianoRenderer.Knobs knobs, (long, long, int, int)[] notes, int rate, long length, bool silent, double gain)
    {
        this.knobs = knobs;
        this.notes = notes;
        this.rate = rate;
        this.length = length;
        this.silent = silent;
        this.gain = gain;
        engine = new MdaPianoEngine(knobs, notes, rate, length);
    }

    /// <summary>The twin of an mda-piano block, from the request Build would get.</summary>
    /// <param name="r">The request.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The twin.</returns>
    public static MdaPianoStream Of(RenderRequest r, long length)
    {
        string Text(string name) => MdaPianoRenderer.TextOf(r, name);
        MdaPianoRenderer.Knobs knobs = MdaPianoRenderer.Knobs.Of(Text) with { Nearest = Text("rounding") == "nearest" };
        (List<SynthRenderer.SynthNote> voices, _) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        (long, long, int, int)[] notes = [.. voices.Select(n => (n.Start, (long)n.Held, n.Pitch, n.Velocity))];
        return new MdaPianoStream(knobs, notes, r.SampleRate, length, Text("enabled") == "off", MdaPianoRenderer.OutputGain(Text));
    }

    /// <inheritdoc/>
    public string BlockType => MdaPianoRenderer.Type;

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public bool HasNoState => false;

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        if (silent) return false;
        live.Enqueue((Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127)));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch) => live.Enqueue((Math.Clamp(pitch, 0, 127), 0));

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <summary>
    /// Starts at <paramref name="frame"/>. At 0 the take's start, exact. Elsewhere a fresh piano starts at the frame (a note struck before it is not heard,
    /// the stereo simulator is empty): an approximation, so false; <see cref="RestoreState"/> makes it exact.
    /// </summary>
    /// <param name="frame">The frame of the take.</param>
    /// <returns>True at frame 0.</returns>
    public bool SkipTo(long frame)
    {
        frame = Math.Clamp(frame, 0, length);
        engine = new MdaPianoEngine(knobs, notes, rate, length);
        engine.StartAt(frame);
        Position = frame;
        return frame == 0;
    }

    /// <summary>Gets the state: the place itself (the piano's state is a function of the notes and the knobs up to it).</summary>
    /// <returns>The place.</returns>
    public long[] SaveState() => [Position];

    /// <summary>Puts back the state saved at a place: the piano plays from the take's start to it without being heard (exact; it costs a render up to it).</summary>
    /// <param name="values">What <see cref="SaveState"/> gave.</param>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != 1 || values[0] < 0 || values[0] > length) throw new ArgumentException("the state is not a place of this take", nameof(values));
        engine = new MdaPianoEngine(knobs, notes, rate, length);
        while (engine.Position < values[0]) engine.Next();
        Position = values[0];
    }

    /// <inheritdoc/>
    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not MdaPianoStream old || old == this || old.rate != rate || old.length != length || old.silent != silent) return false;
        engine = old.engine;
        engine.Retune(knobs);
        Position = old.Position;
        return true;
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        while (live.TryDequeue(out (int Pitch, int Velocity) note)) engine.Live(note.Pitch, note.Velocity);
        for (int f = 0; f < frames; f++, Position++)
        {
            int at = f * channels;
            if (silent || Position >= length)
            {
                for (int c = 0; c < channels; c++) interleaved[at + c] = 0;
                continue;
            }

            (float left, float right) = engine.Next();
            interleaved[at] = FixedAudio.Clip((int)Math.Round(left * gain, MidpointRounding.AwayFromZero));
            int r = FixedAudio.Clip((int)Math.Round(right * gain, MidpointRounding.AwayFromZero));
            for (int c = 1; c < channels; c++) interleaved[at + c] = c == 1 ? r : interleaved[at];
        }
    }
}
