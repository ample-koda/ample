// mda ePiano, ported to C# for AMPLE from mdaEPiano.cpp / mdaEPiano.h / mdaEPianoData.h of mda-vst2
// (https://github.com/elk-audio/mda-vst2, plugins/). The sample data in Instruments/MdaEPianoWaves.bin is the epianoData table of mdaEPianoData.h, unchanged;
// the cross-fade the original's constructor writes into the loops is done here when the table is loaded.
//
// MIT License
//
// Copyright (c) 2008 Paul Kellett
// Copyright (c) 2019 Elk Audio OS
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Reflection;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda-epiano block: the mda ePiano of Paul Kellett (a Rhodes-style electric piano), sample for sample. Eleven key groups with three velocity layers each of
/// looped 16-bit waves at 32000 Hz, played by a 16.16 fixed-point step with integer linear interpolation, a float envelope and a soft overdrive per voice, a pan by
/// note, a treble shelf and an LFO for tremolo or autopan after the voice sum, all in single-precision float as in the source's processReplacing.
/// exp and pow come from <see cref="DeterministicMath"/> (the same bits on every machine) where the source calls the C library.
/// Left out because they have no effect on the sound: the muffle filter values the source computes in noteOn but never uses, and its unused stretch tuning.
/// Not ported: the MIDI controllers of the original (sustain pedal, mod wheel on the modulation depth, CC 7 volume).
/// </summary>
internal sealed class MdaEPianoRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "mda-epiano";

    private const int Voices = 32;
    private const float Silence = 0.0001f;
    private const int Block = 64;   // voices below the silence level are dropped at the end of every block of this many samples (the host block of the original)

    // root and highest note of every third key group (the other two of each three are the louder velocity layers of the same keys)
    private static readonly int[] Root = [36, 43, 48, 55, 60, 67, 72, 79, 84, 91, 96];
    private static readonly int[] High = [39, 45, 51, 57, 63, 69, 75, 81, 87, 93, 999];

    // pos, end, loop of the 33 key groups (mdaEPiano.cpp; 28 and 31 are ghosts of 27 and 30)
    private static readonly int[,] Groups =
    {
        { 0, 8476, 4400 }, { 8477, 16248, 4903 }, { 16249, 34565, 6398 }, { 34566, 41384, 3938 }, { 41385, 45760, 1633 }, { 45761, 65211, 5245 },
        { 65212, 72897, 2937 }, { 72898, 78626, 2203 }, { 78627, 100387, 6368 }, { 100388, 116297, 10452 }, { 116298, 127661, 5217 },
        { 127662, 144113, 3099 }, { 144114, 152863, 4284 }, { 152864, 173107, 3916 }, { 173108, 192734, 2937 }, { 192735, 204598, 4732 },
        { 204599, 218995, 4733 }, { 218996, 233801, 2285 }, { 233802, 248011, 4098 }, { 248012, 265287, 4099 }, { 265288, 282255, 3609 },
        { 282256, 293776, 2446 }, { 293777, 312566, 6278 }, { 312567, 330200, 2283 }, { 330201, 348889, 2689 }, { 348890, 365675, 4370 },
        { 365676, 383661, 5225 }, { 383662, 393372, 2811 }, { 383662, 393372, 2811 }, { 393373, 406045, 4522 }, { 406046, 414486, 2306 },
        { 406046, 414486, 2306 }, { 414487, 422408, 2169 },
    };

    /// <summary>The programs of the original that are not copies of "Default", by the name the block writes; the twelve knobs 0..1 in the source's order.</summary>
    internal static readonly IReadOnlyDictionary<string, float[]> Presets = new Dictionary<string, float[]>(StringComparer.Ordinal)
    {
        ["classic"] = [0.500f, 0.500f, 0.500f, 0.500f, 0.500f, 0.650f, 0.250f, 0.500f, 0.50f, 0.500f, 0.146f, 0.000f],
        ["bright"] = [0.500f, 0.500f, 1.000f, 0.800f, 0.500f, 0.650f, 0.250f, 0.500f, 0.50f, 0.500f, 0.146f, 0.500f],
        ["mellow"] = [0.500f, 0.500f, 0.000f, 0.000f, 0.500f, 0.650f, 0.250f, 0.500f, 0.50f, 0.500f, 0.246f, 0.000f],
        ["autopan"] = [0.500f, 0.500f, 0.500f, 0.500f, 0.250f, 0.650f, 0.250f, 0.500f, 0.50f, 0.500f, 0.246f, 0.000f],
        ["tremolo"] = [0.500f, 0.500f, 0.500f, 0.500f, 0.750f, 0.650f, 0.250f, 0.500f, 0.50f, 0.500f, 0.246f, 0.000f],
    };

    // the knob names of the block, in the order of the original's parameters (tune, the 10th, is read in cents)
    private static readonly string[] KnobNames =
        ["decay", "release", "hardness", "treble", "modulation", "lfo-rate", "sensitivity", "width", "polyphony", "tune", "detune", "overdrive"];

    private static readonly Lazy<short[]> Waves = new(() =>
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MdaEPianoWaves.bin")!;
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        short[] waves = new short[bytes.Length / 2];
        for (int i = 0; i < waves.Length; i++) waves[i] = (short)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8));
        // extra xfade looping... (the constructor of the original, once)
        for (int k = 0; k < 28; k++)
        {
            int p0 = Groups[k, 1], p1 = Groups[k, 1] - Groups[k, 2];
            float xf = 1.0f;
            const float dxf = -0.02f;
            while (xf > 0.0f)
            {
                waves[p0] = (short)(((1.0f - xf) * waves[p0]) + (xf * waves[p1]));
                p0--;
                p1--;
                xf += dxf;
            }
        }

        return waves;
    });

    /// <summary>Gets the wave table as the original plays it (with the cross-fades of its constructor).</summary>
    internal static short[] WaveTable => Waves.Value;

    public string BlockType => Type;

    public string Id => "builtin.mda-epiano";

    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (Setup(r, length) is ({ } engine, double gain))
        {
            float[] l = new float[length], rr = new float[length];
            for (int frame = 0; frame < length; frame += 4096)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int n = Math.Min(4096, length - frame);
                engine.Render(l.AsSpan(frame, n), rr.AsSpan(frame, n));
            }

            if (FloatTake.Makes("mda-epiano", false, r.FloatMode)) return ValueTask.FromResult(InstrumentFloat.Out(l, rr, gain, r.SampleRate));
            for (int i = 0; i < length; i++)
            {
                left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                right[i] = FixedAudio.Clip((int)Math.Round(rr[i] * gain, MidpointRounding.AwayFromZero));
            }
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>
    /// The streaming twin of a block (Pulse): the same <see cref="Engine"/> as the build, so its frames are the take's bit for bit. Null (the take plays) when
    /// Build works something out before the render that the twin cannot follow: a control on a value, or notes that carry a bend (Build bends the take after).
    /// </summary>
    /// <param name="r">The request Build would render the take with.</param>
    /// <param name="notes">The notes the block gets.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The twin, or null.</returns>
    internal static Streaming.MdaStream? StreamOf(RenderRequest r, byte[]? notes, long length)
    {
        if (r.Block.ControlRefs.Count > 0 || r.Block.Froms.Any(f => !f.Disabled && f.Input != "notes")) return null;
        if (r.Block.Parameters.Any(p => p.Value.TrimStart().TrimStart('"').StartsWith(ControlBinding.Prefix, StringComparison.Ordinal))) return null;
        if (notes is not null && notes.AsSpan().IndexOf("\"bend\""u8) >= 0) return null;
        string text = string.Join(';', r.Block.Parameters.Select(p => p.Name + "=" + p.Value));
        (Engine? engine, double gain) = Setup(r, length) is ({ } e, double g) ? (e, g) : (null, 0);
        return new Streaming.MdaStream(Type, engine, gain, length, stereo: true, text, InstrumentOut.Floats(r.Block.Type, r));
    }

    // the engine and the gain of a block as the build reads them; null for a block that is off (silence)
    private static (Engine Engine, double Gain)? Setup(RenderRequest r, long length)
    {
        string? Written(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : null;
        string Text(string name) => Written(name) ?? r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Text("enabled") == "off") return null;
        (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        return (new Engine(KnobsOf(Text, Written), [.. notes.Select(n => (n.Start, (long)n.Held, n.Pitch, n.Velocity))], r.SampleRate, length), GainOf(Text));
    }

    /// <summary>The knobs of a block: <paramref name="text"/> gives the written value or the template default, <paramref name="written"/> only the written one.</summary>
    internal static Knobs KnobsOf(Func<string, string> text, Func<string, string?> written) =>
        Knobs.Of(text("preset"), written) with { Nearest = text("rounding") == "nearest" };

    /// <summary>The factor from float to the take's integers: 10^(gain/20) x 32768, the gain clamped to -36..24 dB.</summary>
    internal static double GainOf(Func<string, string> text) => DeterministicMath.Exp10(Math.Clamp(MdaPianoRenderer.Number(text("gain"), 0), -36, 24) / 20) * 32768;

    /// <summary>The twelve knobs of the original, 0..1 each, in its order.</summary>
    internal readonly record struct Knobs(float Decay, float Release, float Hardness, float Treble, float Modulation, float LfoRate, float Sensitivity,
        float Width, float Polyphony, float Tune, float Detune, float Overdrive)
    {
        /// <summary>Gets whether a float becomes a whole number by rounding to nearest (even on a tie) instead of the source's truncation.</summary>
        public bool Nearest { get; init; }

        /// <summary>The program "Default" of the original.</summary>
        public static Knobs Preset { get; } = Of("classic", _ => null);

        /// <summary>Reads the knobs of a block: a knob the block writes (percent, tune in cents) wins over the preset's value.</summary>
        public static Knobs Of(string preset, Func<string, string?> written)
        {
            float[] p = Presets.GetValueOrDefault(preset) ?? Presets["classic"];
            float K(int i)
            {
                if (written(KnobNames[i]) is not { } text) return p[i];
                return i == 9
                    ? (float)(0.5 + (Math.Clamp(MdaPianoRenderer.Number(text, 0), -50, 50) / 100))
                    : (float)Math.Clamp(MdaPianoRenderer.Number(text, p[i] * 100.0) / 100, 0, 1);
            }

            return new(K(0), K(1), K(2), K(3), K(4), K(5), K(6), K(7), K(8), K(9), K(10), K(11));
        }
    }

    private struct Voice
    {
        public int Delta, Frac, Pos, End, Loop, Note;
        public float Env, Dec, OutL, OutR;
    }

    /// <summary>Renders notes (start and held length in samples, pitch, velocity 1-127) into two float channels, as the original's processReplacing at <paramref name="rate"/>.</summary>
    internal static void Render(Knobs k, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, float[] outL, float[] outR, CancellationToken token = default)
    {
        Engine engine = new(k, notes, rate, outL.Length);
        for (int frame = 0; frame < outL.Length; frame += 4096)
        {
            token.ThrowIfCancellationRequested();
            int n = Math.Min(4096, outL.Length - frame);
            engine.Render(outL.AsSpan(frame, n), outR.AsSpan(frame, n));
        }
    }

    /// <summary>
    /// The ePiano as a running machine: the original's processReplacing frame by frame, with its state (voices, treble filter, LFO, the next event) kept between
    /// calls. The build renders a take with it in one go and the streaming twin (Streaming/MdaStream.cs) buffer by buffer; the host block of 64 samples (where
    /// silent voices are dropped) is counted from frame 0 of the take, so any buffer size gives the same samples.
    /// </summary>
    internal sealed class Engine : Ample.Audio.Streaming.IMdaVoices
    {
        private readonly short[] waves = Waves.Value;
        private readonly Knobs k;
        private readonly float iFs, treb, tfrq, lmod, rmod, dlfo, velsens, width, fine, random, od;
        private readonly int size, poly;
        private readonly List<(long At, int Note, int Velocity)> events;
        private readonly Voice[] voice = new Voice[Voices];
        private readonly (int Note, int Velocity)[] live = new (int, int)[64];
        private int liveCount;
        private float tl, tr, lfo0, lfo1;
        private int active, e;

        /// <summary>Initializes a new instance of the <see cref="Engine"/> class: the original's update() for the knobs, every voice silent at frame 0.</summary>
        /// <param name="k">The knobs.</param>
        /// <param name="notes">The notes (start and held length in samples, pitch, velocity 1-127).</param>
        /// <param name="rate">The sample rate.</param>
        /// <param name="length">The frames of the take (a note that starts at or after it is not played).</param>
        public Engine(Knobs k, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, long length)
        {
            this.k = k;
            Notes = notes;
            float fs = rate;
            iFs = 1.0f / fs;
            // update()
            size = ToInt((12.0f * k.Hardness) - 6.0f);
            treb = (4.0f * k.Treble * k.Treble) - 1.0f;   // treble gain
            tfrq = k.Treble > 0.5f ? 14000.0f : 5000.0f;   // treble freq
            tfrq = 1.0f - (float)DeterministicMath.Exp(-iFs * tfrq);
            lmod = k.Modulation + k.Modulation - 1.0f;   // lfo depth
            rmod = k.Modulation < 0.5f ? -lmod : lmod;
            dlfo = 6.283f * iFs * (float)DeterministicMath.Exp((6.22f * k.LfoRate) - 2.61f);   // lfo rate
            velsens = 1.0f + k.Sensitivity + k.Sensitivity;
            if (k.Sensitivity < 0.25f) velsens -= 0.75f - (3.0f * k.Sensitivity);
            width = 0.03f * k.Width;
            poly = 1 + ToInt(31.9f * k.Polyphony);
            fine = k.Tune - 0.5f;
            random = 0.077f * k.Detune * k.Detune;
            od = 1.8f * k.Overdrive;

            events = [];
            // events in time order; at the same sample the note-offs come first, then the note-ons in the order of the notes (a stable sort, as MIDI would bring them)
            foreach ((long start, long held, int pitch, int velocity) in notes)
            {
                if (start >= length) continue;
                events.Add((Math.Max(0, start), pitch, Math.Clamp(velocity, 1, 127)));
                events.Add((Math.Max(0, start) + Math.Max(1, held), pitch, 0));
            }

            events = [.. events.OrderBy(x => x.At).ThenBy(x => x.Velocity > 0)];
            Seek(0);
        }

        /// <inheritdoc/>
        public long Position { get; private set; }

        /// <inheritdoc/>
        public IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> Notes { get; }

        /// <inheritdoc/>
        public void Seek(long frame)
        {
            lock (live) liveCount = 0;
            for (int v = 0; v < Voices; v++) voice[v] = new Voice { Env = 0.0f, Dec = 0.99f };
            tl = tr = lfo0 = 0.0f;
            lfo1 = 1.0f;
            active = 0;
            e = 0;
            while (e < events.Count && events[e].At < frame) e++;
            Position = frame;
        }

        /// <inheritdoc/>
        public void Render(Span<float> outL, Span<float> outR)
        {
            for (int f = 0; f < outL.Length; f++)
            {
                long t = Position;
                while (e < events.Count && events[e].At == t)
                {
                    Event(events[e].Note, events[e].Velocity);
                    e++;
                }

                if (liveCount > 0)
                {
                    lock (live)
                    {
                        for (int i = 0; i < liveCount; i++) Event(live[i].Note, live[i].Velocity);
                        liveCount = 0;
                    }
                }

                float l = 0.0f, r = 0.0f;
                for (int v = 0; v < active; v++)
                {
                    ref Voice V = ref voice[v];
                    V.Frac += V.Delta;   // integer-based linear interpolation
                    V.Pos += V.Frac >> 16;
                    V.Frac &= 0xFFFF;
                    if (V.Pos > V.End) V.Pos -= V.Loop;
                    int i = waves[V.Pos] + ((V.Frac * (waves[V.Pos + 1] - waves[V.Pos])) >> 16);
                    float x = V.Env * i / 32768.0f;
                    V.Env *= V.Dec;   // envelope
                    if (x > 0.0f)
                    {
                        x -= od * x * x;   // overdrive
                        if (x < -V.Env) x = -V.Env;
                    }

                    l += V.OutL * x;
                    r += V.OutR * x;
                }

                tl += tfrq * (l - tl);   // treble boost
                tr += tfrq * (r - tr);
                r += treb * (r - tr);
                l += treb * (l - tl);
                lfo0 += dlfo * lfo1;   // LFO for tremolo and autopan
                lfo1 -= dlfo * lfo0;
                l += l * lmod * lfo1;
                r += r * rmod * lfo1;
                outL[f] = l;
                outR[f] = r;
                Position = t + 1;
                if (Position % Block == 0) EndOfBlock();
            }
        }

        /// <inheritdoc/>
        public bool Live(int note, int velocity)
        {
            lock (live)
            {
                if (liveCount == live.Length) return false;
                live[liveCount++] = (note, velocity);
                return true;
            }
        }

        /// <inheritdoc/>
        public long[] Save()
        {
            const int Head = 8, Each = 10;
            long[] s = new long[Head + (Voices * Each)];
            s[0] = Position;
            s[1] = e;
            s[2] = active;
            s[3] = BitConverter.SingleToInt32Bits(tl);
            s[4] = BitConverter.SingleToInt32Bits(tr);
            s[5] = BitConverter.SingleToInt32Bits(lfo0);
            s[6] = BitConverter.SingleToInt32Bits(lfo1);
            s[7] = Voices;
            for (int v = 0; v < Voices; v++)
            {
                Voice V = voice[v];
                int at = Head + (v * Each);
                s[at] = V.Delta;
                s[at + 1] = V.Frac;
                s[at + 2] = V.Pos;
                s[at + 3] = V.End;
                s[at + 4] = V.Loop;
                s[at + 5] = V.Note;
                s[at + 6] = BitConverter.SingleToInt32Bits(V.Env);
                s[at + 7] = BitConverter.SingleToInt32Bits(V.Dec);
                s[at + 8] = BitConverter.SingleToInt32Bits(V.OutL);
                s[at + 9] = BitConverter.SingleToInt32Bits(V.OutR);
            }

            return s;
        }

        /// <inheritdoc/>
        public void Load(long[] values)
        {
            const int Head = 8, Each = 10;
            if (values.Length != Head + (Voices * Each) || values[7] != Voices) throw new ArgumentException("not a state of the mda ePiano", nameof(values));
            Position = values[0];
            e = (int)Math.Clamp(values[1], 0, events.Count);
            active = (int)Math.Clamp(values[2], 0, Voices);
            tl = BitConverter.Int32BitsToSingle((int)values[3]);
            tr = BitConverter.Int32BitsToSingle((int)values[4]);
            lfo0 = BitConverter.Int32BitsToSingle((int)values[5]);
            lfo1 = BitConverter.Int32BitsToSingle((int)values[6]);
            for (int v = 0; v < Voices; v++)
            {
                int at = Head + (v * Each);
                voice[v] = new Voice
                {
                    Delta = (int)values[at],
                    Frac = (int)values[at + 1],
                    Pos = (int)values[at + 2],
                    End = (int)values[at + 3],
                    Loop = (int)values[at + 4],
                    Note = (int)values[at + 5],
                    Env = BitConverter.Int32BitsToSingle((int)values[at + 6]),
                    Dec = BitConverter.Int32BitsToSingle((int)values[at + 7]),
                    OutL = BitConverter.Int32BitsToSingle((int)values[at + 8]),
                    OutR = BitConverter.Int32BitsToSingle((int)values[at + 9]),
                };
            }
        }

        private int ToInt(float x) => k.Nearest ? (int)MathF.Round(x, MidpointRounding.ToEven) : (int)x;

        // the end of a host block: anti-denormal on the treble filter, voices below the silence level are dropped
        private void EndOfBlock()
        {
            if (MathF.Abs(tl) < 1.0e-10f) tl = 0.0f;   // anti-denormal
            if (MathF.Abs(tr) < 1.0e-10f) tr = 0.0f;
            for (int v = 0; v < active; v++)
            {
                if (voice[v].Env < Silence) voice[v] = voice[--active];
            }
        }

        // a MIDI note event of processReplacing: the LFO phase is reset when nothing sounds, then noteOn (velocity 0 lets the note go)
        private void Event(int note, int velocity)
        {
            if (active == 0 && k.Modulation > 0.5f) { lfo0 = -0.7071f; lfo1 = 0.7071f; }   // reset LFO phase - good idea?
            NoteOn(note, velocity);
        }

        private void NoteOn(int note, int velocity)
        {
            const float volume = 0.2f;
            if (velocity > 0)
            {
                int vl = 0;
                if (active < poly)
                {
                    vl = active++;
                }
                else
                {
                    float quietest = 99.0f;
                    for (int v = 0; v < poly; v++)
                    {
                        if (voice[v].Env < quietest) { quietest = voice[v].Env; vl = v; }
                    }
                }

                int kk = (note - 60) * (note - 60);
                float l = fine + (random * ((kk % 13) - 6.5f));   // random & fine tune (the source's stretch is 0)
                int s = size;   // no velocity to hardness in ePiano
                int g = 0;
                while (note > High[g / 3] + s) g += 3;   // find keygroup
                l += note - Root[g / 3];   // pitch
                l = 32000.0f * iFs * (float)DeterministicMath.Exp(0.05776226505 * l);
                ref Voice V = ref voice[vl];
                V.Delta = ToInt(65536.0f * l);
                V.Frac = 0;
                if (velocity > 48) g++;   // mid velocity sample
                if (velocity > 80) g++;   // high velocity sample
                V.Pos = Groups[g, 0];
                V.End = Groups[g, 1] - 1;
                V.Loop = Groups[g, 2];
                V.Env = (3.0f + (2.0f * velsens)) * (float)DeterministicMath.Exp(velsens * MdaPianoRenderer.Ln(0.0078f * velocity));   // velocity: pow(x, velsens)
                if (note > 60) V.Env *= (float)DeterministicMath.Exp(0.01f * (60 - note));   // new! high notes quieter
                V.Note = note;   // note -> pan
                int n = Math.Clamp(note, 12, 108);
                V.OutR = volume + (volume * width * (n - 60));
                V.OutL = volume + volume - V.OutR;
                n = Math.Max(n, 44);   // limit max decay length
                V.Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(-1.0 + (0.03 * n) - (2.0f * k.Decay)));
            }
            else
            {
                for (int v = 0; v < Voices; v++)
                {
                    if (voice[v].Note == note) voice[v].Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(6.0 + (0.01 * note) - (5.0 * k.Release)));
                }
            }
        }
    }
}
