// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/filter.h.
// A modification; not endorsed by the author.
//
// Copyright 2014 Emilie Gillet.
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

using Ample.Audio.Engine;

namespace Ample.Audio.Mutable.Stmlib;

/// <summary>The output of a filter.</summary>
internal enum FilterMode
{
    /// <summary>Low pass.</summary>
    LowPass,

    /// <summary>Band pass.</summary>
    BandPass,

    /// <summary>Band pass with unit gain at the centre.</summary>
    BandPassNormalized,

    /// <summary>High pass.</summary>
    HighPass,
}

/// <summary>How tan(pi f) is computed for a filter coefficient.</summary>
internal enum FrequencyApproximation
{
    /// <summary>The tangent itself (f clipped to 0.497).</summary>
    Exact,

    /// <summary>A polynomial of degree 11, fine over the whole audio range.</summary>
    Accurate,

    /// <summary>A polynomial of degree 5, tuned for 16 Hz to 16 kHz at 48 kHz.</summary>
    Fast,

    /// <summary>A polynomial of degree 3, for frequencies below about 8 kHz.</summary>
    Dirty,
}

/// <summary>A DC blocker: y = pole y + x - x[-1].</summary>
internal sealed class DcBlocker
{
    private float pole, x, y;

    /// <summary>Clears the state and sets the pole.</summary>
    public void Init(float newPole)
    {
        x = 0.0f;
        y = 0.0f;
        pole = newPole;
    }

    /// <summary>Filters a buffer in place.</summary>
    public void Process(Span<float> inOut)
    {
        float lx = x, ly = y;
        for (int i = 0; i < inOut.Length; i++)
        {
            float oldX = lx;
            lx = inOut[i];
            inOut[i] = ly = (ly * pole) + lx - oldX;
        }

        x = lx;
        y = ly;
    }
}

/// <summary>A zero-delay-feedback one-pole filter.</summary>
internal sealed class OnePole
{
    // the polynomial coefficients, worked out in double from the float constant times pi powers and then rounded to float, as the C++ const float
    private const float DirtyA = (float)(3.736e-01f * Math.PI * Math.PI * Math.PI);
    private const float FastA = (float)(3.260e-01f * Math.PI * Math.PI * Math.PI);
    private const float FastB = (float)(1.823e-01f * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI);
    private const float AccA = (float)(3.333314036e-01f * Math.PI * Math.PI * Math.PI);
    private const float AccB = (float)(1.333923995e-01f * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI);
    private const float AccC = (float)(5.33740603e-02f * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI);
    private const float AccD = (float)(2.900525e-03f * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI);
    private const float AccE = (float)(9.5168091e-03f * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI * Math.PI
        * Math.PI);

    /// <summary>pi as a float (M_PI_F).</summary>
    public const float PiF = (float)Math.PI;

    private float g, gi, state;

    /// <summary>Sets a low frequency and clears the state.</summary>
    public void Init()
    {
        SetF(FrequencyApproximation.Dirty, 0.01f);
        Reset();
    }

    /// <summary>Clears the state.</summary>
    public void Reset() => state = 0.0f;

    /// <summary>tan(pi f) by the chosen approximation; f is the frequency over the sample rate.</summary>
    public static float Tan(FrequencyApproximation approximation, float f)
    {
        switch (approximation)
        {
            case FrequencyApproximation.Exact:
                f = f < 0.497f ? f : 0.497f;   // clip the coefficient to about 100
                return (float)EngineMath.Tan(PiF * f);
            case FrequencyApproximation.Dirty:
                return f * (PiF + (DirtyA * f * f));
            case FrequencyApproximation.Fast:
                {
                    float f2 = f * f;
                    return f * (PiF + (f2 * (FastA + (FastB * f2))));
                }

            default:
                {
                    float f2 = f * f;
                    return f * (PiF + (f2 * (AccA + (f2 * (AccB + (f2 * (AccC + (f2 * (AccD + (f2 * AccE))))))))));
                }
        }
    }

    /// <summary>Sets the frequency (over the sample rate).</summary>
    public void SetF(FrequencyApproximation approximation, float f)
    {
        g = Tan(approximation, f);
        gi = 1.0f / (1.0f + g);
    }

