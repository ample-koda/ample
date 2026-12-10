// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/hysteresis_quantizer.h, stmlib/dsp/hysteresis_filter.h, stmlib/dsp/limiter.h, stmlib/dsp/rsqrt.h.
// A modification; not endorsed by the author.
//
// Copyright 2014-2019 Emilie Gillet.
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

namespace Ample.Audio.Mutable.Stmlib;

/// <summary>Quantizes 0..1 to a step 0..steps-1, with hysteresis against jumps near a boundary (the first version of the source).</summary>
internal sealed class HysteresisQuantizer
{
    private int quantizedValue;

    /// <summary>Starts at step 0.</summary>
    public void Init() => quantizedValue = 0;

    /// <summary>Quantizes with a hysteresis of 0.25 step.</summary>
    public int Process(float value, int numSteps) => Process(value, numSteps, 0.25f);

    /// <summary>Quantizes with a hysteresis in steps.</summary>
    public int Process(float value, int numSteps, float hysteresis) => Process(0, value, numSteps, hysteresis);

    /// <summary>Quantizes with a base step added.</summary>
    public int Process(int baseStep, float value, int numSteps, float hysteresis)
    {
        value *= numSteps - 1;
        value += baseStep;
        float feedback = value > quantizedValue ? -hysteresis : hysteresis;
        int q = (int)(value + feedback + 0.5f);
        q = StmDsp.Constrain(q, 0, numSteps - 1);
        quantizedValue = q;
        return q;
    }
}

/// <summary>Quantizes 0..1 to a step, with hysteresis (the second version of the source, which the newer modules use).</summary>
internal sealed class HysteresisQuantizer2
{
    private int numSteps;
    private float hysteresis;
    private float scale;
    private float offset;

    /// <summary>Gets the number of steps.</summary>
    public int NumSteps => numSteps;

    /// <summary>Gets the last step.</summary>
    public int QuantizedValue { get; private set; }

    /// <summary>Sets the steps and the hysteresis; symmetric puts the first and last step at 0 and 1.</summary>
    public void Init(int steps, float newHysteresis, bool symmetric)
    {
        numSteps = steps;
        hysteresis = newHysteresis;
        scale = symmetric ? steps - 1 : steps;
        offset = symmetric ? 0.0f : -0.5f;
        QuantizedValue = 0;
    }

    /// <summary>Quantizes a value.</summary>
    public int Process(float value) => Process(0, value);

    /// <summary>Quantizes a value with a base step added.</summary>
    public int Process(int baseStep, float value)
    {
        value *= scale;
        value += offset;
        value += baseStep;
        float sign = value > QuantizedValue ? -1.0f : +1.0f;
        int q = (int)(value + (sign * hysteresis) + 0.5f);
        q = StmDsp.Constrain(q, 0, numSteps - 1);
        QuantizedValue = q;
        return q;
    }
}

/// <summary>Follows a value only when it moves more than a threshold away.</summary>
internal sealed class HysteresisFilter
{
    private float threshold;

    /// <summary>Gets the value.</summary>
    public float Value { get; private set; }

    /// <summary>Starts at 0 with a threshold.</summary>
    public void Init(float newThreshold)
    {
        Value = 0.0f;
        threshold = newThreshold;
    }

    /// <summary>Follows a value with the set threshold.</summary>
    public float Process(float value) => Process(value, threshold);

    /// <summary>Follows a value with a threshold.</summary>
    public float Process(float value, float withThreshold)
    {
        if (withThreshold == 0.0f)
        {
            Value = value;
        }
        else
        {
            float error = value - Value;
            if (error > withThreshold) Value = value - withThreshold;
            else if (error < -withThreshold) Value = value + withThreshold;
        }

        return Value;
    }
}

/// <summary>A peak limiter: a fast-attack slow-release peak follower and a gain of 1 / peak above 1, then 0.8.</summary>
internal sealed class Limiter
{
    private float peak;

    /// <summary>Starts with a peak of 0.5.</summary>
    public void Init() => peak = 0.5f;

    /// <summary>Limits a buffer in place after a pre-gain.</summary>
    public void Process(float preGain, Span<float> inOut)
    {
        for (int i = 0; i < inOut.Length; i++)
        {
            float s = inOut[i] * preGain;
            StmDsp.Slope(ref peak, MathF.Abs(s), 0.05f, 0.00002f);
            float gain = peak <= 1.0f ? 1.0f : 1.0f / peak;
            inOut[i] = s * gain * 0.8f;
        }
    }
}

/// <summary>Fast reciprocal square roots by the bit trick.</summary>
internal static class Rsqrt
{
    /// <summary>One Newton step from the magic constant 0x5f3759df.</summary>
    public static float FastRsqrtCarmack(float x)
    {
        const float threehalfs = 1.5f;
        uint i = BitConverter.SingleToUInt32Bits(x);
        i = 0x5f3759df - (i >> 1);
        float y = BitConverter.UInt32BitsToSingle(i);
        float x2 = x * 0.5f;
        y *= threehalfs - (x2 * y * y);
        return y;
    }

    /// <summary>Three Newton steps from the magic constant 0x5F3997BB; 1000 for 0 and below.</summary>
    public static float FastRsqrtAccurate(float fp0)
    {
        const float min = 1.0e-38f;
        const float onePointFive = 1.5f;
        uint q = BitConverter.SingleToUInt32Bits(fp0);
        float fp2 = BitConverter.UInt32BitsToSingle(0x5F3997BB - ((q >> 1) & 0x3FFFFFFF));
        float fp1 = (onePointFive * fp0) - fp0;
        float fp3 = fp2 * fp2;
        if (fp0 < min) return fp0 > 0 ? fp2 : 1000.0f;
        fp3 = onePointFive - (fp1 * fp3);
        fp2 *= fp3;
        fp3 = fp2 * fp2;
        fp3 = onePointFive - (fp1 * fp3);
        fp2 *= fp3;
        fp3 = fp2 * fp2;
        fp3 = onePointFive - (fp1 * fp3);
        return fp2 * fp3;
    }
}
