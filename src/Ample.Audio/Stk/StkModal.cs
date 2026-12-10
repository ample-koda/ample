// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Modal, ModalBar, BandedWG, BowTable, VoicForm, SingWave, Modulate, FormSwep, Mesh2D, Resonate, BiQuad, OnePole, FileWvIn (.h and .cpp).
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

/// <summary>BiQuad with an input gain, a resonance (two poles) and a notch (two zeros), as STK's BiQuad and Filter.</summary>
internal sealed class StkReso
{
    private readonly int sampleRate;
    private double b0 = 1.0, b1, b2, a1, a2, in1, in2, out1, out2;

    public StkReso(int sampleRate) => this.sampleRate = sampleRate;

    public double Gain { get; set; } = 1.0;

    public double Last { get; private set; }

    public void SetEqualGainZeroes()
    {
        b0 = 1.0;
        b1 = 0.0;
        b2 = -1.0;
    }

    public void SetResonance(double frequency, double radius, bool normalize = false)
    {
        a2 = radius * radius;
        a1 = -2.0 * radius * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        if (normalize)
        {
            b0 = 0.5 - (0.5 * a2);
            b1 = 0.0;
            b2 = -b0;
        }
        else
        {
            b0 = 1.0;
            b1 = 0.0;
            b2 = 0.0;
        }
    }

    public void SetNotch(double frequency, double radius)
    {
        b0 = 1.0;
        b1 = -2.0 * radius * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        b2 = radius * radius;
        a1 = 0.0;
        a2 = 0.0;
    }

    public void Clear()
    {
        in1 = in2 = out1 = out2 = 0;
        Last = 0;
    }

    public double Tick(double input)
    {
        double in0 = Gain * input;
        double y = (b0 * in0) + (b1 * in1) + (b2 * in2);
        y -= (a2 * out2) + (a1 * out1);
        in2 = in1;
        in1 = in0;
        out2 = out1;
        out1 = y;
        Last = y;
        return y;
    }
}

/// <summary>OnePole with an input gain and setPole (peak gain 1), as STK's OnePole (default pole 0.9).</summary>
internal sealed class StkPole
{
    private double b0 = 0.1, a1 = -0.9, out1;

    public double Gain { get; set; } = 1.0;

    public void SetPole(double pole)
    {
        b0 = pole > 0.0 ? 1.0 - pole : 1.0 + pole;
        a1 = -pole;
    }

    public void Clear() => out1 = 0;

    public double Tick(double input)
    {
        double in0 = Gain * input;
        double y = (b0 * in0) - (a1 * out1);
        out1 = y;
        return y;
    }
}

/// <summary>FileWvIn: a rawwave played once at a rate (linear interpolation when the rate is not whole).</summary>
internal sealed class StkWvIn
{
    [StkTable]
    private readonly double[] data;
    private readonly double fileSize;
    private double time, rate;
    private bool interpolate, finished;

    public StkWvIn(short[] raw, int sampleRate)
    {
        data = StkTable.Of(raw);
        fileSize = raw.Length;
        SetRate(StkTable.FileRate / sampleRate);
        Reset();
    }

    public void SetRate(double r)
    {
        rate = r;
        if (rate < 0 && time == 0.0) time = fileSize - 1.0;
        interpolate = rate % 1.0 != 0.0;
    }

    public void Reset()
    {
        time = 0.0;
        finished = false;
    }

    public double Tick()
    {
        if (finished) return 0.0;
        if (time < 0.0 || time > fileSize - 1.0)
        {
            finished = true;
            return 0.0;
        }

        double last = interpolate ? StkTable.Interpolate(data, time) : data[(long)time];
        time += rate;
        return last;
    }
}

/// <summary>Modal: a strike (a rawwave through a one-pole) into resonant two-pole filters, one per mode.</summary>
internal abstract class StkModal : IStkInstrument
{
    private readonly int sampleRate;
    private readonly StkPole onepole = new();
    private readonly int modes;

    protected StkModal(int sampleRate, int modes)
    {
        this.sampleRate = sampleRate;
        this.modes = modes;
        Ratios = new double[modes];
        Radii = new double[modes];
        Filters = new StkReso[modes];
        for (int i = 0; i < modes; i++)
        {
            Filters[i] = new StkReso(sampleRate);
            Filters[i].SetEqualGainZeroes();
        }

        Vibrato = new StkSineWave(sampleRate);
        Vibrato.SetFrequency(6.0);
    }

