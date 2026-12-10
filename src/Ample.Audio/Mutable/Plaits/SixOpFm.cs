// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/fm/algorithms.h, plaits/dsp/fm/algorithms.cc, plaits/dsp/fm/dx_units.h, plaits/dsp/fm/dx_units.cc,
// plaits/dsp/fm/envelope.h, plaits/dsp/fm/lfo.h, plaits/dsp/fm/operator.h, plaits/dsp/fm/patch.h, plaits/dsp/fm/voice.h.
// A modification; not endorsed by the author.
//
// Copyright 2021 Emilie Gillet.
//
// Author: Emilie Gillet (emilie.o.gillet@gmail.com)
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// See http://creativecommons.org/licenses/MIT/ for more information.
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Plaits;

/// <summary>A six-operator patch in the 128-byte packed bank format.</summary>
internal sealed class FmPatch
{
    /// <summary>The size of a packed patch.</summary>
    public const int SyxSize = 128;

    /// <summary>The operators, last (op 6) first.</summary>
    public readonly FmOperatorPatch[] Op = [new(), new(), new(), new(), new(), new()];

    /// <summary>The pitch envelope rates.</summary>
    public readonly byte[] PitchRate = new byte[4];

    /// <summary>The pitch envelope levels.</summary>
    public readonly byte[] PitchLevel = new byte[4];

    /// <summary>The algorithm (0-31).</summary>
    public int Algorithm;

    /// <summary>The feedback (0-7).</summary>
    public int Feedback;

    /// <summary>Whether a note resets the operator phases.</summary>
    public bool ResetPhase;

    /// <summary>The LFO settings.</summary>
    public int LfoRate, LfoDelay, LfoPitchModDepth, LfoAmpModDepth, LfoWaveform, LfoPitchModSensitivity;

    /// <summary>Whether a note resets the LFO phase.</summary>
    public bool LfoResetPhase;

    /// <summary>The transposition.</summary>
    public int Transpose;

    /// <summary>Unpacks a patch from a bank.</summary>
    public void Unpack(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < 6; i++)
        {
            FmOperatorPatch o = Op[i];
            ReadOnlySpan<byte> d = data.Slice(i * 17, 17);
            for (int j = 0; j < 4; j++)
            {
                o.Rate[j] = (byte)Math.Min(d[j] & 0x7f, 99);
                o.Level[j] = (byte)Math.Min(d[4 + j] & 0x7f, 99);
            }

            o.BreakPoint = Math.Min(d[8] & 0x7f, 99);
            o.LeftDepth = Math.Min(d[9] & 0x7f, 99);
            o.RightDepth = Math.Min(d[10] & 0x7f, 99);
            o.LeftCurve = d[11] & 0x3;
            o.RightCurve = (d[11] >> 2) & 0x3;
            o.RateScaling = d[12] & 0x7;
            o.AmpModSensitivity = d[13] & 0x3;
            o.VelocitySensitivity = (d[13] >> 2) & 0x7;
            o.OutputLevel = Math.Min(d[14] & 0x7f, 99);
            o.Mode = d[15] & 0x1;
            o.Coarse = (d[15] >> 1) & 0x1f;
            o.Fine = Math.Min(d[16] & 0x7f, 99);
            o.Detune = Math.Min((d[12] >> 3) & 0xf, 14);
        }

        for (int j = 0; j < 4; j++)
        {
            PitchRate[j] = (byte)Math.Min(data[102 + j] & 0x7f, 99);
            PitchLevel[j] = (byte)Math.Min(data[106 + j] & 0x7f, 99);
        }

        Algorithm = data[110] & 0x1f;
        Feedback = data[111] & 0x7;
        ResetPhase = ((data[111] >> 3) & 0x1) != 0;
        LfoRate = Math.Min(data[112] & 0x7f, 99);
        LfoDelay = Math.Min(data[113] & 0x7f, 99);
        LfoPitchModDepth = Math.Min(data[114] & 0x7f, 99);
        LfoAmpModDepth = Math.Min(data[115] & 0x7f, 99);
        LfoResetPhase = (data[116] & 0x1) != 0;
        LfoWaveform = Math.Min((data[116] >> 1) & 0x7, 5);
        LfoPitchModSensitivity = data[116] >> 4;
        Transpose = Math.Min(data[117] & 0x7f, 48);
    }
}

