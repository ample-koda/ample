using System.Collections.Concurrent;
using Ample.Audio.Engine;
using Ample.Audio.Mutable;
using Ample.Audio.Mutable.Elements;

namespace Ample.Audio.Streaming;

/// <summary>
/// The modal block (Mutable Instruments Elements) as a streaming twin (plan/pulse-live P3): the module steps a block of 16 samples at 32 kHz when the
/// resampler needs it (<see cref="ModalModule"/>, the very stepper Build runs), the windowed sinc reads a small ring instead of the whole module render
/// (<see cref="MutableResampler.SampleAt"/>), then the low cut and the gain as Build applies them. The samples are the take's bit for bit on the same
/// machine (the module computes in floats, so Build is machine-exact too). A knob takes over the sounding voices at the next module block when the
/// model, the voice count, legato and the serial stay (<see cref="TakeOver"/>); live notes join at the next block.
/// </summary>
internal sealed class ModalStream : IRetunableInstrument, IFloatInstrument
{
    private const int Ring = 128;
    private const int Mask = Ring - 1;

    private readonly ModalRenderer.Knobs knobs;
    private readonly ModalRenderer.Note[] notes;
    private readonly int rate;
    private readonly ulong seed;
    private readonly long length;
    private readonly int moduleLength;
    private readonly bool silent;
    private readonly double gain;
    private readonly bool floats;   // ample 3: the build writes the take as floats (InstrumentFloat), x * gain / 32768 with no clip
    private readonly double[]? table;
    private readonly (double B0, double B1, double A1, double A2)[] stages;
    private readonly ConcurrentQueue<(int Pitch, int Velocity)> live = new();
    private Core core;

    private ModalStream(ModalRenderer.Knobs knobs, ModalRenderer.Note[] notes, int rate, ulong seed, long length, bool silent, double gain, bool floats)
    {
        this.floats = floats;
        this.knobs = knobs;
        this.notes = notes;
        this.rate = rate;
        this.seed = seed;
        this.length = length;
        this.silent = silent;
        this.gain = gain;
        moduleLength = ModalRenderer.ModuleLength((int)length, rate);
        table = rate == 32000 ? null : MutableResampler.TableOf(32000, rate);
        stages = knobs.LowCut > 0 ? [.. ModalRenderer.LowCutQ.Select(q => ModalRenderer.LowCutStage(knobs.LowCut, q, rate))] : [];
        core = NewCore(0);
    }

    // what plays: the module, the ring of its output, the state of the low cut; a knob hands it to the next twin
    private sealed class Core(ModalModule module)
    {
        public ModalModule Module { get; } = module;

        public float[] Left { get; } = new float[Ring];

        public float[] Right { get; } = new float[Ring];

        public float[] BlockLeft { get; } = new float[ElementsPart.BlockSize];

        public float[] BlockRight { get; } = new float[ElementsPart.BlockSize];

        // per stage and channel: x1, x2, y1, y2
        public double[] Filter { get; } = new double[2 * 2 * 4];
    }

    /// <summary>Gets the inputs of the template that carry audio or a control into the module (a twin gets notes only).</summary>
    public static IReadOnlyList<string> SoundInputs { get; } = ["blow-in", "strike-in", "fm-in"];

    /// <summary>The twin of a modal block, from the request Build would get (notes only: <see cref="SoundInputs"/> play the take).</summary>
    /// <param name="r">The request.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The twin.</returns>
    public static ModalStream Of(RenderRequest r, long length)
    {
        string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        bool silent = Text("enabled") == "off";
        ModalRenderer.Knobs knobs = ModalRenderer.Knobs.Of(Text);
        (List<SynthRenderer.SynthNote> voices, _) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        ModalRenderer.Note[] notes = [.. voices.Select(n => new ModalRenderer.Note(n.Start, n.Held, n.Pitch + (n.Fine / 100.0f), n.Velocity))];
        return new ModalStream(knobs, notes, r.SampleRate, r.Seed, length, silent, ModalRenderer.OutputGain(Text), InstrumentOut.Floats(r.Block.Type, r));
    }

    /// <inheritdoc/>
    public string BlockType => ModalRenderer.Type;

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
    /// Starts at <paramref name="frame"/>. At 0 the take's start, exact. Elsewhere the module starts fresh at the block of the frame (a note that began
    /// before it is not heard, the reverb is empty): an approximation, so false; <see cref="RestoreState"/> makes it exact.
    /// </summary>
    /// <param name="frame">The frame of the take.</param>
    /// <returns>True at frame 0.</returns>
    public bool SkipTo(long frame)
    {
        frame = Math.Clamp(frame, 0, length);
        long first = Math.Max(0, (frame * 32000 / rate) - MutableResampler.HalfWidth + 1);
        core = NewCore((int)Math.Min(first, moduleLength));
        Position = frame;
        return frame == 0;
    }

    /// <summary>Gets the state: the place itself (the module's state is a function of the notes and the knobs up to it).</summary>
    /// <returns>The place.</returns>
    public long[] SaveState() => [Position];

