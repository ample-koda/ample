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
        string Text(string name) => TextOf(r, name);
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (Text("enabled") != "off")
        {
            Knobs knobs = Knobs.Of(Text) with { Nearest = Text("rounding") == "nearest" };
            (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
            float[] l = new float[length], rr = new float[length];
            Render(knobs, [.. notes.Select(n => (n.Start, (long)n.Held, n.Pitch, n.Velocity))], r.SampleRate, l, rr, cancellationToken);
            double gain = OutputGain(Text);
            if (FloatTake.Makes("mda-piano", false, r.FloatMode)) return ValueTask.FromResult(InstrumentFloat.Out(l, rr, gain, r.SampleRate));
            for (int i = 0; i < length; i++)
            {
                left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                right[i] = FixedAudio.Clip((int)Math.Round(rr[i] * gain, MidpointRounding.AwayFromZero));
            }
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>A parameter of the block as Build reads it: the block's last value, else the template default.</summary>
    internal static string TextOf(RenderRequest r, string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
        ? v
        : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;

    /// <summary>The factor from the float output to 16-bit samples: the gain in dB (-36 to 24) times 32768.</summary>
    internal static double OutputGain(Func<string, string> text) => DeterministicMath.Exp10(Math.Clamp(Number(text("gain"), 0), -36, 24) / 20) * 32768;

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

    internal static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "cents", "cent", "dB", "%" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal)) { t = t[..^unit.Length].Trim(); break; }
        }

        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;   // "NaN" is no number here (security finding 255)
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

    /// <summary>Renders notes (start and held length in samples, pitch, velocity 1-127) into two float channels, as the original's processReplacing at <paramref name="rate"/>.</summary>
    internal static void Render(Knobs k, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, float[] outL, float[] outR, CancellationToken token = default)
    {
        MdaPianoEngine engine = new(k, notes, rate, outL.Length);
        for (int t = 0; t < outL.Length; t++)
        {
            if (t % Block == 0) token.ThrowIfCancellationRequested();
            (outL[t], outR[t]) = engine.Next();
        }
    }

    /// <summary>The wave data and the key groups, for <see cref="MdaPianoEngine"/>.</summary>
    internal static short[] WaveData => Waves.Value;

    /// <summary>The key group table: root, high, pos, end, loop.</summary>
    internal static int Group(int g, int column) => Groups[g, column];

    /// <summary>The voices, the silence level and the block of the original.</summary>
    internal const int VoiceCount = Voices, BlockFrames = Block;

    /// <summary>The level below which a voice is dropped at the end of a block.</summary>
    internal const float SilenceLevel = Silence;
}