/// <summary>The settings of one operator of a <see cref="FmPatch"/>.</summary>
internal sealed class FmOperatorPatch
{
    /// <summary>The envelope rates.</summary>
    public readonly byte[] Rate = new byte[4];

    /// <summary>The envelope levels.</summary>
    public readonly byte[] Level = new byte[4];

    /// <summary>Keyboard scaling.</summary>
    public int BreakPoint, LeftDepth, RightDepth, LeftCurve, RightCurve;

    /// <summary>Sensitivities, level and frequency.</summary>
    public int RateScaling, AmpModSensitivity, VelocitySensitivity, OutputLevel, Mode, Coarse, Fine, Detune;
}

/// <summary>The unit conversions of the six-operator synth.</summary>
internal static class DxUnits
{
    private const float MinLfoFrequency = 0.005865f;

    private static readonly float[] Coarse =
    [
        -12.000000f, 0.000000f, 12.000000f, 19.019550f, 24.000000f, 27.863137f, 31.019550f, 33.688259f, 36.000000f, 38.039100f, 39.863137f,
        41.513180f, 43.019550f, 44.405276f, 45.688259f, 46.882687f, 48.000000f, 49.049554f, 50.039100f, 50.975130f, 51.863137f, 52.707809f,
        53.513180f, 54.282743f, 55.019550f, 55.726274f, 56.405276f, 57.058650f, 57.688259f, 58.295772f, 58.882687f, 59.450356f,
    ];

    private static readonly float[] AmpModSensitivityTable = [0.0f, 0.2588f, 0.4274f, 1.0f];

    private static readonly float[] PitchModSensitivityTable = [0.0f, 0.0781250f, 0.1562500f, 0.2578125f, 0.4296875f, 0.7187500f, 1.1953125f, 2.0f];

    private static readonly float[] CubeRoot =
    [
        0.0f, 0.39685062976f, 0.50000000000f, 0.57235744065f, 0.62996081605f, 0.67860466725f, 0.72112502092f, 0.75914745216f, 0.79370070937f,
        0.82548197054f, 0.85498810729f, 0.88258719406f, 0.90856038354f, 0.93312785379f, 0.95646563396f, 0.97871693135f, 1.0f,
    ];

    /// <summary>2^x by setting the exponent bits (first order).</summary>
    public static float Pow2Fast1(float x) => BitConverter.Int32BitsToSingle((int)((1 << 23) * (127.0f + x)));