    /// <summary>Puts back the state saved at a place: the module plays from the take's start to it without being heard (exact; it costs a render up to it).</summary>
    /// <param name="values">What <see cref="SaveState"/> gave.</param>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != 1 || values[0] < 0 || values[0] > length) throw new ArgumentException("the state is not a place of this take", nameof(values));
        core = NewCore(0);
        Position = 0;
        int[] scratch = new int[2 * 4096];
        while (Position < values[0]) Render(scratch, (int)Math.Min(4096, values[0] - Position), 2);
    }

    /// <inheritdoc/>
    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not ModalStream old || old == this || old.rate != rate || old.length != length || old.silent != silent || old.floats != floats) return false;
        if (!old.core.Module.SameShape(knobs)) return false;
        core = old.core;
        while (old.live.TryDequeue(out (int Pitch, int Velocity) note)) core.Module.Live(note.Pitch, note.Velocity);   // keys since its last buffer
        core.Module.Retune(knobs);
        Position = old.Position;
        return true;
    }

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        if (!floats) throw new InvalidOperationException("this twin gives no floats");
        while (live.TryDequeue(out (int Pitch, int Velocity) note)) core.Module.Live(note.Pitch, note.Velocity);
        for (int f = 0; f < frames; f++, Position++)
        {
            int at = f * channels;
            if (silent || Position >= length)
            {
                for (int c = 0; c < channels; c++) interleaved[at + c] = 0;
                continue;
            }

            (float left, float right) = Next(Position);
            interleaved[at] = InstrumentFloat.Sample(left, gain);
            float r = InstrumentFloat.Sample(right, gain);
            for (int c = 1; c < channels; c++) interleaved[at + c] = c == 1 ? r : interleaved[at];
        }
    }

    // the 16-bit step a 16-bit reader gets from the float take (FloatTake.Round), a few hundred frames at a time
    private void RenderRounded(Span<int> interleaved, int frames, int channels)
    {
        Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(256, frames - done);
            RenderFloat(piece[..(n * channels)], n, channels);
            for (int k = 0; k < n * channels; k++) interleaved[(done * channels) + k] = FloatTake.Round(piece[k]);
            done += n;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        if (floats)
        {
            RenderRounded(interleaved, frames, channels);
            return;
        }

        while (live.TryDequeue(out (int Pitch, int Velocity) note)) core.Module.Live(note.Pitch, note.Velocity);
        for (int f = 0; f < frames; f++, Position++)
        {
            int at = f * channels;
            if (silent || Position >= length)
            {
                for (int c = 0; c < channels; c++) interleaved[at + c] = 0;
                continue;
            }

            (float left, float right) = Next(Position);
            interleaved[at] = FixedAudio.Clip((int)Math.Round(left * gain, MidpointRounding.AwayFromZero));
            int r = FixedAudio.Clip((int)Math.Round(right * gain, MidpointRounding.AwayFromZero));
            for (int c = 1; c < channels; c++) interleaved[at + c] = c == 1 ? r : interleaved[at];
        }
    }

    private Core NewCore(int start)
    {
        ModalModule module = new(knobs, notes, rate, seed, moduleLength);
        module.StartAt(start);
        return new Core(module);
    }

    // one frame of the take: the module up to the last tap of the frame, the resampler, the low cut (Build's order: stage 1 of both sides, then stage 2)
    private (float Left, float Right) Next(long n)
    {
        long last = table is null ? n : MutableResampler.LastTap(n, 32000, rate);
        ModalModule module = core.Module;
        while (module.Position <= last && !module.Done)
        {
            int start = module.Position;
            int count = module.Step(core.BlockLeft, core.BlockRight);
            for (int i = 0; i < count; i++)
            {
                core.Left[(start + i) & Mask] = core.BlockLeft[i];
                core.Right[(start + i) & Mask] = core.BlockRight[i];
            }
        }

        float left = Read(core.Left, n), right = Read(core.Right, n);
        for (int s = 0; s < stages.Length; s++)
        {
            left = Stage(s, 0, left);
            right = Stage(s, 1, right);
        }

        return (left, right);
    }

    private float Read(float[] ring, long n)
    {
        if (table is null) return n < moduleLength ? ring[(int)(n & Mask)] : 0.0f;
        return MutableResampler.SampleAt(table, ring, Mask, moduleLength, n, 32000, rate);
    }

    // ModalRenderer.HighPass for one sample
    private float Stage(int stage, int channel, float x)
    {
        (double b0, double b1, double a1, double a2) = stages[stage];
        double[] st = core.Filter;
        int o = ((stage * 2) + channel) * 4;
        double y = Engine.Vanishing.Settled((b0 * x) + (b1 * st[o]) + (b0 * st[o + 1]) - (a1 * st[o + 2]) - (a2 * st[o + 3]));
        st[o + 1] = st[o];
        st[o] = x;
        st[o + 3] = st[o + 2];
        st[o + 2] = y;
        return (float)y;
    }
}