    protected StkWvIn Wave { get; set; } = null!;

    protected StkReso[] Filters { get; }

    protected double[] Ratios { get; }

    protected double[] Radii { get; }

    protected double VibratoGain { get; set; }

    protected double MasterGain { get; set; } = 1.0;

    protected double DirectGain { get; set; }

    protected double BaseFrequency { get; set; } = 440.0;

    protected StkEnvelope Envelope { get; } = new();

    protected StkSineWave Vibrato { get; }

    public void SetFrequency(double frequency)
    {
        BaseFrequency = frequency;
        for (int i = 0; i < modes; i++) SetRatioAndRadius(i, Ratios[i], Radii[i]);
    }

    public void SetRatioAndRadius(int index, double ratio, double radius)
    {
        double nyquist = sampleRate / 2.0;
        double temp;
        if (ratio * BaseFrequency < nyquist)
        {
            Ratios[index] = ratio;
        }
        else
        {
            temp = ratio;
            while (temp * BaseFrequency > nyquist) temp *= 0.5;
            Ratios[index] = temp;
        }

        Radii[index] = radius;
        temp = ratio < 0 ? -ratio : ratio * BaseFrequency;
        Filters[index].SetResonance(temp, radius);
    }

    public void SetModeGain(int index, double gain) => Filters[index].Gain = gain;

    public void SetVibratoRate(double rate) => Vibrato.SetFrequency(rate);

    public void Strike(double amplitude)
    {
        Envelope.Rate = 1.0;
        Envelope.SetTarget(amplitude);
        onepole.SetPole(1.0 - amplitude);
        Envelope.Tick();
        Wave.Reset();
        for (int i = 0; i < modes; i++) Filters[i].SetResonance(ModeFrequency(i), Radii[i]);
    }

    public void NoteOn(double frequency, double amplitude)
    {
        Strike(amplitude);
        SetFrequency(frequency);
    }

    public void NoteOff(double amplitude) => Damp(1.0 - (amplitude * 0.03));

    public void Damp(double amplitude)
    {
        for (int i = 0; i < modes; i++) Filters[i].SetResonance(ModeFrequency(i), Radii[i] * amplitude);
    }

    public abstract void ControlChange(int number, double value);

    public double Tick()
    {
        double temp = MasterGain * onepole.Tick(Wave.Tick() * Envelope.Tick());
        double temp2 = 0.0;
        for (int i = 0; i < modes; i++) temp2 += Filters[i].Tick(temp);
        temp2 -= temp2 * DirectGain;
        temp2 += DirectGain * temp;
        if (VibratoGain != 0.0)
        {
            temp = 1.0 + (Vibrato.Tick() * VibratoGain);
            temp2 = temp * temp2;
        }

        return temp2;
    }

    // a negative ratio is a frequency in Hz
    private double ModeFrequency(int i) => Ratios[i] < 0 ? -Ratios[i] : Ratios[i] * BaseFrequency;
}

/// <summary>ModalBar: struck bars on four modes; presets marimba, vibraphone, agogo, wood 1, reso, wood 2, beats, two fixed, clump.</summary>
internal sealed class StkModalBar : StkModal
{
    // per preset: ratios, radii and gains of the four modes; stick hardness, strike position, direct gain
    private static readonly double[][][] Presets =
    [
        [[1.0, 3.99, 10.65, -2443], [0.9996, 0.9994, 0.9994, 0.999], [0.04, 0.01, 0.01, 0.008], [0.429688, 0.445312, 0.093750]],
        [[1.0, 2.01, 3.9, 14.37], [0.99995, 0.99991, 0.99992, 0.9999], [0.025, 0.015, 0.015, 0.015], [0.390625, 0.570312, 0.078125]],
        [[1.0, 4.08, 6.669, -3725.0], [0.999, 0.999, 0.999, 0.999], [0.06, 0.05, 0.03, 0.02], [0.609375, 0.359375, 0.140625]],
        [[1.0, 2.777, 7.378, 15.377], [0.996, 0.994, 0.994, 0.99], [0.04, 0.01, 0.01, 0.008], [0.460938, 0.375000, 0.046875]],
        [[1.0, 2.777, 7.378, 15.377], [0.99996, 0.99994, 0.99994, 0.9999], [0.02, 0.005, 0.005, 0.004], [0.453125, 0.250000, 0.101562]],
        [[1.0, 1.777, 2.378, 3.377], [0.996, 0.994, 0.994, 0.99], [0.04, 0.01, 0.01, 0.008], [0.312500, 0.445312, 0.109375]],
        [[1.0, 1.004, 1.013, 2.377], [0.9999, 0.9999, 0.9999, 0.999], [0.02, 0.005, 0.005, 0.004], [0.398438, 0.296875, 0.070312]],
        [[1.0, 4.0, -1320.0, -3960.0], [0.9996, 0.999, 0.9994, 0.999], [0.04, 0.01, 0.01, 0.008], [0.453125, 0.453125, 0.070312]],
        [[1.0, 1.217, 1.475, 1.729], [0.999, 0.999, 0.999, 0.999], [0.03, 0.03, 0.03, 0.03], [0.390625, 0.570312, 0.078125]],
    ];