    /// <summary>Filters one sample (low pass or high pass; the other modes give 0).</summary>
    public float Process(FilterMode mode, float input)
    {
        float lp = ((g * input) + state) * gi;
        state = (g * (input - lp)) + lp;
        return mode switch
        {
            FilterMode.LowPass => lp,
            FilterMode.HighPass => input - lp,
            _ => 0.0f,
        };
    }

    /// <summary>Filters a buffer in place.</summary>
    public void Process(FilterMode mode, Span<float> inOut)
    {
        for (int i = 0; i < inOut.Length; i++) inOut[i] = Process(mode, inOut[i]);
    }
}

/// <summary>A zero-delay-feedback state variable filter (trapezoidal integration).</summary>
internal sealed class Svf
{
    private float g, r, h, state1, state2;

    /// <summary>Gets the frequency coefficient.</summary>
    public float G => g;

    /// <summary>Gets the damping coefficient (1 / resonance).</summary>
    public float R => r;

    /// <summary>Gets the normalisation coefficient.</summary>
    public float H => h;

    /// <summary>Sets a low frequency with a high resonance and clears the state.</summary>
    public void Init()
    {
        SetFQ(FrequencyApproximation.Dirty, 0.01f, 100.0f);
        Reset();
    }

    /// <summary>Clears the state.</summary>
    public void Reset() => state1 = state2 = 0.0f;

    /// <summary>Copies the coefficients of another filter.</summary>
    public void Set(Svf f)
    {
        g = f.g;
        r = f.r;
        h = f.h;
    }

    /// <summary>Sets all three coefficients.</summary>
    public void SetGRH(float newG, float newR, float newH)
    {
        g = newG;
        r = newR;
        h = newH;
    }

    /// <summary>Sets the frequency and damping coefficients; the third follows.</summary>
    public void SetGR(float newG, float newR)
    {
        g = newG;
        r = newR;
        h = 1.0f / (1.0f + (r * g) + (g * g));
    }

    /// <summary>Sets the frequency coefficient and the resonance.</summary>
    public void SetGQ(float newG, float resonance)
    {
        g = newG;
        r = 1.0f / resonance;
        h = 1.0f / (1.0f + (r * g) + (g * g));
    }

    /// <summary>Sets the frequency (over the sample rate) and the resonance.</summary>
    public void SetFQ(FrequencyApproximation approximation, float f, float resonance)
    {
        g = OnePole.Tan(approximation, f);
        r = 1.0f / resonance;
        h = 1.0f / (1.0f + (r * g) + (g * g));
    }

    private float Pick(FilterMode mode, float hp, float bp, float lp) => mode switch
    {
        FilterMode.LowPass => lp,
        FilterMode.BandPass => bp,
        FilterMode.BandPassNormalized => bp * r,
        _ => hp,
    };

    /// <summary>Filters one sample.</summary>
    public float Process(FilterMode mode, float input)
    {
        float hp = (input - (r * state1) - (g * state1) - state2) * h;
        float bp = (g * hp) + state1;
        state1 = (g * hp) + bp;
        float lp = (g * bp) + state2;
        state2 = (g * bp) + lp;
        return Pick(mode, hp, bp, lp);
    }

    /// <summary>Filters one sample and gives two outputs.</summary>
    public void Process(FilterMode mode1, FilterMode mode2, float input, out float out1, out float out2)
    {
        float hp = (input - (r * state1) - (g * state1) - state2) * h;
        float bp = (g * hp) + state1;
        state1 = (g * hp) + bp;
        float lp = (g * bp) + state2;
        state2 = (g * bp) + lp;
        out1 = Pick(mode1, hp, bp, lp);
        out2 = Pick(mode2, hp, bp, lp);
    }