    /// <summary>2^x with a second order polynomial for the fraction.</summary>
    public static float Pow2Fast2(float x)
    {
        int xi = (int)x;
        if (x < 0.0f) --xi;
        x -= xi;
        float f = 1.0f + (x * (0.6565f + (x * 0.3435f)));
        return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(f) + (xi << 23));
    }

    /// <summary>The level of an operator on the internal scale.</summary>
    public static int OperatorLevel(int level)
    {
        int tlc = level;
        if (level < 20) tlc = tlc < 15 ? (tlc * (36 - tlc)) >> 3 : 27 + tlc;
        else tlc += 28;
        return tlc;
    }

    /// <summary>A pitch envelope level in octaves.</summary>
    public static float PitchEnvelopeLevel(int level)
    {
        float l = (level - 50.0f) / 32.0f;
        float tail = MathF.Max(MathF.Abs(l + 0.02f) - 1.0f, 0.0f);
        return l * (1.0f + (tail * tail * 5.3056f));
    }

    /// <summary>The increment of an operator envelope stage.</summary>
    public static float OperatorEnvelopeIncrement(int rate)
    {
        int rateScaled = (rate * 41) >> 6;
        int mantissa = 4 + (rateScaled & 3);
        int exponent = 2 + (rateScaled >> 2);
        return (float)(mantissa << exponent) / (1 << 24);
    }

    /// <summary>The increment of a pitch envelope stage.</summary>
    public static float PitchEnvelopeIncrement(int rate)
    {
        float r = rate * 0.01f;
        return (1.0f + (192.0f * r * ((r * r * r * r) + 0.3333f))) / (21.3f * 44100.0f);
    }

    /// <summary>The LFO frequency in Hz.</summary>
    public static float LfoFrequency(int rate)
    {
        int rateScaled = rate == 0 ? 1 : (rate * 165) >> 6;
        rateScaled *= rateScaled < 160 ? 11 : 11 + ((rateScaled - 160) >> 4);
        return rateScaled * MinLfoFrequency;
    }

    /// <summary>The two LFO delay increments in Hz.</summary>
    public static void LfoDelay(int delay, float[] increments)
    {
        if (delay == 0)
        {
            increments[0] = increments[1] = 100000.0f;
        }
        else
        {
            int d = 99 - delay;
            d = (16 + (d & 15)) << (1 + (d >> 4));
            increments[0] = d * MinLfoFrequency;
            increments[1] = Math.Max(0x80, d & 0xff80) * MinLfoFrequency;
        }
    }

    /// <summary>The velocity on the level scale.</summary>
    public static float NormalizeVelocity(float velocity)
    {
        float cubeRoot = StmDsp.Interpolate(CubeRoot, velocity, 16.0f);
        return 16.0f * (cubeRoot - 0.918f);
    }

    /// <summary>The envelope rate factor of a note.</summary>
    public static float RateScaling(float note, int rateScaling) => Pow2Fast1(rateScaling * ((note * 0.33333f) - 7.0f) * 0.03125f);

    /// <summary>The amplitude modulation sensitivity.</summary>
    public static float AmpModSensitivity(int value) => AmpModSensitivityTable[value];

    /// <summary>The pitch modulation sensitivity.</summary>
    public static float PitchModSensitivity(int value) => PitchModSensitivityTable[value];

    /// <summary>The level offset from keyboard scaling.</summary>
    public static float KeyboardScaling(float note, FmOperatorPatch op)
    {
        float x = note - op.BreakPoint - 15.0f;
        int curve = x > 0.0f ? op.RightCurve : op.LeftCurve;
        float t = MathF.Abs(x);
        if (curve is 1 or 2)
        {
            t = MathF.Min(t * 0.010467f, 1.0f);
            t = t * t * t;
            t *= 96.0f;
        }

        if (curve < 2) t = -t;
        float depth = x > 0.0f ? op.RightDepth : op.LeftDepth;
        return t * depth * 0.02677f;
    }

    /// <summary>The frequency ratio of an operator (fixed frequency in Hz when the mode is 1).</summary>
    public static float FrequencyRatio(FmOperatorPatch op)
    {
        float detune = op.Mode == 0 && op.Fine != 0 ? 1.0f + (0.01f * op.Fine) : 1.0f;
        float b = op.Mode == 0 ? Coarse[op.Coarse] : (((op.Coarse & 3) * 100) + op.Fine) * 0.39864f;
        b += (op.Detune - 7.0f) * 0.015f;
        return Units.SemitonesToRatioSafe(b) * detune;
    }
}

/// <summary>A four-stage envelope with times to reach levels, and a fast evaluation at a given sample for scrubbing.</summary>
internal class FmEnvelope(bool reshapeAscendingSegments)
{
    /// <summary>The number of stages.</summary>
    protected const int NumStages = 4;

    private const float PreviousLevel = -100.0f;

    /// <summary>The stage increments.</summary>
    protected readonly float[] increment = new float[NumStages];

    /// <summary>The stage levels.</summary>
    protected readonly float[] level = new float[NumStages];

    private int stage;
    private float phase, start;

    /// <summary>The time scale.</summary>
    protected float Scale { get; private set; }

    /// <summary>Sets the time scale and default stages.</summary>
    public void Init(float scale)
    {
        Scale = scale;
        stage = NumStages - 1;
        phase = 1.0f;
        start = 0.0f;
        for (int i = 0; i < NumStages; i++)
        {
            increment[i] = 0.001f;
            level[i] = 1.0f / (1 << i);
        }

        level[NumStages - 1] = 0.0f;
    }

    /// <summary>The value at a time, with the gate held for <paramref name="gateDuration"/> samples.</summary>
    public float RenderAtSample(float t, float gateDuration)
    {
        if (t > gateDuration)
        {
            float p = (t - gateDuration) * increment[NumStages - 1];
            return p >= 1.0f ? level[NumStages - 1] : Value(NumStages - 1, p, RenderAtSample(gateDuration, gateDuration));
        }

        int s = 0;
        for (; s < NumStages - 1; ++s)
        {
            float stageDuration = 1.0f / increment[s];
            if (t < stageDuration) break;
            t -= stageDuration;
        }

        if (s == NumStages - 1)
        {
            t -= gateDuration;
            if (t <= 0.0f) return level[NumStages - 2];
            if (t * increment[NumStages - 1] > 1.0f) return level[NumStages - 1];
        }

        return Value(s, t * increment[s], PreviousLevel);
    }

