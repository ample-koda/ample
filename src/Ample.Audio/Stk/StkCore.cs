// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Stk.h, Noise, SineWave, Envelope, OneZero, OnePole, BiQuad, Filter::phaseDelay, Delay, DelayL, DelayA.
// A modification; see THIRD-PARTY-NOTICES.md.
//
// The Synthesis ToolKit in C++ (STK)
// Copyright (c) 1995-2023 Perry R. Cook and Gary P. Scavone
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
// (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
// subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
//
// Any person wishing to distribute modifications to the Software is asked to send the modifications to the original developer so that
// they can be incorporated into the canonical version. This is, however, not a binding provision of this license.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
// MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
// ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
// THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using Ample.Audio.Engine;

namespace Ample.Audio.Stk;

/// <summary>The constants of Stk.h (PI is the truncated value of the source) and the functions of the C library, made deterministic.</summary>
internal static class StkMath
{
    /// <summary>PI as Stk.h writes it.</summary>
    public const double Pi = 3.14159265358979;

    /// <summary>2 PI as Stk.h computes it.</summary>
    public const double TwoPi = 2 * Pi;

    /// <summary>1 / 128: a MIDI control value to 0..1.</summary>
    public const double OneOver128 = 0.0078125;

    /// <summary>The cosine (EngineMath: the same bits on every machine).</summary>
    public static double Cos(double x) => EngineMath.Cos(x);

    /// <summary>The sine.</summary>
    public static double Sin(double x) => EngineMath.Sin(x);

    /// <summary>The natural logarithm.</summary>
    public static double Log(double x) => EngineMath.Log(x);

    /// <summary>a to the power b.</summary>
    public static double Pow(double a, double b) => EngineMath.Pow(a, b);

    /// <summary>atan2 with only + - * / and the square root (exact IEEE operations): the same bits on every machine.</summary>
    public static double Atan2(double y, double x)
    {
        if (x == 0 && y == 0) return 0;
        double ay = Math.Abs(y), ax = Math.Abs(x);
        bool swap = ay > ax;
        double a = Atan(swap ? ax / ay : ay / ax);   // 0..1
        if (swap) a = (Math.PI / 2) - a;
        if (x < 0) a = Math.PI - a;
        return y < 0 ? -a : a;
    }

    // atan of 0..1: two halvings of the angle (t / (1 + sqrt(1 + t^2))) and the series up to t^23
    private static double Atan(double t)
    {
        for (int i = 0; i < 2; i++) t /= 1 + Math.Sqrt(1 + (t * t));
        double t2 = t * t, sum = 0;
        for (int k = 23; k >= 1; k -= 2) sum = (1.0 / k) - (t2 * sum);
        return 4 * t * sum;
    }
}

/// <summary>
/// rand() of the C library on Windows (the generator STK's Noise and Shakers call): state * 214013 + 2531011, bits 16..30, RAND_MAX 32767.
/// STK keeps one global state; here one generator is shared by the voices of one render, seeded by the render.
/// </summary>
internal sealed class StkRandom
{
    /// <summary>RAND_MAX of that library.</summary>
    public const int RandMax = 32767;

    private uint state;

    /// <summary>Makes a generator as srand(<paramref name="seed"/>).</summary>
    public StkRandom(uint seed) => state = seed;

    /// <summary>srand(<paramref name="seed"/>).</summary>
    public void Seed(uint seed) => state = seed;

    /// <summary>The next value, 0..32767.</summary>
    public int Next()
    {
        state = unchecked((state * 214013u) + 2531011u);
        return (int)((state >> 16) & 0x7FFF);
    }

    /// <summary>Noise::tick: 2 rand() / (RAND_MAX + 1) - 1.</summary>
    public double Noise() => (2.0 * Next() / (RandMax + 1.0)) - 1.0;
}

/// <summary>Envelope: a line to a target at a rate per sample.</summary>
internal sealed class StkEnvelope
{
    public double Value { get; private set; }

    public double Target { get; private set; }

    public double Rate { get; set; } = 0.001;

    public int State { get; private set; }

    public void SetTarget(double target)
    {
        Target = target;
        if (Value != Target) State = 1;
    }

    public void SetValue(double value)
    {
        State = 0;
        Target = value;
        Value = value;
    }