    /// <summary>Filters a buffer.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < output.Length; i++) output[i] = Process(mode, input[i]);
    }

    /// <summary>Filters a buffer and adds the result times a gain to the output.</summary>
    public void ProcessAdd(FilterMode mode, ReadOnlySpan<float> input, Span<float> output, float gain)
    {
        for (int i = 0; i < output.Length; i++) output[i] += gain * Process(mode, input[i]);
    }

    /// <summary>Filters every <paramref name="stride"/>-th sample of a buffer, <paramref name="size"/> samples.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output, int size, int stride)
    {
        for (int i = 0, at = 0; i < size; i++, at += stride) output[at] = Process(mode, input[at]);
    }

    /// <summary>Filters a buffer and adds the result to two outputs with their own gains.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> out1, Span<float> out2, float gain1, float gain2)
    {
        for (int i = 0; i < input.Length; i++)
        {
            float value = Process(mode, input[i]);
            out1[i] += value * gain1;
            out2[i] += value * gain2;
        }
    }

    /// <summary>Morphs low pass (0) to band pass (0.5) to high pass (1).</summary>
    public void ProcessMultimode(ReadOnlySpan<float> input, Span<float> output, float mode)
    {
        float hpGain = mode < 0.5f ? -mode * 2.0f : -2.0f + (mode * 2.0f);
        float lpGain = mode < 0.5f ? 1.0f - (mode * 2.0f) : 0.0f;
        float bpGain = mode < 0.5f ? 0.0f : (mode * 2.0f) - 1.0f;
        for (int i = 0; i < output.Length; i++)
        {
            float hp = (input[i] - (r * state1) - (g * state1) - state2) * h;
            float bp = (g * hp) + state1;
            state1 = (g * hp) + bp;
            float lp = (g * bp) + state2;
            state2 = (g * bp) + lp;
            output[i] = (hpGain * hp) + (bpGain * bp) + (lpGain * lp);
        }
    }

    /// <summary>Morphs low pass (0) through band pass (0.5) to high pass (1), the other way of mixing.</summary>
    public void ProcessMultimodeLpToHp(ReadOnlySpan<float> input, Span<float> output, float mode)
    {
        float hpGain = MathF.Min((-mode * 2.0f) + 1.0f, 0.0f);
        float bpGain = 1.0f - (2.0f * MathF.Abs(mode - 0.5f));
        float lpGain = MathF.Max(1.0f - (mode * 2.0f), 0.0f);
        for (int i = 0; i < output.Length; i++)
        {
            float hp = (input[i] - (r * state1) - (g * state1) - state2) * h;
            float bp = (g * hp) + state1;
            state1 = (g * hp) + bp;
            float lp = (g * bp) + state2;
            state2 = (g * bp) + lp;
            output[i] = (hpGain * hp) + (bpGain * bp) + (lpGain * lp);
        }
    }
}

/// <summary>The naive Chamberlin state variable filter.</summary>
internal sealed class NaiveSvf
{
    private float f, damp, lp, bp;

    /// <summary>Gets the low-pass state.</summary>
    public float Lp => lp;

    /// <summary>Gets the band-pass state.</summary>
    public float Bp => bp;

    /// <summary>Sets a low frequency with a high resonance and clears the state.</summary>
    public void Init()
    {
        SetFQ(FrequencyApproximation.Dirty, 0.01f, 100.0f);
        Reset();
    }

    /// <summary>Clears the state.</summary>
    public void Reset() => lp = bp = 0.0f;

    /// <summary>Sets the frequency (over the sample rate) and the resonance.</summary>
    public void SetFQ(FrequencyApproximation approximation, float frequency, float resonance)
    {
        if (approximation == FrequencyApproximation.Exact)
        {
            frequency = frequency < 0.497f ? frequency : 0.497f;
            f = 2.0f * (float)EngineMath.Sin(OnePole.PiF * frequency);
        }
        else
        {
            frequency = frequency < 0.158f ? frequency : 0.158f;
            f = 2.0f * OnePole.PiF * frequency;
        }

        damp = 1.0f / resonance;
    }

    /// <summary>Filters one sample.</summary>
    public float Process(FilterMode mode, float input)
    {
        float bpNormalized = bp * damp;
        float notch = input - bpNormalized;
        lp += f * bp;
        float hp = notch - lp;
        bp += f * hp;
        return mode switch
        {
            FilterMode.LowPass => lp,
            FilterMode.BandPass => bp,
            FilterMode.BandPassNormalized => bpNormalized,
            _ => hp,
        };
    }

