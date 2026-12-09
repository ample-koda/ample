// mda Piano, ported to C# for AMPLE from mdaPiano.cpp / mdaPiano.h / mdaPianoData.h of mda-vst2
// (https://github.com/elk-audio/mda-vst2, plugins/). The sample data in Instruments/MdaPianoWaves.bin is the pianoData table of mdaPianoData.h.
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

using System.Globalization;
using System.Reflection;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda-piano block: the mda Piano of Paul Kellett, sample for sample. Fifteen looped 16-bit waves at 22050 Hz played by a 16.16 fixed-point step with integer linear
/// interpolation, a float envelope per voice, a one-pole muffle filter, a pan by note and a comb stereo simulator after the voice sum, all in single-precision float as in
/// the source's processReplacing. The wave step follows the take's rate (22050 / rate), as the original follows the host rate.
/// exp and pow come from <see cref="DeterministicMath"/> (the same bits on every machine) where the source calls the C library.
/// Not ported: the MIDI controllers of the original (sustain pedal, mod wheel / soft pedal on the muffle, CC 7 volume) and its programs.
/// </summary>
internal sealed class MdaPianoRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "mda-piano";

    private const int Voices = 32;
    private const float Silence = 0.0001f;
    private const int Block = 64;   // voices below the silence level are dropped at the end of every block of this many samples (the host block of the original)

    // root, high, pos, end, loop per key group (mdaPiano.cpp)
    private static readonly int[,] Groups =
    {
        { 36, 37, 0, 36275, 14774 }, { 40, 41, 36278, 83135, 16268 }, { 43, 45, 83137, 146756, 33541 }, { 48, 49, 146758, 204997, 21156 },
        { 52, 53, 204999, 244908, 17191 }, { 55, 57, 244910, 290978, 23286 }, { 60, 61, 290980, 342948, 18002 }, { 64, 65, 342950, 391750, 19746 },
        { 67, 69, 391752, 436915, 22253 }, { 72, 73, 436917, 468807, 8852 }, { 76, 77, 468809, 492772, 9693 }, { 79, 81, 492774, 532293, 10596 },
        { 84, 85, 532295, 560192, 6011 }, { 88, 89, 560194, 574121, 3414 }, { 93, 999, 574123, 586343, 2399 },
    };

    private static readonly Lazy<short[]> Waves = new(() =>
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MdaPianoWaves.bin")!;
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        short[] waves = new short[bytes.Length / 2];
        for (int i = 0; i < waves.Length; i++) waves[i] = (short)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8));
        return waves;
    });

    public string BlockType => Type;

    public string Id => "builtin.mda-piano";

    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (Text("enabled") != "off")
        {
            Knobs knobs = Knobs.Of(Text) with { Nearest = Text("rounding") == "nearest" };
            (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
            float[] l = new float[length], rr = new float[length];
            Render(knobs, [.. notes.Select(n => (n.Start, (long)n.Held, n.Pitch, n.Velocity))], r.SampleRate, l, rr, cancellationToken);
            double gain = DeterministicMath.Exp10(Math.Clamp(Number(Text("gain"), 0), -36, 24) / 20) * 32768;
            for (int i = 0; i < length; i++)
            {
                left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                right[i] = FixedAudio.Clip((int)Math.Round(rr[i] * gain, MidpointRounding.AwayFromZero));
            }
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>The twelve knobs of the original, 0..1 each, read from the block (percent, tune in cents).</summary>
    internal readonly record struct Knobs(float Decay, float Release, float Hardness, float VelocityHardness, float Muffle, float VelocityMuffle, float Sensitivity,
        float Width, float Polyphony, float Tune, float Detune, float Stretch)
    {
        /// <summary>Gets whether a float becomes a whole number by rounding to nearest (even on a tie) instead of the source's truncation.</summary>
        public bool Nearest { get; init; }

        /// <summary>The preset "mda Piano" of the original.</summary>
        public static Knobs Preset { get; } = new(0.5f, 0.5f, 0.5f, 0.5f, 0.803f, 0.251f, 0.376f, 0.5f, 0.33f, 0.5f, 0.246f, 0.5f);

        /// <summary>Reads the knobs of a block.</summary>
        public static Knobs Of(Func<string, string> text)
        {
            float P(string name) => (float)Math.Clamp(Number(text(name), 50) / 100, 0, 1);
            return new(P("decay"), P("release"), P("hardness"), P("velocity-hardness"), P("muffle"), P("velocity-muffle"), P("sensitivity"), P("width"), P("polyphony"),
                (float)(0.5 + (Math.Clamp(Number(text("tune"), 0), -50, 50) / 100)), P("detune"), P("stretch"));
        }
    }

    private static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "cents", "cent", "dB", "%" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal)) { t = t[..^unit.Length].Trim(); break; }
        }

        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
    }

    /// <summary>The natural logarithm of a positive number by Newton's method on <see cref="DeterministicMath.Exp"/>: only exact IEEE operations, so the same bits everywhere.</summary>
    internal static double Ln(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x);
        int exponent = (int)((bits >> 52) & 0x7FF) - 1023;
        double mantissa = BitConverter.Int64BitsToDouble((bits & 0x000FFFFFFFFFFFFFL) | 0x3FF0000000000000L);   // 1 <= mantissa < 2
        double y = (exponent * 0.6931471805599453) + (mantissa - 1);   // within 0.31 of the answer
        for (int i = 0; i < 8; i++) y += (x * DeterministicMath.Exp(-y)) - 1;
        return y;
    }

    private struct Voice
    {
        public int Delta, Frac, Pos, End, Loop, Note;
        public float Env, Dec, F0, F1, Ff, OutL, OutR;
    }

    /// <summary>Renders notes (start and held length in samples, pitch, velocity 1-127) into two float channels, as the original's processReplacing at <paramref name="rate"/>.</summary>
    internal static void Render(Knobs k, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, float[] outL, float[] outR, CancellationToken token = default)
    {
        short[] waves = Waves.Value;
        float fs = rate, iFs = 1.0f / fs;
        int cmax = fs > 64000.0f ? 0xFF : 0x7F;
        // update()
        int ToInt(float x) => k.Nearest ? (int)MathF.Round(x, MidpointRounding.ToEven) : (int)x;
        int size = ToInt((12.0f * k.Hardness) - 6.0f);
        float sizevel = 0.12f * k.VelocityHardness;
        float muffvel = k.VelocityMuffle * k.VelocityMuffle * 5.0f;
        float velsens = 1.0f + k.Sensitivity + k.Sensitivity;
        if (k.Sensitivity < 0.25f) velsens -= 0.75f - (3.0f * k.Sensitivity);
        float fine = k.Tune - 0.5f;
        float random = 0.077f * k.Detune * k.Detune;
        float stretch = 0.000434f * (k.Stretch - 0.5f);
        float cdep = k.Width * k.Width;
        float trim = 1.50f - (0.79f * cdep);
        float width = 0.04f * k.Width;
        if (width > 0.03f) width = 0.03f;
        int poly = 8 + ToInt(24.9f * k.Polyphony);
        const float volume = 0.2f, muff = 160.0f;

        // events in time order; at the same sample a note-off comes before a note-on
        List<(long At, int Note, int Velocity)> events = [];
        foreach ((long start, long held, int pitch, int velocity) in notes)
        {
            if (start >= outL.Length) continue;
            events.Add((Math.Max(0, start), pitch, Math.Clamp(velocity, 1, 127)));
            events.Add((Math.Max(0, start) + Math.Max(1, held), pitch, 0));
        }

        events.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Velocity.CompareTo(b.Velocity));
        Voice[] voice = new Voice[Voices];
        for (int v = 0; v < Voices; v++) { voice[v].Env = 0.0f; voice[v].Dec = 0.99f; }
        float[] comb = new float[256];
        int cpos = 0, active = 0, e = 0;
        for (int frame = 0; frame < outL.Length; frame += Block)
        {
            token.ThrowIfCancellationRequested();
            int blockEnd = Math.Min(outL.Length, frame + Block);
            for (int t = frame; t < blockEnd; t++)
            {
                while (e < events.Count && events[e].At == t) { NoteOn(events[e].Note, events[e].Velocity); e++; }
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
                    V.F0 += V.Ff * (x + V.F1 - V.F0);   // muffle filter
                    V.F1 = x;
                    l += V.OutL * V.F0;
                    r += V.OutR * V.F0;
                    if (!(l > -2.0f) || !(l < 2.0f)) l = 0.0f;
                    if (!(r > -2.0f) || !(r < 2.0f)) r = 0.0f;
                }

                comb[cpos] = l + r;
                cpos = (cpos + 1) & cmax;
                float s = cdep * comb[cpos];   // stereo simulator
                outL[t] = l + s;
                outR[t] = r - s;
            }

            for (int v = 0; v < active; v++)
            {
                if (voice[v].Env < Silence) voice[v] = voice[--active];
            }
        }

        void NoteOn(int note, int velocity)
        {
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
                float l = fine + (random * ((kk % 13) - 6.5f));   // random and fine tune
                if (note > 60) l += stretch * kk;   // stretch
                int s = size;
                if (velocity > 40) s += ToInt(sizevel * (velocity - 40));
                int g = 0;
                while (note > Groups[g, 1] + s) g++;   // key group
                l += note - Groups[g, 0];   // pitch
                l = 22050.0f * iFs * (float)DeterministicMath.Exp(0.05776226505 * l);
                ref Voice V = ref voice[vl];
                V.Delta = ToInt(65536.0f * l);
                V.Frac = 0;
                V.Pos = Groups[g, 2];
                V.End = Groups[g, 3];
                V.Loop = Groups[g, 4];
                V.Env = (0.5f + velsens) * (float)DeterministicMath.Exp(velsens * Ln(0.0078f * velocity));   // velocity: pow(x, velsens)
                l = 50.0f + (k.Muffle * k.Muffle * muff) + (muffvel * (velocity - 64));   // muffle
                if (l < 55.0f + (0.25f * note)) l = 55.0f + (0.25f * note);
                if (l > 210.0f) l = 210.0f;
                V.Ff = l * l * iFs;
                V.F0 = V.F1 = 0.0f;
                V.Note = note;   // note -> pan
                int n = Math.Clamp(note, 12, 108);
                l = volume * trim;
                V.OutR = l + (l * width * (n - 60));
                V.OutL = l + l - V.OutR;
                n = Math.Max(n, 44);   // limit max decay length
                l = 2.0f * k.Decay;
                if (l < 1.0f) l += 0.25f - (0.5f * k.Decay);
                V.Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(-0.6 + (0.033 * n) - l));
            }
            else
            {
                for (int v = 0; v < Voices; v++)
                {
                    // no release on the highest notes
                    if (voice[v].Note == note && note < 94) voice[v].Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(2.0 + (0.017 * note) - (2.0 * k.Release)));
                }
            }
        }
    }
}