    /// <summary>Steps the envelope.</summary>
    public float Render(bool gate, float rate, float adScale, float releaseScale)
    {
        if (gate)
        {
            if (stage == NumStages - 1)
            {
                start = Value();
                stage = 0;
                phase = 0.0f;
            }
        }
        else if (stage != NumStages - 1)
        {
            start = Value();
            stage = NumStages - 1;
            phase = 0.0f;
        }

        phase += increment[stage] * rate * (stage == NumStages - 1 ? releaseScale : adScale);
        if (phase >= 1.0f)
        {
            if (stage >= NumStages - 2)
            {
                phase = 1.0f;
            }
            else
            {
                phase = 0.0f;
                ++stage;
            }

            start = PreviousLevel;
        }

        return Value();
    }

    private float Value() => Value(stage, phase, start);

    private float Value(int s, float p, float startLevel)
    {
        float from = startLevel == PreviousLevel ? level[(s - 1 + NumStages) % NumStages] : startLevel;
        float to = level[s];
        if (reshapeAscendingSegments && from < to)
        {
            from = MathF.Max(6.7f, from);
            to = MathF.Max(6.7f, to);
            p *= (2.5f - p) * 0.666667f;
        }

        return (p * (to - from)) + from;
    }
}

/// <summary>The envelope of an operator level.</summary>
internal sealed class FmOperatorEnvelope() : FmEnvelope(true)
{
    /// <summary>Sets the stages from the patch.</summary>
    public void Set(byte[] rate, byte[] lvl, int globalLevel)
    {
        for (int i = 0; i < NumStages; i++)
        {
            int levelScaled = DxUnits.OperatorLevel(lvl[i]);
            levelScaled = (levelScaled & ~1) + globalLevel - 133;
            level[i] = 0.125f * (levelScaled < 1 ? 0.5f : levelScaled);
        }

        for (int i = 0; i < NumStages; i++)
        {
            float inc = DxUnits.OperatorEnvelopeIncrement(rate[i]);
            float from = level[(i - 1 + NumStages) % NumStages];
            float to = level[i];
            if (from == to)
            {
                inc *= 0.6f;
                if (i == 0 && lvl[i] == 0) inc *= 20.0f;
            }
            else if (from < to)
            {
                from = MathF.Max(6.7f, from);
                to = MathF.Max(6.7f, to);
                if (from == to) inc = 1.0f;
                else inc *= 7.2f / (to - from);
            }
            else
            {
                inc *= 1.0f / (from - to);
            }

            increment[i] = inc * Scale;
        }
    }
}

/// <summary>The pitch envelope.</summary>
internal sealed class FmPitchEnvelope() : FmEnvelope(false)
{
    /// <summary>Sets the stages from the patch.</summary>
    public void Set(byte[] rate, byte[] lvl)
    {
        for (int i = 0; i < NumStages; i++) level[i] = DxUnits.PitchEnvelopeLevel(lvl[i]);
        for (int i = 0; i < NumStages; i++)
        {
            float from = level[(i - 1 + NumStages) % NumStages];
            float to = level[i];
            float inc = DxUnits.PitchEnvelopeIncrement(rate[i]);
            if (from != to) inc *= 1.0f / MathF.Abs(from - to);
            else if (i != NumStages - 1) inc = 0.2f;
            increment[i] = inc * Scale;
        }
    }
}

/// <summary>The LFO of a six-operator patch, with delay and six waveforms.</summary>
internal sealed class FmLfo
{
    private readonly float[] delayIncrement = new float[2];
    private float phase, frequency, delayPhase, value, randomValue, oneHz, ampModDepth, pitchModDepth;
    private int waveform, phaseIntegral;
    private bool resetPhase;

    /// <summary>The pitch modulation.</summary>
    public float PitchMod => (value - 0.5f) * DelayRamp * pitchModDepth;

    /// <summary>The amplitude modulation.</summary>
    public float AmpMod => (1.0f - value) * DelayRamp * ampModDepth;