    /// <summary>Filters a buffer.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < output.Length; i++) output[i] = Process(mode, input[i]);
    }

    /// <summary>Splits a buffer into its low-pass and high-pass parts.</summary>
    public void Split(ReadOnlySpan<float> input, Span<float> low, Span<float> high)
    {
        for (int i = 0; i < input.Length; i++)
        {
            float bpNormalized = bp * damp;
            float notch = input[i] - bpNormalized;
            lp += f * bp;
            float hp = notch - lp;
            bp += f * hp;
            low[i] = lp;
            high[i] = hp;
        }
    }

    /// <summary>Filters a buffer and keeps one output sample in <paramref name="decimate"/>.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output, int decimate)
    {
        int n = decimate - 1, o = 0;
        for (int i = 0; i < input.Length; i++)
        {
            float bpNormalized = bp * damp;
            float notch = input[i] - bpNormalized;
            lp += f * bp;
            float hp = notch - lp;
            bp += f * hp;
            ++n;
            if (n == decimate)
            {
                output[o++] = mode switch
                {
                    FilterMode.LowPass => lp,
                    FilterMode.BandPass => bp,
                    FilterMode.BandPassNormalized => bpNormalized,
                    _ => hp,
                };
                n = 0;
            }
        }
    }
}

/// <summary>The modified Chamberlin state variable filter of Duane K. Wise.</summary>
internal sealed class ModifiedSvf
{
    private float f, fq, x, lp, bp;

    /// <summary>Clears the state.</summary>
    public void Init() => Reset();

    /// <summary>Clears the state.</summary>
    public void Reset() => lp = bp = 0.0f;

    /// <summary>Sets the coefficients and clears the previous input.</summary>
    public void SetFFq(float newF, float newFq)
    {
        f = newF;
        fq = newFq;
        x = 0.0f;
    }

    /// <summary>Filters a buffer.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output)
    {
        bool band = mode is FilterMode.BandPass or FilterMode.BandPassNormalized;
        for (int i = 0; i < output.Length; i++)
        {
            lp += f * bp;
            bp += (-fq * bp) - (f * lp) + input[i];
            if (band) bp += x;
            x = input[i];
            output[i] = mode switch
            {
                FilterMode.LowPass => lp * f,
                FilterMode.BandPass => bp * f,
                FilterMode.BandPassNormalized => bp * fq,
                _ => x - (lp * f) - (bp * fq),
            };
        }
    }
}

/// <summary>Two passes of the modified Chamberlin filter with the same coefficients: a Linkwitz-Riley crossover.</summary>
internal sealed class CrossoverSvf
{
    private float f, fq, x1, x2, lp1, bp1, lp2, bp2;

    /// <summary>Clears the state.</summary>
    public void Init() => Reset();

    /// <summary>Clears the state.</summary>
    public void Reset() => lp1 = bp1 = lp2 = bp2 = x1 = x2 = 0.0f;

    /// <summary>Sets the coefficients.</summary>
    public void SetFFq(float newF, float newFq)
    {
        f = newF;
        fq = newFq;
    }

    /// <summary>Filters a buffer.</summary>
    public void Process(FilterMode mode, ReadOnlySpan<float> input, Span<float> output)
    {
        bool band = mode is FilterMode.BandPass or FilterMode.BandPassNormalized;
        for (int i = 0; i < output.Length; i++)
        {
            lp1 += f * bp1;
            bp1 += (-fq * bp1) - (f * lp1) + input[i];
            if (band) bp1 += x1;
            x1 = input[i];
            float y = mode switch
            {
                FilterMode.LowPass => lp1 * f,
                FilterMode.BandPass => bp1 * f,
                FilterMode.BandPassNormalized => bp1 * fq,
                _ => x1 - (lp1 * f) - (bp1 * fq),
            };
            lp2 += f * bp2;
            bp2 += (-fq * bp2) - (f * lp2) + y;
            if (band) bp2 += x2;
            x2 = y;
            output[i] = mode switch
            {
                FilterMode.LowPass => lp2 * f,
                FilterMode.BandPass => bp2 * f,
                FilterMode.BandPassNormalized => bp2 * fq,
                _ => x2 - (lp2 * f) - (bp2 * fq),
            };
        }
    }
}
