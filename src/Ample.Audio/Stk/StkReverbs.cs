// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Effect (isPrime, effect mix), JCRev, PRCRev, NRev (.h and .cpp).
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

namespace Ample.Audio.Stk;

/// <summary>The reverbs of STK: a mono input, a stereo output (<see cref="Tick"/> gives the left, <see cref="Right"/> the right of that sample).</summary>
internal abstract class StkReverb
{
    protected StkReverb(int sampleRate) => SampleRate = sampleRate;

    /// <summary>Gets the right output of the last sample.</summary>
    public double Right { get; protected set; }

    /// <summary>Gets or sets the wet part (0..1); the dry part is 1 - mix.</summary>
    public double Mix { get; set; }

    protected int SampleRate { get; }

    protected double AllpassCoefficient { get; } = 0.7;

    public abstract void SetT60(double t60);

    public abstract double Tick(double input);

    /// <summary>Effect::isPrime.</summary>
    internal static bool IsPrime(uint number)
    {
        if (number == 2) return true;
        if ((number & 1) != 0)
        {
            for (int i = 3; i < (int)Math.Sqrt(number) + 1; i += 2)
            {
                if (number % i == 0) return false;
            }

            return true;
        }

        return false;
    }

    /// <summary>The delay lengths of a reverb at this rate: scaled from <paramref name="baseRate"/>, odd and prime (STK skips this at its own rate, see <paramref name="always"/>).</summary>
    protected int[] Lengths(int[] lengths, double baseRate, bool always)
    {
        double scaler = SampleRate / baseRate;
        if (!always && scaler == 1.0) return lengths;
        for (int i = 0; i < lengths.Length; i++)
        {
            int delay = (int)Math.Floor(scaler * lengths[i]);
            if ((delay & 1) == 0) delay++;
            while (!IsPrime((uint)delay)) delay += 2;
            lengths[i] = delay;
        }

        return lengths;
    }

    protected static StkDelay Line(int length)
    {
        StkDelay d = new();
        d.SetMaximumDelay(length);
        d.SetDelay(length);
        return d;
    }

    // one Schroeder allpass of STK's reverbs: the delay's last output, the new input, the output
    protected double Allpass(StkDelay delay, double input)
    {
        double temp = delay.Last;
        double t = AllpassCoefficient * temp;
        t += input;
        delay.Tick(t);
        return -(AllpassCoefficient * t) + temp;
    }
}

/// <summary>JCRev: John Chowning's reverb, three allpasses into four combs with a one-pole each, two output delays. The left output is scaled by 0.7 as STK returns it.</summary>
internal sealed class StkJCRev : StkReverb
{
    private readonly StkDelay[] allpass = new StkDelay[3];
    private readonly StkDelay[] comb = new StkDelay[4];
    private readonly StkPole[] combFilters = new StkPole[4];
    private readonly double[] combLengths = new double[4];
    private readonly double[] combCoefficient = new double[4];
    private readonly StkDelay outLeft, outRight;

    public StkJCRev(int sampleRate, double t60 = 1.0)
        : base(sampleRate)
    {
        int[] lengths = Lengths([1116, 1356, 1422, 1617, 225, 341, 441, 211, 179], 44100.0, false);
        for (int i = 0; i < 3; i++) allpass[i] = Line(lengths[i + 4]);
        for (int i = 0; i < 4; i++)
        {
            comb[i] = Line(lengths[i]);
            combLengths[i] = lengths[i];
            combFilters[i] = new StkPole();
            combFilters[i].SetPole(0.2);
        }

        SetT60(t60);
        outLeft = Line(lengths[7]);
        outRight = Line(lengths[8]);
        Mix = 0.3;
    }

    public override void SetT60(double t60)
    {
        for (int i = 0; i < 4; i++) combCoefficient[i] = StkMath.Pow(10.0, -3.0 * combLengths[i] / (t60 * SampleRate));
    }