    private float DelayRamp => delayPhase < 0.5f ? 0.0f : (delayPhase - 0.5f) * 2.0f;

    /// <summary>Clears the state.</summary>
    public void Init(float sampleRate)
    {
        phase = 0.0f;
        frequency = 0.1f;
        delayPhase = 0.0f;
        delayIncrement[0] = delayIncrement[1] = 0.1f;
        randomValue = value = 0.0f;
        oneHz = 1.0f / sampleRate;
        ampModDepth = 0.0f;
        pitchModDepth = 0.0f;
        waveform = 0;
        resetPhase = false;
        phaseIntegral = 0;
    }

    /// <summary>Takes the settings of a patch.</summary>
    public void Set(FmPatch patch)
    {
        frequency = DxUnits.LfoFrequency(patch.LfoRate) * oneHz;
        DxUnits.LfoDelay(patch.LfoDelay, delayIncrement);
        delayIncrement[0] *= oneHz;
        delayIncrement[1] *= oneHz;
        waveform = patch.LfoWaveform;
        resetPhase = patch.LfoResetPhase;
        ampModDepth = patch.LfoAmpModDepth * 0.01f;
        pitchModDepth = patch.LfoPitchModDepth * 0.01f * DxUnits.PitchModSensitivity(patch.LfoPitchModSensitivity);
    }

    /// <summary>Restarts the delay (and the phase when the patch asks).</summary>
    public void Reset()
    {
        if (resetPhase) phase = 0.0f;
        delayPhase = 0.0f;
    }

    /// <summary>Advances by <paramref name="scale"/> samples.</summary>
    public void Step(float scale, StmRandom random)
    {
        phase += scale * frequency;
        if (phase >= 1.0f)
        {
            phase -= 1.0f;
            randomValue = random.GetFloat();
        }

        value = Value();
        delayPhase += scale * delayIncrement[delayPhase < 0.5f ? 0 : 1];
        if (delayPhase >= 1.0f) delayPhase = 1.0f;
    }

    /// <summary>Jumps to a sample.</summary>
    public void Scrub(float sample, StmRandom random)
    {
        float p = sample * frequency;
        int pi = (int)p;
        phase = p - pi;
        if (pi != phaseIntegral)
        {
            phaseIntegral = pi;
            randomValue = random.GetFloat();
        }

        value = Value();
        delayPhase = sample * delayIncrement[0];
        if (delayPhase > 0.5f)
        {
            sample -= 0.5f / delayIncrement[0];
            delayPhase = 0.5f + (sample * delayIncrement[1]);
            if (delayPhase >= 1.0f) delayPhase = 1.0f;
        }
    }

    private float Value() => waveform switch
    {
        0 => 2.0f * (phase < 0.5f ? 0.5f - phase : phase - 0.5f),
        1 => 1.0f - phase,
        2 => phase,
        3 => phase < 0.5f ? 0.0f : 1.0f,
        4 => 0.5f + (0.5f * PlaitsDsp.Sine(phase + 0.5f)),
        5 => randomValue,
        _ => 0.0f,
    };
}

/// <summary>The 32 algorithms, compiled into runs of operators rendered together.</summary>
internal sealed class FmAlgorithms
{
    private const int NumOperators = 6;
    private const int DestinationMask = 0x03;
    private const int SourceMask = 0x30;
    private const int SourceFeedback = 0x30;
    private const int AdditiveFlag = 0x04;
    private const int FeedbackSourceFlag = 0x40;