    public double Tick()
    {
        if (State != 0)
        {
            if (Target > Value)
            {
                Value += Rate;
                if (Value >= Target)
                {
                    Value = Target;
                    State = 0;
                }
            }
            else
            {
                Value -= Rate;
                if (Value <= Target)
                {
                    Value = Target;
                    State = 0;
                }
            }
        }

        return Value;
    }
}

/// <summary>SineWave: a 2048-point table read with linear interpolation.</summary>
internal sealed class StkSineWave
{
    public const int TableSize = 2048;

    private static readonly double[] Table = MakeTable();
    private readonly int sampleRate;
    private double time;
    private double rate = 1.0;

    public StkSineWave(int sampleRate) => this.sampleRate = sampleRate;

    public void SetFrequency(double frequency) => rate = TableSize * frequency / sampleRate;

    public double Tick()
    {
        while (time < 0.0) time += TableSize;
        while (time >= TableSize) time -= TableSize;
        uint index = (uint)time;
        double alpha = time - index;
        double tmp = Table[index];
        tmp += alpha * (Table[index + 1] - tmp);
        time += rate;
        return tmp;
    }

    private static double[] MakeTable()
    {
        double[] t = new double[TableSize + 1];
        double temp = 1.0 / TableSize;
        for (int i = 0; i <= TableSize; i++) t[i] = StkMath.Sin(StkMath.TwoPi * i * temp);
        return t;
    }
}

/// <summary>OneZero: y = b0 x + b1 x[-1] (the gain of the source is 1 and not changed here).</summary>
internal sealed class StkOneZero
{
    private double b0, b1, x1;

    public StkOneZero(double zero = -1.0) => SetZero(zero);

    public void SetZero(double zero)
    {
        b0 = zero > 0.0 ? 1.0 / (1.0 + zero) : 1.0 / (1.0 - zero);
        b1 = -zero * b0;
    }

    public void Clear() => x1 = 0;

    public double Tick(double input)
    {
        double y = (b1 * x1) + (b0 * input);
        x1 = input;
        return y;
    }

    /// <summary>Filter::phaseDelay: the delay in samples at a frequency (the feedback part of a one-zero is empty).</summary>
    public double PhaseDelay(double frequency, int sampleRate)
    {
        double omegaT = 2 * StkMath.Pi * frequency / sampleRate;
        double real = 0.0, imag = 0.0;
        real += b0 * StkMath.Cos(0 * omegaT);
        imag -= b0 * StkMath.Sin(0 * omegaT);
        real += b1 * StkMath.Cos(1 * omegaT);
        imag -= b1 * StkMath.Sin(1 * omegaT);
        double phase = StkMath.Atan2(imag, real);
        phase -= StkMath.Atan2(0.0, 0.0);
        phase = -phase % (2 * StkMath.Pi);   // fmod
        return phase / omegaT;
    }
}

/// <summary>OnePole: y = b0 x - a1 y[-1].</summary>
internal sealed class StkOnePole
{
    private double b0, a1, y1;

    public void SetCoefficients(double b0, double a1)
    {
        this.b0 = b0;
        this.a1 = a1;
    }

    public double Tick(double input)
    {
        double y = (b0 * input) - (a1 * y1);
        y1 = y;
        return y;
    }
}

/// <summary>BiQuad: the direct form I of the source.</summary>
internal sealed class StkBiQuad
{
    private double x1, x2, y1, y2;

    public double B0 { get; set; } = 1.0;

    public double B1 { get; set; }

    public double B2 { get; set; }

    public double A1 { get; set; }

    public double A2 { get; set; }

    public double Tick(double input)
    {
        double y = (B0 * input) + (B1 * x1) + (B2 * x2);
        y -= (A2 * y2) + (A1 * y1);
        x2 = x1;
        x1 = input;
        y2 = y1;
        y1 = y;
        return y;
    }
}

/// <summary>Delay: a whole-sample delay line.</summary>
internal sealed class StkDelay
{
    private double[] inputs;
    private int inPoint, outPoint;

    public StkDelay(int delay = 0, int maxDelay = 4095)
    {
        inputs = new double[maxDelay + 1];
        SetDelay(delay);
    }

    public double Last { get; private set; }

    public void SetMaximumDelay(int delay)
    {
        if (delay < inputs.Length) return;
        Array.Resize(ref inputs, delay + 1);
    }