    public StkModalBar(int sampleRate)
        : base(sampleRate, 4)
    {
        Wave = new StkWvIn(StkRawTables.Marmstk1, sampleRate);
        Wave.SetRate(0.5 * 22050.0 / sampleRate);
        SetPreset(0);
    }

    public void SetStickHardness(double hardness)
    {
        Wave.SetRate(0.25 * StkMath.Pow(4.0, hardness));
        MasterGain = 0.1 + (1.8 * hardness);
    }

    public void SetStrikePosition(double position)
    {
        double temp2 = position * StkMath.Pi;
        double temp = StkMath.Sin(temp2);
        SetModeGain(0, 0.12 * temp);
        temp = StkMath.Sin(0.05 + (3.9 * temp2));
        SetModeGain(1, -0.03 * temp);
        temp = StkMath.Sin(-0.05 + (11 * temp2));
        SetModeGain(2, 0.11 * temp);
    }

    public void SetPreset(int preset)
    {
        int temp = preset % 9;
        double[][] p = Presets[temp];
        for (int i = 0; i < 4; i++)
        {
            SetRatioAndRadius(i, p[0][i], p[1][i]);
            SetModeGain(i, p[2][i]);
        }

        SetStickHardness(p[3][0]);
        SetStrikePosition(p[3][1]);
        DirectGain = p[3][2];
        VibratoGain = temp == 1 ? 0.2 : 0.0;
    }

    public override void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        if (number == 2) SetStickHardness(v);
        else if (number == 4) SetStrikePosition(v);
        else if (number == 16) SetPreset((int)value);
        else if (number == 8) DirectGain = v;
        else if (number == 1) VibratoGain = v * 0.3;
        else if (number == 11) Vibrato.SetFrequency(v * 12.0);
        else if (number == 128) Envelope.SetTarget(v);
    }
}

/// <summary>BandedWG: banded waveguides (uniform bar, tuned bar, glass harmonica, Tibetan bowl), plucked or bowed.</summary>
internal sealed class StkBandedWG : IStkInstrument
{
    private const int MaxModes = 20;
    private const int MaxDelay = 4095;
    private readonly int sampleRate;
    private readonly StkAdsr adsr;
    private readonly StkReso[] bandpass = new StkReso[MaxModes];
    private readonly StkDelayL[] delay = new StkDelayL[MaxModes];
    private readonly double[] delays = new double[MaxModes];
    private readonly double[] modes = new double[MaxModes];
    private readonly double[] gains = new double[MaxModes];
    private readonly double[] basegains = new double[MaxModes];
    private readonly double[] excitation = new double[MaxModes];
    private bool doPluck = true, trackVelocity;
    private int nModes, presetModes;
    private double bowSlope = 3.0;
    // velocityInput starts at 0 (STK leaves it unset; it is read when control 11 is not 0)
    private double maxVelocity, frequency = 220.0, baseGain = 0.999, integrationConstant, velocityInput, bowVelocity, bowTarget, bowPosition;

    public StkBandedWG(int sampleRate)
    {
        this.sampleRate = sampleRate;
        adsr = new StkAdsr(sampleRate);
        for (int i = 0; i < MaxModes; i++)
        {
            bandpass[i] = new StkReso(sampleRate);
            delay[i] = new StkDelayL();
        }

        adsr.SetAllTimes(0.02, 0.005, 0.9, 0.01);
        SetPreset(0);
        baseGain = 0.999;
    }