    // from the DX7 algorithms, op 6 first; generated from the source table
    private static readonly byte[][] Opcodes =
    [
        [0x71, 0x11, 0x11, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0x11, 0x14, 0x71, 0x14],
        [0x71, 0x11, 0x14, 0x01, 0x11, 0x14],
        [0x31, 0x11, 0x54, 0x01, 0x11, 0x14],
        [0x71, 0x14, 0x01, 0x14, 0x01, 0x14],
        [0x31, 0x54, 0x01, 0x14, 0x01, 0x14],
        [0x71, 0x11, 0x05, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0x75, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0x05, 0x14, 0x71, 0x14],
        [0x01, 0x05, 0x14, 0x71, 0x11, 0x14],
        [0x71, 0x05, 0x14, 0x01, 0x11, 0x14],
        [0x01, 0x05, 0x05, 0x14, 0x71, 0x14],
        [0x71, 0x05, 0x05, 0x14, 0x01, 0x14],
        [0x71, 0x05, 0x11, 0x14, 0x01, 0x14],
        [0x01, 0x05, 0x11, 0x14, 0x71, 0x14],
        [0x71, 0x11, 0x02, 0x25, 0x05, 0x14],
        [0x01, 0x11, 0x02, 0x25, 0x75, 0x14],
        [0x01, 0x11, 0x11, 0x75, 0x05, 0x14],
        [0x71, 0x14, 0x14, 0x01, 0x11, 0x14],
        [0x01, 0x05, 0x14, 0x71, 0x14, 0x14],
        [0x01, 0x14, 0x14, 0x71, 0x14, 0x14],
        [0x71, 0x14, 0x14, 0x14, 0x01, 0x14],
        [0x71, 0x14, 0x14, 0x01, 0x14, 0x04],
        [0x71, 0x14, 0x14, 0x14, 0x04, 0x04],
        [0x71, 0x14, 0x14, 0x04, 0x04, 0x04],
        [0x71, 0x05, 0x14, 0x01, 0x14, 0x04],
        [0x01, 0x05, 0x14, 0x71, 0x14, 0x04],
        [0x04, 0x71, 0x11, 0x14, 0x01, 0x14],
        [0x71, 0x14, 0x01, 0x14, 0x04, 0x04],
        [0x04, 0x71, 0x11, 0x14, 0x04, 0x04],
        [0x71, 0x14, 0x04, 0x04, 0x04, 0x04],
        [0x74, 0x04, 0x04, 0x04, 0x04, 0x04],
    ];

    // the renderers the source instantiates: (n, modulation source, additive)
    private static readonly (int N, int Source, bool Additive)[] Renderers =
    [
        (1, -2, false), (1, -2, true), (1, -1, false), (1, -1, true), (1, 0, false), (1, 0, true), (3, 2, true), (2, 1, true),
    ];

    private readonly RenderCall[,] calls = new RenderCall[32, NumOperators];

    /// <summary>Compiles all algorithms.</summary>
    public FmAlgorithms()
    {
        for (int i = 0; i < 32; i++) Compile(i);
    }

    /// <summary>A run of operators: count, modulation source, additive, and the buffer indices.</summary>
    internal readonly record struct RenderCall(int N, int Source, bool Additive, int InputIndex, int OutputIndex);

    /// <summary>The run starting at an operator.</summary>
    public RenderCall Call(int algorithm, int op) => calls[algorithm, op];

    /// <summary>Whether an operator modulates another (rather than reaching the output).</summary>
    public static bool IsModulator(int algorithm, int op) => (Opcodes[algorithm][op] & DestinationMask) != 0;

    private void Compile(int algorithm)
    {
        byte[] opcodes = Opcodes[algorithm];
        for (int i = 0; i < NumOperators;)
        {
            int opcode = opcodes[i];
            int n = 1;
            while (i + n < NumOperators)
            {
                int from = opcodes[i + n - 1];
                int to = (opcodes[i + n] & SourceMask) >> 4;
                bool hasAdditive = (from & AdditiveFlag) != 0;
                bool broken = (from & DestinationMask) != to;
                if (hasAdditive || broken)
                {
                    if (to == (opcode & DestinationMask)) n = 1;
                    break;
                }

                ++n;
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                int outOpcode = opcodes[i + n - 1];
                bool additive = (outOpcode & AdditiveFlag) != 0;
                int source = -3;
                if ((opcode & SourceMask) == 0)
                {
                    source = -1;
                }
                else if ((opcode & SourceMask) != SourceFeedback)
                {
                    source = -2;
                }
                else
                {
                    for (int j = 0; j < n; j++)
                    {
                        if ((opcodes[i + j] & FeedbackSourceFlag) != 0) source = j;
                    }
                }

                if (Array.IndexOf(Renderers, (n, source, additive)) >= 0)
                {
                    calls[algorithm, i] = new RenderCall(n, source, additive, (opcode & SourceMask) >> 4, outOpcode & DestinationMask);
                    break;
                }

                n = 1;
            }

            i += n;
        }
    }