    public void SetDelay(int delay) => outPoint = inPoint >= delay ? inPoint - delay : inputs.Length + inPoint - delay;

    public double NextOut() => inputs[outPoint];

    public double Tick(double input)
    {
        inputs[inPoint++] = input;
        if (inPoint == inputs.Length) inPoint = 0;
        Last = inputs[outPoint++];
        if (outPoint == inputs.Length) outPoint = 0;
        return Last;
    }
}

/// <summary>DelayL: a delay line read with linear interpolation.</summary>
internal sealed class StkDelayL
{
    private double[] inputs;
    private long inPoint, outPoint;
    private double alpha, omAlpha, nextOutput;
    private bool doNextOut = true;

    public StkDelayL(double delay = 0.0, int maxDelay = 4095)
    {
        inputs = new double[maxDelay + 1];
        SetDelay(delay);
    }

    public double Last { get; private set; }

    public void SetMaximumDelay(int delay)
    {
        if (delay < inputs.Length) return;
        Array.Resize(ref inputs, delay + 1);
    }

    /// <summary>Filter::clear: the buffer and the last output (the pending read stays, as in the source).</summary>
    public void Clear()
    {
        Array.Clear(inputs);
        Last = 0;
    }


    public void SetDelay(double delay)
    {
        double outPointer = inPoint - delay;
        while (outPointer < 0) outPointer += inputs.Length;
        outPoint = (long)outPointer;
        alpha = outPointer - outPoint;
        omAlpha = 1.0 - alpha;
        if (outPoint == inputs.Length) outPoint = 0;
        doNextOut = true;
    }

    public double NextOut()
    {
        if (doNextOut)
        {
            nextOutput = inputs[outPoint] * omAlpha;
            nextOutput += outPoint + 1 < inputs.Length ? inputs[outPoint + 1] * alpha : inputs[0] * alpha;
            doNextOut = false;
        }

        return nextOutput;
    }

    public double Tick(double input)
    {
        inputs[inPoint++] = input;
        if (inPoint == inputs.Length) inPoint = 0;
        Last = NextOut();
        doNextOut = true;
        if (++outPoint == inputs.Length) outPoint = 0;
        return Last;
    }
}

/// <summary>DelayA: a delay line with an allpass for the fraction.</summary>
internal sealed class StkDelayA
{
    private double[] inputs;
    private long inPoint, outPoint;
    private double alpha, coeff, apInput, nextOutput;
    private bool doNextOut = true;

    public StkDelayA(double delay = 0.5, int maxDelay = 4095)
    {
        inputs = new double[maxDelay + 1];
        SetDelay(delay);
    }

    public double Last { get; private set; }

    public void SetMaximumDelay(int delay)
    {
        if (delay < inputs.Length) return;
        Array.Resize(ref inputs, delay + 1);
    }

    public void Clear()
    {
        Array.Clear(inputs);
        Last = 0;
        apInput = 0;
    }

    public void SetDelay(double delay)
    {
        long length = inputs.Length;
        double outPointer = inPoint - delay + 1.0;
        while (outPointer < 0) outPointer += length;
        outPoint = (long)outPointer;
        if (outPoint == length) outPoint = 0;
        alpha = 1.0 + outPoint - outPointer;
        if (alpha < 0.5)
        {
            outPoint += 1;
            if (outPoint >= length) outPoint -= length;
            alpha += 1.0;
        }

        coeff = (1.0 - alpha) / (1.0 + alpha);
    }

    public double NextOut()
    {
        if (doNextOut)
        {
            nextOutput = -coeff * Last;
            nextOutput += apInput + (coeff * inputs[outPoint]);
            doNextOut = false;
        }

        return nextOutput;
    }

    public double Tick(double input)
    {
        inputs[inPoint++] = input;
        if (inPoint == inputs.Length) inPoint = 0;
        Last = NextOut();
        doNextOut = true;
        apInput = inputs[outPoint++];
        if (outPoint == inputs.Length) outPoint = 0;
        return Last;
    }
}

/// <summary>A table an STK class reads and never writes (a recorded wave, a burst made once): not part of a twin's state.</summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class StkTableAttribute : Ample.Audio.Streaming.NotStateAttribute
{
}