    public void SetPreset(int preset)
    {
        switch (preset)
        {
            case 1:
                Modes([1.0, 4.0198391420, 10.7184986595, 18.0697050938], 0.999);
                break;
            case 2:
                Modes([1.0, 2.32, 4.25, 6.63, 9.38], 0.999);   // STK has a longer base gain here commented out
                break;
            case 3:
                presetModes = 12;
                double[] m = [0.996108344, 1.0038916562, 2.979178, 2.99329767, 5.704452, 5.704452, 8.9982, 9.01549726, 12.83303, 12.807382, 17.2808219, 21.97602739726];
                double[] g = [0.999925960128219, 0.999925960128219, 0.999982774366897, 0.999982774366897, 1.0, 1.0, 1.0, 1.0, 0.999965497558225, 0.999965497558225,
                    0.9999999999999999999965497558225, 0.999999999999999965497558225];
                double[] e = [11.900357 / 10.0, 11.900357 / 10.0, 10.914886 / 10.0, 10.914886 / 10.0, 42.995041 / 10.0, 42.995041 / 10.0, 40.063034 / 10.0, 40.063034 / 10.0,
                    7.063034 / 10.0, 7.063034 / 10.0, 57.063034 / 10.0, 57.063034 / 10.0];
                for (int i = 0; i < 12; i++)
                {
                    modes[i] = m[i];
                    basegains[i] = g[i];
                    excitation[i] = e[i];
                }

                break;
            default:
                Modes([1.0, 2.756, 5.404, 8.933], 0.9);
                break;
        }

        nModes = presetModes;
        SetFrequency(frequency);
    }

    public void SetFrequency(double f)
    {
        if (f > 1568.0) f = 1568.0;
        double baseLength = sampleRate / f;
        for (int i = 0; i < presetModes; i++)
        {
            double length = (int)(baseLength / modes[i]);
            if (length > 2.0)
            {
                if (length + 1 <= MaxDelay + 1)
                {
                    delay[i].SetDelay(length);
                    delays[i] = length;
                }

                gains[i] = basegains[i];
            }
            else
            {
                nModes = i;
                break;
            }

            double radius = 1.0 - (StkMath.Pi * 32 / sampleRate);
            if (radius < 0.0) radius = 0.0;
            bandpass[i].SetResonance(f * modes[i], radius, true);
            delay[i].Clear();
            bandpass[i].Clear();
        }
    }

    public void StartBowing(double amplitude, double rate)
    {
        adsr.SetAttackRate(rate);
        adsr.KeyOn();
        maxVelocity = 0.03 + (0.1 * amplitude);
    }

    public void StopBowing(double rate)
    {
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void Pluck(double amplitude)
    {
        double minLength = delays[nModes - 1];
        for (int i = 0; i < nModes; i++)
        {
            for (int j = 0; j < (int)(delays[i] / minLength); j++) delay[i].Tick(excitation[i] * amplitude / nModes);
        }
    }

    public void NoteOn(double f, double amplitude)
    {
        SetFrequency(f);
        if (doPluck) Pluck(amplitude);
        else StartBowing(amplitude, amplitude * 0.001);
    }

    public void NoteOff(double amplitude)
    {
        if (!doPluck) StopBowing((1.0 - amplitude) * 0.005);
    }

    public double Tick()
    {
        double input = 0.0;
        if (!doPluck)
        {
            velocityInput = integrationConstant == 0.0 ? 0.0 : integrationConstant * velocityInput;
            for (int k = 0; k < nModes; k++) velocityInput += baseGain * delay[k].Last;
            if (trackVelocity)
            {
                bowVelocity *= 0.9995;
                bowVelocity += bowTarget;
                bowTarget *= 0.995;
            }
            else
            {
                bowVelocity = adsr.Tick() * maxVelocity;
            }

            input = bowVelocity - velocityInput;
            input *= Bow(input);
            input /= nModes;
        }

        double data = 0.0;
        for (int k = 0; k < nModes; k++)
        {
            bandpass[k].Tick(input + (gains[k] * delay[k].Last));
            delay[k].Tick(bandpass[k].Last);
            data += bandpass[k].Last;
        }

        return data * 4;
    }

    public void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        switch (number)
        {
            case 2:
                doPluck = v == 0.0;
                if (!doPluck) bowSlope = 10.0 - (9.0 * v);
                break;
            case 4:
                trackVelocity = true;
                bowTarget += 0.005 * (v - bowPosition);
                bowPosition = v;
                break;
            case 128:
                trackVelocity = false;
                maxVelocity = 0.13 * v;
                adsr.SetTarget(v);
                break;
            case 1:
                baseGain = 0.8999999999999999 + (0.1 * v);
                for (int i = 0; i < nModes; i++) gains[i] = basegains[i] * baseGain;
                break;
            case 11:
                integrationConstant = v;
                break;
            case 64:
                doPluck = value < 65;
                break;
            case 65:
                trackVelocity = value >= 65;
                break;
            case 16:
                SetPreset((int)value);
                break;
        }
    }