    /// <summary>Renders a run of operators (the RenderOperators template of the source).</summary>
    public static void RenderOperators(
        in RenderCall call, uint[] opPhase, float[] opAmplitude, int first, float[] f, float[] a, float[] fbState, int fbAmount, float[] buffer,
        int modulation, int output, int size)
    {
        int n = call.N;
        int source = call.Source;
        float previous0 = 0.0f, previous1 = 0.0f;
        if (source >= 0)
        {
            previous0 = fbState[0];
            previous1 = fbState[1];
        }

        Span<uint> frequency = stackalloc uint[n];
        Span<uint> phase = stackalloc uint[n];
        Span<float> amplitude = stackalloc float[n];
        Span<float> amplitudeIncrement = stackalloc float[n];
        float scale = 1.0f / size;
        for (int i = 0; i < n; i++)
        {
            frequency[i] = (uint)(MathF.Min(f[first + i], 0.5f) * 4294967296.0f);
            phase[i] = opPhase[first + i];
            amplitude[i] = opAmplitude[first + i];
            amplitudeIncrement[i] = (MathF.Min(a[first + i], 4.0f) - amplitude[i]) * scale;
        }

        float fbScale = fbAmount != 0 ? (1 << fbAmount) / 512.0f : 0.0f;
        for (int s = 0; s < size; s++)
        {
            float pm = 0.0f;
            if (source >= 0) pm = (previous0 + previous1) * fbScale;
            else if (source == -2) pm = buffer[modulation + s];
            for (int i = 0; i < n; i++)
            {
                phase[i] += frequency[i];
                pm = PlaitsDsp.SinePM(phase[i], pm) * amplitude[i];
                amplitude[i] += amplitudeIncrement[i];
                if (i == source)
                {
                    previous1 = previous0;
                    previous0 = pm;
                }
            }

            if (call.Additive) buffer[output + s] += pm;
            else buffer[output + s] = pm;
        }

        for (int i = 0; i < n; i++)
        {
            opPhase[first + i] = phase[i];
            opAmplitude[first + i] = amplitude[i];
        }

        if (source >= 0)
        {
            fbState[0] = previous0;
            fbState[1] = previous1;
        }
    }
}

/// <summary>A six-operator voice: envelopes, scaling and the algorithm.</summary>
internal sealed class FmVoice6
{
    private const int NumOperators = 6;
    private readonly uint[] opPhase = new uint[NumOperators];
    private readonly float[] opAmplitude = new float[NumOperators];
    private readonly FmOperatorEnvelope[] operatorEnvelope = [new(), new(), new(), new(), new(), new()];
    private readonly FmPitchEnvelope pitchEnvelope = new();
    private readonly float[] ratios = new float[NumOperators];
    private readonly float[] levelHeadroom = new float[NumOperators];
    private readonly float[] level = new float[NumOperators];
    private readonly float[] feedbackState = new float[2];
    private readonly float[] f = new float[NumOperators];
    private readonly float[] a = new float[NumOperators];
    private readonly int[] buffers = new int[4];
    private FmAlgorithms algorithms = null!;
    private FmPatch? patch;
    private float sampleRate, oneHz, a0, normalizedVelocity, note;
    private bool gate, dirty;

    /// <summary>The voice parameters.</summary>
    internal sealed class Parameters
    {
        /// <summary>Scrub mode: the envelopes are read at <see cref="EnvelopeControl"/>.</summary>
        public bool Sustain;

        /// <summary>The gate.</summary>
        public bool Gate;

        /// <summary>The note, velocity, brightness, envelope control and LFO modulations.</summary>
        public float Note, Velocity, Brightness, EnvelopeControl, PitchMod, AmpMod;
    }

    /// <summary>Clears the state.</summary>
    public void Init(FmAlgorithms algos, float rate)
    {
        algorithms = algos;
        sampleRate = rate;
        oneHz = 1.0f / rate;
        a0 = 55.0f / rate;
        const float nativeSr = 44100.0f;
        float envelopeScale = nativeSr * oneHz;
        for (int i = 0; i < NumOperators; i++)
        {
            opPhase[i] = 0;
            opAmplitude[i] = 0.0f;
            operatorEnvelope[i].Init(envelopeScale);
        }

        pitchEnvelope.Init(envelopeScale);
        feedbackState[0] = feedbackState[1] = 0.0f;
        patch = null;
        gate = false;
        note = 48.0f;
        normalizedVelocity = 10.0f;
        dirty = true;
    }

