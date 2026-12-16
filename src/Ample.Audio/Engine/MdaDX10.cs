// mda DX10, ported to C# for AMPLE from mdaDX10.cpp / mdaDX10.h of mda-vst2 (https://github.com/elk-audio/mda-vst2, plugins/), with its 32 programs.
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

using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda-dx10 block: the mda DX10 of Paul Kellett, a two-operator FM synthesizer, sample for sample. Per voice a sine modulator (a recursive oscillator) with
/// its own envelope drives the phase of a carrier read through a fifth-order sine approximation ("waveform"), with an attack-smoothed carrier envelope; a sine LFO
/// stepped every 100 samples adds vibrato. Eight voices, mono, in single-precision float as the source's processReplacing; the host block (64 samples here) decides
/// when finished voices are freed and when a block is silent. The same <see cref="Engine"/> plays the take and the streaming twin of Pulse.
/// exp, sin and cos come from <see cref="DeterministicMath"/> where the source calls the C library.
/// Not ported: the MIDI controllers of the original (pitch bend, mod wheel on the vibrato, CC 7 volume, sustain pedal).
/// Checked against the original compiled as it is: spec-tests/mda/dx10-reference.json, tools/mda-reference/README.md.
/// </summary>
internal sealed class MdaDX10Renderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "mda-dx10";

    private const int Voices = 8;
    private const float Silence = 0.0003f;
    private const int Block = 64;

    /// <summary>The 32 programs of the original by the name the block writes (its own name in lower case, words joined by "-"); the sixteen knobs 0..1.</summary>
    internal static readonly IReadOnlyList<(string Name, string Original, float[] Knobs)> Programs =
    [
        ("bright-e-piano", "Bright E.Piano", [0.000f, 0.650f, 0.441f, 0.842f, 0.329f, 0.230f, 0.800f, 0.050f, 0.800f, 0.900f, 0.000f, 0.500f, 0.500f, 0.447f, 0.000f, 0.414f]),
        ("jazz-e-piano", "Jazz E.Piano", [0.000f, 0.500f, 0.100f, 0.671f, 0.000f, 0.441f, 0.336f, 0.243f, 0.800f, 0.500f, 0.000f, 0.500f, 0.500f, 0.178f, 0.000f, 0.500f]),
        ("e-piano-pad", "E.Piano Pad", [0.000f, 0.700f, 0.400f, 0.230f, 0.184f, 0.270f, 0.474f, 0.224f, 0.800f, 0.974f, 0.250f, 0.500f, 0.500f, 0.428f, 0.836f, 0.500f]),
        ("fuzzy-e-piano", "Fuzzy E.Piano", [0.000f, 0.700f, 0.400f, 0.320f, 0.217f, 0.599f, 0.670f, 0.309f, 0.800f, 0.500f, 0.263f, 0.507f, 0.500f, 0.276f, 0.638f, 0.526f]),
        ("soft-chimes", "Soft Chimes", [0.400f, 0.600f, 0.650f, 0.760f, 0.000f, 0.390f, 0.250f, 0.160f, 0.900f, 0.500f, 0.362f, 0.500f, 0.500f, 0.401f, 0.296f, 0.493f]),
        ("harpsichord", "Harpsichord", [0.000f, 0.342f, 0.000f, 0.280f, 0.000f, 0.880f, 0.100f, 0.408f, 0.740f, 0.000f, 0.000f, 0.600f, 0.500f, 0.842f, 0.651f, 0.500f]),
        ("funk-clav", "Funk Clav", [0.000f, 0.400f, 0.100f, 0.360f, 0.000f, 0.875f, 0.160f, 0.592f, 0.800f, 0.500f, 0.000f, 0.500f, 0.500f, 0.303f, 0.868f, 0.500f]),
        ("sitar", "Sitar", [0.000f, 0.500f, 0.704f, 0.230f, 0.000f, 0.151f, 0.750f, 0.493f, 0.770f, 0.500f, 0.000f, 0.400f, 0.500f, 0.421f, 0.632f, 0.500f]),
        ("chiff-organ", "Chiff Organ", [0.600f, 0.990f, 0.400f, 0.320f, 0.283f, 0.570f, 0.300f, 0.050f, 0.240f, 0.500f, 0.138f, 0.500f, 0.500f, 0.283f, 0.822f, 0.500f]),
        ("tinkle", "Tinkle", [0.000f, 0.500f, 0.650f, 0.368f, 0.651f, 0.395f, 0.550f, 0.257f, 0.900f, 0.500f, 0.300f, 0.800f, 0.500f, 0.000f, 0.414f, 0.500f]),
        ("space-pad", "Space Pad", [0.000f, 0.700f, 0.520f, 0.230f, 0.197f, 0.520f, 0.720f, 0.280f, 0.730f, 0.500f, 0.250f, 0.500f, 0.500f, 0.336f, 0.428f, 0.500f]),
        ("koto", "Koto", [0.000f, 0.240f, 0.000f, 0.390f, 0.000f, 0.880f, 0.100f, 0.600f, 0.740f, 0.500f, 0.000f, 0.500f, 0.500f, 0.526f, 0.480f, 0.500f]),
        ("harp", "Harp", [0.000f, 0.500f, 0.700f, 0.160f, 0.000f, 0.158f, 0.349f, 0.000f, 0.280f, 0.900f, 0.000f, 0.618f, 0.500f, 0.401f, 0.000f, 0.500f]),
        ("jazz-guitar", "Jazz Guitar", [0.000f, 0.500f, 0.100f, 0.390f, 0.000f, 0.490f, 0.250f, 0.250f, 0.800f, 0.500f, 0.000f, 0.500f, 0.500f, 0.263f, 0.145f, 0.500f]),
        ("steel-drum", "Steel Drum", [0.000f, 0.300f, 0.507f, 0.480f, 0.730f, 0.000f, 0.100f, 0.303f, 0.730f, 1.000f, 0.000f, 0.600f, 0.500f, 0.579f, 0.000f, 0.500f]),
        ("log-drum", "Log Drum", [0.000f, 0.300f, 0.500f, 0.320f, 0.000f, 0.467f, 0.079f, 0.158f, 0.500f, 0.500f, 0.000f, 0.400f, 0.500f, 0.151f, 0.020f, 0.500f]),
        ("trumpet", "Trumpet", [0.000f, 0.990f, 0.100f, 0.230f, 0.000f, 0.000f, 0.200f, 0.450f, 0.800f, 0.000f, 0.112f, 0.600f, 0.500f, 0.711f, 0.000f, 0.401f]),
        ("horn", "Horn", [0.280f, 0.990f, 0.280f, 0.230f, 0.000f, 0.180f, 0.400f, 0.300f, 0.800f, 0.500f, 0.000f, 0.400f, 0.500f, 0.217f, 0.480f, 0.500f]),
        ("reed-1", "Reed 1", [0.220f, 0.990f, 0.250f, 0.170f, 0.000f, 0.240f, 0.310f, 0.257f, 0.900f, 0.757f, 0.000f, 0.500f, 0.500f, 0.697f, 0.803f, 0.500f]),
        ("reed-2", "Reed 2", [0.220f, 0.990f, 0.250f, 0.450f, 0.070f, 0.240f, 0.310f, 0.360f, 0.900f, 0.500f, 0.211f, 0.500f, 0.500f, 0.184f, 0.000f, 0.414f]),
        ("violin", "Violin", [0.697f, 0.990f, 0.421f, 0.230f, 0.138f, 0.750f, 0.390f, 0.513f, 0.800f, 0.316f, 0.467f, 0.678f, 0.500f, 0.743f, 0.757f, 0.487f]),
        ("chunky-bass", "Chunky Bass", [0.000f, 0.400f, 0.000f, 0.280f, 0.125f, 0.474f, 0.250f, 0.100f, 0.500f, 0.500f, 0.000f, 0.400f, 0.500f, 0.579f, 0.592f, 0.500f]),
        ("e-bass", "E.Bass", [0.230f, 0.500f, 0.100f, 0.395f, 0.000f, 0.388f, 0.092f, 0.250f, 0.150f, 0.500f, 0.200f, 0.200f, 0.500f, 0.178f, 0.822f, 0.500f]),
        ("clunk-bass", "Clunk Bass", [0.000f, 0.600f, 0.400f, 0.230f, 0.000f, 0.450f, 0.320f, 0.050f, 0.900f, 0.500f, 0.000f, 0.200f, 0.500f, 0.520f, 0.105f, 0.500f]),
        ("thick-bass", "Thick Bass", [0.000f, 0.600f, 0.400f, 0.170f, 0.145f, 0.290f, 0.350f, 0.100f, 0.900f, 0.500f, 0.000f, 0.400f, 0.500f, 0.441f, 0.309f, 0.500f]),
        ("sine-bass", "Sine Bass", [0.000f, 0.600f, 0.490f, 0.170f, 0.151f, 0.099f, 0.400f, 0.000f, 0.900f, 0.500f, 0.000f, 0.400f, 0.500f, 0.118f, 0.013f, 0.500f]),
        ("square-bass", "Square Bass", [0.000f, 0.600f, 0.100f, 0.320f, 0.000f, 0.350f, 0.670f, 0.100f, 0.150f, 0.500f, 0.000f, 0.200f, 0.500f, 0.303f, 0.730f, 0.500f]),
        ("upright-bass-1", "Upright Bass 1", [0.300f, 0.500f, 0.400f, 0.280f, 0.000f, 0.180f, 0.540f, 0.000f, 0.700f, 0.500f, 0.000f, 0.400f, 0.500f, 0.296f, 0.033f, 0.500f]),
        ("upright-bass-2", "Upright Bass 2", [0.300f, 0.500f, 0.400f, 0.360f, 0.000f, 0.461f, 0.070f, 0.070f, 0.700f, 0.500f, 0.000f, 0.400f, 0.500f, 0.546f, 0.467f, 0.500f]),
        ("harmonics", "Harmonics", [0.000f, 0.500f, 0.500f, 0.280f, 0.000f, 0.330f, 0.200f, 0.000f, 0.700f, 0.500f, 0.000f, 0.500f, 0.500f, 0.151f, 0.079f, 0.500f]),
        ("scratch", "Scratch", [0.000f, 0.500f, 0.000f, 0.000f, 0.240f, 0.580f, 0.630f, 0.000f, 0.000f, 0.500f, 0.000f, 0.600f, 0.500f, 0.816f, 0.243f, 0.500f]),
        ("syn-tom", "Syn Tom", [0.000f, 0.355f, 0.350f, 0.000f, 0.105f, 0.000f, 0.000f, 0.200f, 0.500f, 0.500f, 0.000f, 0.645f, 0.500f, 1.000f, 0.296f, 0.500f]),
    ];

    // the knob names of the block in the order of the original's parameters (octave is a whole number of octaves, tune in cents)
    private static readonly string[] KnobNames =
    [
        "attack", "decay", "release", "coarse", "fine", "mod-init", "mod-decay", "mod-sustain", "mod-release", "mod-velocity", "vibrato", "octave", "tune",
        "waveform", "mod-thru", "lfo-rate",
    ];

    public string BlockType => Type;

    public string Id => "builtin.mda-dx10";

    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (Setup(r, length) is ({ } engine, double gain))
        {
            float[] mono = new float[length];
            for (int frame = 0; frame < length; frame += 4096)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int n = Math.Min(4096, length - frame);
                engine.Render(mono.AsSpan(frame, n), Span<float>.Empty);
            }

            if (FloatTake.Makes("mda-dx10", false, r.FloatMode)) return ValueTask.FromResult(InstrumentFloat.Out(mono, null, gain, r.SampleRate));
            for (int i = 0; i < length; i++) left[i] = right[i] = FixedAudio.Clip((int)Math.Round(mono[i] * gain, MidpointRounding.AwayFromZero));
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>
    /// The streaming twin of a block (Pulse): the same <see cref="Engine"/> as the build, so its frames are the take's bit for bit. Null (the take plays) when
    /// Build works something out before the render that the twin cannot follow: a control on a value, or notes that carry a bend.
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
        return new Streaming.MdaStream(Type, engine, gain, length, stereo: false, text, InstrumentOut.Floats(r.Block.Type, r));
    }

    // the engine and the gain of a block as the build reads them; null for a block that is off (silence)
    private static (Engine Engine, double Gain)? Setup(RenderRequest r, long length)
    {
        string? Written(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : null;
        string Text(string name) => Written(name) ?? r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Text("enabled") == "off") return null;
        (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        double gain = DeterministicMath.Exp10(Math.Clamp(MdaPianoRenderer.Number(Text("gain"), 0), -36, 24) / 20) * 32768;
        return (new Engine(KnobsOf(Text("preset"), Written), [.. notes.Select(n => (n.Start, (long)n.Held, n.Pitch, n.Velocity))], r.SampleRate, length), gain);
    }

    /// <summary>The sixteen knobs of a block, 0..1 in the original's order: a knob the block writes (percent; octave in octaves, tune in cents) wins over the preset.</summary>
    internal static float[] KnobsOf(string preset, Func<string, string?> written)
    {
        float[] p = [.. (Programs.FirstOrDefault(x => x.Name == preset).Knobs ?? Programs[0].Knobs)];
        for (int i = 0; i < p.Length; i++)
        {
            if (written(KnobNames[i]) is not { } text) continue;
            p[i] = i switch
            {
                // floor(p * 6.9) - 3 is the octave the original shows; the middle of its step keeps floor exact
                11 => (float)((Math.Clamp(Math.Round(MdaPianoRenderer.Number(text, 0)), -3, 3) + 3.5) / 6.9),
                12 => (float)(0.5 + (Math.Clamp(MdaPianoRenderer.Number(text, 0), -100, 100) / 200)),
                _ => (float)Math.Clamp(MdaPianoRenderer.Number(text, p[i] * 100.0) / 100, 0, 1),
            };
        }

        return p;
    }

    /// <summary>Renders notes (start and held length in samples, pitch, velocity 1-127) into one float channel, as the original's processReplacing at <paramref name="rate"/>.</summary>
    internal static void Render(float[] param, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, float[] output, CancellationToken token = default)
    {
        Engine engine = new(param, notes, rate, output.Length);
        for (int frame = 0; frame < output.Length; frame += 4096)
        {
            token.ThrowIfCancellationRequested();
            int n = Math.Min(4096, output.Length - frame);
            engine.Render(output.AsSpan(frame, n), Span<float>.Empty);
        }
    }

    private struct Voice
    {
        public float Env, Dmod, Mod0, Mod1, Menv, Mlev, Mdec, Car, Dcar, Cenv, Catt, Cdec;
        public int Note;
    }

    /// <summary>
    /// The DX10 as a running machine: the original's processReplacing frame by frame, with its state (voices, LFO and its step counter, the next event) kept
    /// between calls. The host block of 64 samples (where finished voices are freed, and a block with no voice and no note is skipped) is counted from frame 0
    /// of the take, so any buffer size gives the same samples. The output is mono; a second span, when it is not empty, gets the same samples.
    /// </summary>
    internal sealed class Engine : Streaming.IMdaVoices
    {
        private const int Head = 8, Each = 13;
        private readonly float[] param;
        private readonly float tune, ratio, depth, dept2, velsens, vibrato, catt, cdec, crel, mdec, mrel, rich, modmix, dlfo;
        private readonly List<(long At, int Note, int Velocity)> events;
        private readonly Voice[] voice = new Voice[Voices];
        private readonly (int Note, int Velocity)[] live = new (int, int)[64];
        private int liveCount;
        private float lfo0, lfo1, mw;
        private int k, active, e;
        private bool quiet;

        /// <summary>Initializes a new instance of the <see cref="Engine"/> class: the original's update() for the knobs, every voice silent at frame 0.</summary>
        /// <param name="param">The sixteen knobs, 0..1.</param>
        /// <param name="notes">The notes (start and held length in samples, pitch, velocity 1-127).</param>
        /// <param name="rate">The sample rate.</param>
        /// <param name="length">The frames of the take (a note that starts at or after it is not played).</param>
        public Engine(float[] param, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, long length)
        {
            this.param = [.. param];
            Notes = notes;
            // update()
            float ifs = 1.0f / rate;
            // sample-math-ok: ScaleB(1, n) is the exact power of two 2^n, as 2^n by multiplication would be
            tune = (float)(8.175798915644 * ifs * Math.ScaleB(1.0, (int)Math.Floor(param[11] * 6.9) - 2));
            float rati = (float)Math.Floor(40.1f * param[3] * param[3]);
            float ratf;
            if (param[4] < 0.5f)
            {
                ratf = 0.2f * param[4] * param[4];
            }
            else
            {
                ratf = (int)(8.9f * param[4]) switch
                {
                    4 => 0.25f,
                    5 => 0.33333333f,
                    6 => 0.50f,
                    7 => 0.66666667f,
                    _ => 0.75f,
                };
            }

            ratio = 1.570796326795f * (rati + ratf);
            depth = 0.0002f * param[5] * param[5];
            dept2 = 0.0002f * param[7] * param[7];
            velsens = param[9];
            vibrato = 0.001f * param[10] * param[10];
            catt = 1.0f - (float)DeterministicMath.Exp(-ifs * DeterministicMath.Exp(8.0 - (8.0 * param[0])));
            cdec = param[1] > 0.98f ? 1.0f : (float)DeterministicMath.Exp(-ifs * DeterministicMath.Exp(5.0 - (8.0 * param[1])));
            crel = (float)DeterministicMath.Exp(-ifs * DeterministicMath.Exp(5.0 - (5.0 * param[2])));
            mdec = 1.0f - (float)DeterministicMath.Exp(-ifs * DeterministicMath.Exp(6.0 - (7.0 * param[6])));
            mrel = 1.0f - (float)DeterministicMath.Exp(-ifs * DeterministicMath.Exp(5.0 - (8.0 * param[8])));
            rich = 0.50f - (3.0f * param[13] * param[13]);
            modmix = 0.25f * param[14] * param[14];
            dlfo = 628.3f * ifs * 25.0f * param[15] * param[15];

            // events in time order; at the same sample the note-offs come first, then the note-ons in the order of the notes (a stable sort)
            List<(long At, int Note, int Velocity)> list = [];
            foreach ((long start, long held, int pitch, int velocity) in notes)
            {
                if (start >= length) continue;
                list.Add((Math.Max(0, start), pitch, Math.Clamp(velocity, 1, 127)));
                list.Add((Math.Max(0, start) + Math.Max(1, held), pitch, 0));
            }

            events = [.. list.OrderBy(x => x.At).ThenBy(x => x.Velocity > 0)];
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
            for (int v = 0; v < Voices; v++) voice[v] = new Voice { Cdec = 0.99f };   // all notes off
            lfo0 = mw = 0.0f;
            lfo1 = 1.0f;
            k = 0;
            active = 0;
            quiet = false;
            e = 0;
            while (e < events.Count && events[e].At < frame) e++;
            Position = frame;
        }

        /// <inheritdoc/>
        public void Render(Span<float> outL, Span<float> outR)
        {
            float w = rich, m = modmix;
            for (int f = 0; f < outL.Length; f++)
            {
                long t = Position;
                if (t % Block == 0)
                {
                    // a block with no voice and no note is silent and stands still (the original's "completely empty block")
                    quiet = active == 0 && !(e < events.Count && events[e].At < t + Block) && liveCount == 0;
                }

                if (quiet && liveCount > 0) quiet = false;
                if (quiet)
                {
                    outL[f] = 0.0f;
                    Position = t + 1;
                    continue;
                }

                while (e < events.Count && events[e].At == t)
                {
                    NoteOn(events[e].Note, events[e].Velocity);
                    e++;
                }

                if (liveCount > 0)
                {
                    lock (live)
                    {
                        for (int i = 0; i < liveCount; i++) NoteOn(live[i].Note, live[i].Velocity);
                        liveCount = 0;
                    }
                }

                float o = 0.0f;
                if (--k < 0)
                {
                    lfo0 += dlfo * lfo1;   // sine LFO
                    lfo1 -= dlfo * lfo0;
                    mw = lfo1 * vibrato;   // the original's mod wheel is 0 here
                    k = 100;
                }

                for (int v = 0; v < Voices; v++)
                {
                    ref Voice V = ref voice[v];
                    float en = V.Env;
                    if (en > Silence)
                    {
                        V.Env = en * V.Cdec;   // decay & release
                        V.Cenv += V.Catt * (en - V.Cenv);   // attack
                        float x = (V.Dmod * V.Mod0) - V.Mod1;
                        V.Mod1 = V.Mod0;
                        V.Mod0 = x;
                        V.Menv += V.Mdec * (V.Mlev - V.Menv);
                        x = V.Car + V.Dcar + (x * V.Menv) + mw;   // carrier phase
                        while (x > 1.0f) x -= 2.0f;   // wrap phase
                        while (x < -1.0f) x += 2.0f;
                        V.Car = x;
                        o += V.Cenv * ((m * V.Mod1) + (x + (x * x * x * ((w * x * x) - 1.0f - w))));   // mod thru-mix, 5th-order sine approximation
                    }
                }

                outL[f] = o;
                Position = t + 1;
                if (Position % Block == 0) EndOfBlock();
            }

            if (!outR.IsEmpty) outL.CopyTo(outR);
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
            long[] s = new long[Head + (Voices * Each)];
            s[0] = Position;
            s[1] = e;
            s[2] = active;
            s[3] = k;
            s[4] = BitConverter.SingleToInt32Bits(lfo0);
            s[5] = BitConverter.SingleToInt32Bits(lfo1);
            s[6] = BitConverter.SingleToInt32Bits(mw);
            s[7] = quiet ? 1 : 0;
            for (int v = 0; v < Voices; v++)
            {
                Voice V = voice[v];
                int at = Head + (v * Each);
                s[at] = BitConverter.SingleToInt32Bits(V.Env);
                s[at + 1] = BitConverter.SingleToInt32Bits(V.Dmod);
                s[at + 2] = BitConverter.SingleToInt32Bits(V.Mod0);
                s[at + 3] = BitConverter.SingleToInt32Bits(V.Mod1);
                s[at + 4] = BitConverter.SingleToInt32Bits(V.Menv);
                s[at + 5] = BitConverter.SingleToInt32Bits(V.Mlev);
                s[at + 6] = BitConverter.SingleToInt32Bits(V.Mdec);
                s[at + 7] = BitConverter.SingleToInt32Bits(V.Car);
                s[at + 8] = BitConverter.SingleToInt32Bits(V.Dcar);
                s[at + 9] = BitConverter.SingleToInt32Bits(V.Cenv);
                s[at + 10] = BitConverter.SingleToInt32Bits(V.Catt);
                s[at + 11] = BitConverter.SingleToInt32Bits(V.Cdec);
                s[at + 12] = V.Note;
            }

            return s;
        }

        /// <inheritdoc/>
        public void Load(long[] values)
        {
            if (values.Length != Head + (Voices * Each)) throw new ArgumentException("not a state of the mda DX10", nameof(values));
            Position = values[0];
            e = (int)Math.Clamp(values[1], 0, events.Count);
            active = (int)Math.Clamp(values[2], 0, Voices);
            k = (int)Math.Clamp(values[3], -1, 100);
            lfo0 = BitConverter.Int32BitsToSingle((int)values[4]);
            lfo1 = BitConverter.Int32BitsToSingle((int)values[5]);
            mw = BitConverter.Int32BitsToSingle((int)values[6]);
            quiet = values[7] != 0;
            for (int v = 0; v < Voices; v++)
            {
                int at = Head + (v * Each);
                float F(int i) => BitConverter.Int32BitsToSingle((int)values[at + i]);
                voice[v] = new Voice
                {
                    Env = F(0),
                    Dmod = F(1),
                    Mod0 = F(2),
                    Mod1 = F(3),
                    Menv = F(4),
                    Mlev = F(5),
                    Mdec = F(6),
                    Car = F(7),
                    Dcar = F(8),
                    Cenv = F(9),
                    Catt = F(10),
                    Cdec = F(11),
                    Note = (int)values[at + 12],
                };
            }
        }

        // the end of a host block: voices that have finished are choked, a finished modulator envelope is cleared
        private void EndOfBlock()
        {
            active = Voices;
            for (int v = 0; v < Voices; v++)
            {
                if (voice[v].Env < Silence)
                {
                    voice[v].Env = voice[v].Cenv = 0.0f;
                    active--;
                }

                if (voice[v].Menv < Silence) voice[v].Menv = voice[v].Mlev = 0.0f;
            }
        }

        private void NoteOn(int note, int velocity)
        {
            const float volume = 0.0035f;
            if (velocity > 0)
            {
                float l = 1.0f;
                int vl = 0;
                for (int v = 0; v < Voices; v++)
                {
                    if (voice[v].Env < l) { l = voice[v].Env; vl = v; }   // find quietest voice
                }

                l = (float)DeterministicMath.Exp(0.05776226505f * (note + param[12] + param[12] - 1.0f));
                ref Voice V = ref voice[vl];
                V.Note = note;   // fine tuning
                V.Car = 0.0f;
                V.Dcar = tune * l;   // the pitch bend of the original is 1 here
                if (l > 50.0f) l = 50.0f;   // key tracking
                l *= 64.0f + (velsens * (velocity - 64));   // vel sens
                V.Menv = depth * l;
                V.Mlev = dept2 * l;
                V.Mdec = mdec;
                V.Dmod = ratio * V.Dcar;   // sine oscillator
                V.Mod0 = 0.0f;
                V.Mod1 = (float)DeterministicMath.Sin(V.Dmod);
                V.Dmod = 2.0f * (float)DeterministicMath.Cos(V.Dmod);
                V.Env = (1.5f - param[13]) * volume * (velocity + 10);   // scale volume with richness
                V.Catt = catt;
                V.Cenv = 0.0f;
                V.Cdec = cdec;
            }
            else
            {
                for (int v = 0; v < Voices; v++)
                {
                    if (voice[v].Note != note) continue;
                    voice[v].Cdec = crel;   // release phase
                    voice[v].Env = voice[v].Cenv;
                    voice[v].Catt = 1.0f;
                    voice[v].Mlev = 0.0f;
                    voice[v].Mdec = mrel;
                }
            }
        }
    }
}