    private void Modes(double[] ratios, double decay)
    {
        presetModes = ratios.Length;
        for (int i = 0; i < presetModes; i++)
        {
            modes[i] = ratios[i];
            basegains[i] = StkMath.Pow(decay, i + 1);
            excitation[i] = 1.0;
        }
    }

    // BowTable: (|input x slope| + 0.75)^-4, between 0.01 and 0.98 (offset 0)
    private double Bow(double input)
    {
        double sample = input * bowSlope;
        double last = Math.Abs(sample) + 0.75;
        last = StkMath.Pow(last, -4.0);
        if (last < 0.01) last = 0.01;
        if (last > 0.98) last = 0.98;
        return last;
    }
}

/// <summary>FormSwep: a two-pole formant filter that sweeps to a target frequency, radius and gain.</summary>
internal sealed class StkFormSwep
{
    private readonly int sampleRate;
    private double frequency, radius, gain = 1.0;
    private double startFrequency, startRadius, startGain, targetFrequency, targetRadius, targetGain = 1.0;
    private double deltaFrequency, deltaRadius, deltaGain, sweepState, sweepRate = 0.002;
    private bool dirty;
    private double b0, b1, b2, a1, a2, in1, in2, out1, out2;

    public StkFormSwep(int sampleRate) => this.sampleRate = sampleRate;

    public void SetSweepRate(double rate) => sweepRate = rate;

    public void Clear() => in1 = in2 = out1 = out2 = 0;

    public void SetResonance(double f, double r)
    {
        radius = r;
        frequency = f;
        a2 = r * r;
        a1 = -2.0 * r * StkMath.Cos(StkMath.TwoPi * f / sampleRate);
        b0 = 0.5 - (0.5 * a2);
        b1 = 0.0;
        b2 = -b0;
    }

    public void SetTargets(double f, double r, double g)
    {
        dirty = true;
        startFrequency = frequency;
        startRadius = radius;
        startGain = gain;
        targetFrequency = f;
        targetRadius = r;
        targetGain = g;
        deltaFrequency = f - frequency;
        deltaRadius = r - radius;
        deltaGain = g - gain;
        sweepState = 0.0;
    }

    public double Tick(double input)
    {
        if (dirty)
        {
            sweepState += sweepRate;
            if (sweepState >= 1.0)
            {
                sweepState = 1.0;
                dirty = false;
                radius = targetRadius;
                frequency = targetFrequency;
                gain = targetGain;
            }
            else
            {
                radius = startRadius + (deltaRadius * sweepState);
                frequency = startFrequency + (deltaFrequency * sweepState);
                gain = startGain + (deltaGain * sweepState);
            }

            SetResonance(frequency, radius);
        }

        double in0 = gain * input;
        double y = (b0 * in0) + (b1 * in1) + (b2 * in2);
        y -= (a2 * out2) + (a1 * out1);
        in2 = in1;
        in1 = in0;
        out2 = out1;
        out1 = y;
        return y;
    }
}

/// <summary>Modulate: a vibrato plus a random wobble (a noise value held for 330 samples at 22050 Hz, through a one-pole).</summary>
internal sealed class StkModulate
{
    private readonly StkSineWave vibrato;
    private readonly StkPole filter = new();
    private readonly uint noiseRate;
    private StkRandom random;
    private double vibratoGain = 0.04, noiseLast;
    private uint noiseCounter;

    public StkModulate(int sampleRate, StkRandom random)
    {
        this.random = random;
        vibrato = new StkSineWave(sampleRate);
        vibrato.SetFrequency(6.0);
        noiseRate = (uint)(330.0 * sampleRate / 22050.0);
        noiseCounter = noiseRate;
        filter.SetPole(0.999);
        filter.Gain = 0.05;
    }

    /// <summary>Sets the generator of the noise.</summary>
    public void Use(StkRandom r) => random = r;

    public void SetVibratoRate(double rate) => vibrato.SetFrequency(rate);