    public override double Tick(double input)
    {
        double temp0 = Allpass(allpass[0], input);
        double temp1 = Allpass(allpass[1], temp0);
        double temp2 = Allpass(allpass[2], temp1);
        double temp3 = temp2 + combFilters[0].Tick(combCoefficient[0] * comb[0].Last);
        double temp4 = temp2 + combFilters[1].Tick(combCoefficient[1] * comb[1].Last);
        double temp5 = temp2 + combFilters[2].Tick(combCoefficient[2] * comb[2].Last);
        double temp6 = temp2 + combFilters[3].Tick(combCoefficient[3] * comb[3].Last);
        comb[0].Tick(temp3);
        comb[1].Tick(temp4);
        comb[2].Tick(temp5);
        comb[3].Tick(temp6);
        double filtout = temp3 + temp4 + temp5 + temp6;
        double left = Mix * outLeft.Tick(filtout);
        double right = Mix * outRight.Tick(filtout);
        double temp = (1.0 - Mix) * input;
        left += temp;
        Right = right + temp;
        return 0.7 * left;
    }
}

/// <summary>PRCRev: Perry Cook's small reverb, two allpasses into two combs, one comb per side.</summary>
internal sealed class StkPRCRev : StkReverb
{
    private readonly StkDelay[] allpass = new StkDelay[2];
    private readonly StkDelay[] comb = new StkDelay[2];
    private readonly double[] combLengths = new double[2];
    private readonly double[] combCoefficient = new double[2];

    public StkPRCRev(int sampleRate, double t60 = 1.0)
        : base(sampleRate)
    {
        int[] lengths = Lengths([341, 613, 1557, 2137], 44100.0, false);
        for (int i = 0; i < 2; i++)
        {
            allpass[i] = Line(lengths[i]);
            comb[i] = Line(lengths[i + 2]);
            combLengths[i] = lengths[i + 2];
        }

        SetT60(t60);
        Mix = 0.5;
    }

    public override void SetT60(double t60)
    {
        combCoefficient[0] = StkMath.Pow(10.0, -3.0 * combLengths[0] / (t60 * SampleRate));
        combCoefficient[1] = StkMath.Pow(10.0, -3.0 * combLengths[1] / (t60 * SampleRate));
    }

    public override double Tick(double input)
    {
        double temp0 = Allpass(allpass[0], input);
        double temp1 = Allpass(allpass[1], temp0);
        double temp2 = temp1 + (combCoefficient[0] * comb[0].Last);
        double temp3 = temp1 + (combCoefficient[1] * comb[1].Last);
        double left = Mix * comb[0].Tick(temp2);
        double right = Mix * comb[1].Tick(temp3);
        double temp = (1.0 - Mix) * input;
        Right = right + temp;
        return left + temp;
    }
}

/// <summary>NRev: six combs in parallel, three allpasses, a one-pole lowpass, then one allpass and one more per side (after Moorer and Schroeder).</summary>
internal sealed class StkNRev : StkReverb
{
    private readonly StkDelay[] allpass = new StkDelay[8];
    private readonly StkDelay[] comb = new StkDelay[6];
    private readonly double[] combLengths = new double[6];
    private readonly double[] combCoefficient = new double[6];
    private double lowpassState;

    public StkNRev(int sampleRate, double t60 = 1.0)
        : base(sampleRate)
    {
        int[] lengths = Lengths([1433, 1601, 1867, 2053, 2251, 2399, 347, 113, 37, 59, 53, 43, 37, 29, 19], 25641.0, true);
        for (int i = 0; i < 6; i++)
        {
            comb[i] = Line(lengths[i]);
            combLengths[i] = lengths[i];
        }

        for (int i = 0; i < 8; i++) allpass[i] = Line(lengths[i + 6]);
        SetT60(t60);
        Mix = 0.3;
    }

    public override void SetT60(double t60)
    {
        for (int i = 0; i < 6; i++) combCoefficient[i] = StkMath.Pow(10.0, -3.0 * combLengths[i] / (t60 * SampleRate));
    }

    public override double Tick(double input)
    {
        double temp0 = 0.0;
        for (int i = 0; i < 6; i++)
        {
            double temp = input + (combCoefficient[i] * comb[i].Last);
            temp0 += comb[i].Tick(temp);
        }

        for (int i = 0; i < 3; i++) temp0 = Allpass(allpass[i], temp0);
        lowpassState = (0.7 * lowpassState) + (0.3 * temp0);
        double temp1 = Allpass(allpass[3], lowpassState);
        double left = Mix * Allpass(allpass[4], temp1);
        double right = Mix * Allpass(allpass[5], temp1);
        double dry = (1.0 - Mix) * input;
        Right = right + dry;
        return left + dry;
    }
}