    /// <summary>Sets the patch; the next render only sets up.</summary>
    public void SetPatch(FmPatch p)
    {
        patch = p;
        dirty = true;
    }

    private bool Setup()
    {
        if (!dirty) return false;
        FmPatch p = patch!;
        pitchEnvelope.Set(p.PitchRate, p.PitchLevel);
        for (int i = 0; i < NumOperators; i++)
        {
            FmOperatorPatch op = p.Op[i];
            int lvl = DxUnits.OperatorLevel(op.OutputLevel);
            operatorEnvelope[i].Set(op.Rate, op.Level, lvl);
            levelHeadroom[i] = 127 - lvl;
            float sign = op.Mode == 0 ? 1.0f : -1.0f;
            ratios[i] = sign * DxUnits.FrequencyRatio(op);
        }

        dirty = false;
        return true;
    }

    /// <summary>Renders <paramref name="size"/> samples into <paramref name="temp"/> (which needs room for three buffers of that size).</summary>
    public void Render(Parameters parameters, float[] temp, int size)
    {
        buffers[0] = 0;
        buffers[1] = size;
        buffers[2] = 2 * size;
        buffers[3] = 2 * size;
        if (Setup()) return;
        FmPatch p = patch!;
        float envelopeRate = size;
        float adScale = DxUnits.Pow2Fast1((0.5f - parameters.EnvelopeControl) * 8.0f);
        float rScale = DxUnits.Pow2Fast1(-MathF.Abs(parameters.EnvelopeControl - 0.3f) * 8.0f);
        float gateDuration = 1.5f * sampleRate;
        float envelopeSample = gateDuration * parameters.EnvelopeControl;
        float pitchEnv = parameters.Sustain
            ? pitchEnvelope.RenderAtSample(envelopeSample, gateDuration)
            : pitchEnvelope.Render(parameters.Gate, envelopeRate, adScale, rScale);
        float pitchMod = pitchEnv + parameters.PitchMod;
        float f0 = a0 * 0.25f * Units.SemitonesToRatioSafe(parameters.Note - 9.0f + (pitchMod * 12.0f));
        bool noteOn = parameters.Gate && !gate;
        gate = parameters.Gate;
        if (noteOn || parameters.Sustain)
        {
            normalizedVelocity = DxUnits.NormalizeVelocity(parameters.Velocity);
            note = parameters.Note;
        }

        if (noteOn && p.ResetPhase) Array.Clear(opPhase);
        for (int i = 0; i < NumOperators; i++)
        {
            FmOperatorPatch op = p.Op[i];
            f[i] = ratios[i] * (ratios[i] < 0.0f ? -oneHz : f0);
            float rateScaling = DxUnits.RateScaling(note, op.RateScaling);
            float lvl = parameters.Sustain
                ? operatorEnvelope[i].RenderAtSample(envelopeSample, gateDuration)
                : operatorEnvelope[i].Render(parameters.Gate, envelopeRate * rateScaling, adScale, rScale);
            float kbScaling = DxUnits.KeyboardScaling(note, op);
            float velocityScaling = normalizedVelocity * op.VelocitySensitivity;
            float brightness = FmAlgorithms.IsModulator(p.Algorithm, i) ? (parameters.Brightness - 0.5f) * 32.0f : 0.0f;
            lvl += 0.125f * MathF.Min(kbScaling + velocityScaling + brightness, levelHeadroom[i]);
            level[i] = lvl;
            float sensitivity = DxUnits.AmpModSensitivity(op.AmpModSensitivity);
            float logLevelMod = (sensitivity * parameters.AmpMod) - 1.0f;
            float levelMod = 1.0f - DxUnits.Pow2Fast2(6.4f * logLevelMod);
            a[i] = DxUnits.Pow2Fast2(-14.0f + (lvl * levelMod));
        }

        for (int i = 0; i < NumOperators;)
        {
            FmAlgorithms.RenderCall call = algorithms.Call(p.Algorithm, i);
            FmAlgorithms.RenderOperators(
                call, opPhase, opAmplitude, i, f, a, feedbackState, p.Feedback, temp, buffers[call.InputIndex], buffers[call.OutputIndex], size);
            i += call.N;
        }
    }
}