    public void SetVibratoGain(double gain) => vibratoGain = gain;

    public void SetRandomGain(double gain) => filter.Gain = gain;

    public double Tick()
    {
        double last = vibratoGain * vibrato.Tick();
        if (noiseCounter++ >= noiseRate)
        {
            noiseLast = random.Noise();
            noiseCounter = 0;
        }

        last += filter.Tick(noiseLast);
        return last;
    }
}

/// <summary>SingWave: a looped rawwave (a glottal pulse) with vibrato, a random pitch wobble, a pitch sweep and a gain envelope.</summary>
internal sealed class StkSingWave
{
    /// <summary>The seed STK's Noise has when it is made (srand(time) there; fixed here).</summary>
    public const uint StartSeed = 7;

    private readonly int sampleRate;
    private readonly double fileSize;
    private readonly StkFileLoop wave;
    private readonly StkModulate modulator;
    private readonly StkEnvelope envelope = new();
    private readonly StkEnvelope pitchEnvelope = new();
    private readonly double sweepRate = 0.001;
    private double rate = 1.0;

    /// <summary>Initializes a new instance; the two ticks STK runs while making it draw from a generator seeded with <see cref="StartSeed"/>.</summary>
    public StkSingWave(short[] raw, int sampleRate, StkRandom random)
    {
        this.sampleRate = sampleRate;
        fileSize = raw.Length;
        wave = new StkFileLoop(raw, sampleRate);
        modulator = new StkModulate(sampleRate, new StkRandom(StartSeed));
        modulator.SetVibratoRate(6.0);
        modulator.SetVibratoGain(0.04);
        modulator.SetRandomGain(0.005);
        SetFrequency(75.0);
        pitchEnvelope.Rate = 1.0;
        Tick();
        Tick();
        pitchEnvelope.Rate = sweepRate * rate;
        modulator.Use(random);
    }

    public void SetFrequency(double frequency)
    {
        double temp = rate;
        rate = fileSize * frequency / sampleRate;
        temp -= rate;
        if (temp < 0) temp = -temp;
        pitchEnvelope.SetTarget(rate);
        pitchEnvelope.Rate = sweepRate * temp;
    }

    public void SetVibratoRate(double r) => modulator.SetVibratoRate(r);

    public void SetVibratoGain(double g) => modulator.SetVibratoGain(g);

    public void SetGainRate(double r) => envelope.Rate = r;

    public void SetGainTarget(double t) => envelope.SetTarget(t);

    public void NoteOff() => envelope.SetTarget(0.0);

    public double Tick()
    {
        double newRate = pitchEnvelope.Tick();
        newRate += newRate * modulator.Tick();
        wave.SetRate(newRate);
        double last = wave.Tick();
        last *= envelope.Tick();
        return last;
    }
}

/// <summary>VoicForm: a sung voice, a glottal pulse and noise through four sweeping formant filters (32 phonemes).</summary>
internal sealed class StkVoicForm : IStkInstrument
{
    private readonly StkRandom random;
    private readonly StkSingWave voiced;
    private readonly StkEnvelope noiseEnv = new();
    private readonly StkFormSwep[] filters = new StkFormSwep[4];
    private readonly StkPole onepole = new();
    private readonly StkOneZero onezero = new();

    public StkVoicForm(int sampleRate, StkRandom random)
    {
        this.random = random;
        voiced = new StkSingWave(StkRawTables.Impuls20, sampleRate, random);
        voiced.SetGainRate(0.001);
        voiced.SetGainTarget(0.0);
        for (int i = 0; i < 4; i++)
        {
            filters[i] = new StkFormSwep(sampleRate);
            filters[i].SetSweepRate(0.001);
        }

        onezero.SetZero(-0.9);
        onepole.SetPole(0.9);
        noiseEnv.Rate = 0.001;
        noiseEnv.SetTarget(0.0);
        SetPhoneme("eee");
    }

    public void SetVibratoRate(double rate) => voiced.SetVibratoRate(rate);

    public bool SetPhoneme(string phoneme)
    {
        int i = Array.IndexOf(StkPhonemes.Names, phoneme);
        if (i < 0) return false;
        Targets(i, 1.0);
        return true;
    }

    public void NoteOn(double frequency, double amplitude)
    {
        voiced.SetFrequency(frequency);
        voiced.SetGainTarget(amplitude);
        onepole.SetPole(0.97 - (amplitude * 0.2));
    }

    public void NoteOff(double amplitude)
    {
        voiced.NoteOff();
        noiseEnv.SetTarget(0.0);
    }

    public void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        if (number == 2)
        {
            voiced.SetGainTarget(1.0 - v);
            noiseEnv.SetTarget(0.01 * v);
        }
        else if (number == 4)
        {
            double temp = 0.0;
            uint i = (uint)(int)value;
            if (i < 32)
            {
                temp = 0.9;
            }
            else if (i < 64)
            {
                i -= 32;
                temp = 1.0;
            }
            else if (i < 96)
            {
                i -= 64;
                temp = 1.1;
            }
            else if (i < 128)
            {
                i -= 96;
                temp = 1.2;
            }
            else if (i == 128)
            {
                i = 0;
                temp = 1.4;
            }

            Targets((int)i, temp);
        }
        else if (number == 11)
        {
            voiced.SetVibratoRate(v * 12.0);
        }
        else if (number == 1)
        {
            voiced.SetVibratoGain(v * 0.2);
        }
        else if (number == 128)
        {
            voiced.SetGainTarget(v);
            onepole.SetPole(0.97 - (v * 0.2));
        }
    }

    public double Tick()
    {
        double temp = onepole.Tick(onezero.Tick(voiced.Tick()));
        temp += noiseEnv.Tick() * random.Noise();
        double last = filters[0].Tick(temp);
        last += filters[1].Tick(temp);
        last += filters[2].Tick(temp);
        last += filters[3].Tick(temp);
        return last;
    }

    // the four formants of a phoneme (the foot control scales the frequencies), its voiced and noise gains
    private void Targets(int i, double factor)
    {
        for (int p = 0; p < 4; p++)
        {
            double f = StkPhonemes.FormantFrequency(i, p);
            filters[p].SetTargets(factor * f, StkPhonemes.FormantRadius(i, p), StkMath.Pow(10.0, StkPhonemes.FormantGain(i, p) / 20.0));
        }

        voiced.SetGainTarget(StkPhonemes.VoiceGain(i));
        noiseEnv.SetTarget(StkPhonemes.NoiseGain(i));
    }
}

/// <summary>Mesh2D: a two-dimensional rectilinear waveguide mesh (a drum head or a plate), struck at the input position.</summary>
internal sealed class StkMesh2D : IStkInstrument
{
    private const int NxMax = 12, NyMax = 12;
    private const double VScale = 0.5;
    private readonly StkPole[] filterX = new StkPole[NxMax];
    private readonly StkPole[] filterY = new StkPole[NyMax];
    // the junctions as flat arrays, [x, y] at x * NyMax + y (v keeps the same stride)
    private readonly double[] v = new double[NxMax * NyMax];
    private readonly double[] vxp = new double[NxMax * NyMax], vxm = new double[NxMax * NyMax], vyp = new double[NxMax * NyMax], vym = new double[NxMax * NyMax];
    private readonly double[] vxp1 = new double[NxMax * NyMax], vxm1 = new double[NxMax * NyMax], vyp1 = new double[NxMax * NyMax], vym1 = new double[NxMax * NyMax];
    private int nx, ny, xInput, yInput, counter;

    public StkMesh2D(int nX = 10, int nY = 10)
    {
        SetNX(nX);
        SetNY(nY);
        for (int i = 0; i < NyMax; i++)
        {
            filterY[i] = new StkPole();
            filterY[i].SetPole(0.05);
            filterY[i].Gain = 0.99;
        }

        for (int i = 0; i < NxMax; i++)
        {
            filterX[i] = new StkPole();
            filterX[i].SetPole(0.05);
            filterX[i].Gain = 0.99;
        }
    }

    public void SetNX(int lenX)
    {
        if (lenX is >= 2 and <= NxMax) nx = lenX;
    }

    public void SetNY(int lenY)
    {
        if (lenY is >= 2 and <= NyMax) ny = lenY;
    }

    public void SetDecay(double decay)
    {
        for (int i = 0; i < NyMax; i++) filterY[i].Gain = decay;
        for (int i = 0; i < NxMax; i++) filterX[i].Gain = decay;
    }

    public void SetInputPosition(double xFactor, double yFactor)
    {
        xInput = (ushort)(xFactor * (nx - 1));
        yInput = (ushort)(yFactor * (ny - 1));
    }

    public void NoteOn(double frequency, double amplitude)
    {
        if ((counter & 1) != 0)
        {
            vxp1[(xInput * NyMax) + yInput] += amplitude;
            vyp1[(xInput * NyMax) + yInput] += amplitude;
        }
        else
        {
            vxp[(xInput * NyMax) + yInput] += amplitude;
            vyp[(xInput * NyMax) + yInput] += amplitude;
        }
    }

    public void NoteOff(double amplitude)
    {
    }

    public double Tick()
    {
        double last = (counter & 1) != 0 ? Step(vxp1, vxm1, vyp1, vym1, vxp, vxm, vyp, vym) : Step(vxp, vxm, vyp, vym, vxp1, vxm1, vyp1, vym1);
        counter++;
        return last;
    }

    public void ControlChange(int number, double value)
    {
        double n = value * StkMath.OneOver128;
        if (number == 2) SetNX((ushort)((n * (NxMax - 2)) + 2));
        else if (number == 4) SetNY((ushort)((n * (NyMax - 2)) + 2));
        else if (number == 11) SetDecay(0.9 + (n * 0.1));
        else if (number == 1) SetInputPosition(n, n);
    }

    // tick0 (reads the plain arrays, writes the 1 arrays) and tick1 (the other way round): one step of the mesh
    private double Step(double[] xp, double[] xm, double[] yp, double[] ym, double[] xp1, double[] xm1, double[] yp1, double[] ym1)
    {
        const int S = NyMax;
        for (int x = 0; x < nx - 1; x++)
        {
            for (int y = 0; y < ny - 1; y++) v[(x * S) + y] = (xp[(x * S) + y] + xm[((x + 1) * S) + y] + yp[(x * S) + y] + ym[(x * S) + y + 1]) * VScale;
        }

        for (int x = 0; x < nx - 1; x++)
        {
            for (int y = 0; y < ny - 1; y++)
            {
                int i = (x * S) + y;
                double vxy = v[i];
                xp1[i + S] = vxy - xm[i + S];
                yp1[i + 1] = vxy - ym[i + 1];
                xm1[i] = vxy - xp[i];
                ym1[i] = vxy - yp[i];
            }
        }

        for (int y = 0; y < ny - 1; y++)
        {
            xp1[y] = filterY[y].Tick(xm[y]);
            xm1[((nx - 1) * S) + y] = xp[((nx - 1) * S) + y];
        }

        for (int x = 0; x < nx - 1; x++)
        {
            yp1[x * S] = filterX[x].Tick(ym[x * S]);
            ym1[(x * S) + ny - 1] = yp[(x * S) + ny - 1];
        }

        return xp[((nx - 1) * S) + ny - 2] + yp[((nx - 2) * S) + ny - 1];
    }
}

/// <summary>Resonate: noise through a resonant two-pole filter at the note's frequency, under an ADSR.</summary>
internal sealed class StkResonate : IStkInstrument
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkAdsr adsr;
    private readonly StkReso filter;
    private double poleFrequency = 4000.0, poleRadius = 0.95, zeroFrequency, zeroRadius;

    public StkResonate(int sampleRate, StkRandom random)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        adsr = new StkAdsr(sampleRate);
        filter = new StkReso(sampleRate);
        filter.SetResonance(poleFrequency, poleRadius, true);
    }

    public void NoteOn(double frequency, double amplitude)
    {
        adsr.SetTarget(amplitude);
        adsr.KeyOn();
        SetResonance(frequency, poleRadius);
    }

    public void NoteOff(double amplitude) => adsr.KeyOff();

    public void SetResonance(double frequency, double radius)
    {
        poleFrequency = frequency;
        poleRadius = radius;
        filter.SetResonance(poleFrequency, poleRadius, true);
    }

    public void SetNotch(double frequency, double radius)
    {
        zeroFrequency = frequency;
        zeroRadius = radius;
        filter.SetNotch(zeroFrequency, zeroRadius);
    }

    public void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        if (number == 2) SetResonance(v * sampleRate * 0.5, poleRadius);
        else if (number == 4) SetResonance(poleFrequency, v * 0.9999);
        else if (number == 11) SetNotch(v * sampleRate * 0.5, zeroRadius);
        else if (number == 1) SetNotch(zeroFrequency, v);
        else if (number == 128) adsr.SetTarget(v);
    }

    public double Tick()
    {
        double last = filter.Tick(random.Noise());
        last *= adsr.Tick();
        return last;
    }
}
