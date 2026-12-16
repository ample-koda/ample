// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// FM.h, FM.cpp, TwoZero.h, TwoZero.cpp, FileLoop.h, FileLoop.cpp, FileWvIn.cpp (normalize), FileRead.cpp (16-bit raw),
// Rhodey, Wurley, TubeBell, BeeThree, HevyMetl, PercFlut, FMVoices (.h and .cpp).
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

/// <summary>TwoZero: a two-zero filter with an input gain.</summary>
internal sealed class StkTwoZero
{
    private double b0 = 1.0, b1, b2, in1, in2;

    public double Gain { get; set; } = 1.0;

    public double Last { get; private set; }

    public void SetB2(double b) => b2 = b;

    public void SetNotch(double frequency, double radius, int sampleRate)
    {
        b2 = radius * radius;
        b1 = -2.0 * radius * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        b0 = b1 > 0.0 ? 1.0 / (1.0 + b1 + b2) : 1.0 / (1.0 - b1 + b2);
        b1 *= b0;
        b2 *= b0;
    }

    public void Clear()
    {
        in1 = in2 = 0;
        Last = 0;
    }

    public double Tick(double input)
    {
        double in0 = Gain * input;
        Last = (b2 * in2) + (b1 * in1) + (b0 * in0);
        in2 = in1;
        in1 = in0;
        return Last;
    }
}

/// <summary>A table read as STK's FileLoop and FileWvIn read a 16-bit raw file: scaled by 1/32768, a guard point, normalized to a peak of 1.</summary>
internal static class StkTable
{
    private static readonly Dictionary<short[], double[]> Made = new(ReferenceEqualityComparer.Instance);

    /// <summary>The rate of the rawwaves.</summary>
    public const double FileRate = 22050.0;

    /// <summary>The table of a rawwave with its guard point (shared, read-only).</summary>
    public static double[] Of(short[] raw, bool normalize = true)
    {
        lock (Made)
        {
            if (normalize && Made.TryGetValue(raw, out double[]? done)) return done;
            double gain = 1.0 / 32768.0;
            double[] data = new double[raw.Length + 1];
            for (int i = 0; i < raw.Length; i++) data[i] = raw[i] * gain;
            data[raw.Length] = data[0];
            if (normalize)
            {
                double max = 0.0;
                foreach (double d in data) max = Math.Max(max, Math.Abs(d));
                if (max > 0.0)
                {
                    max = 1.0 / max;
                    max *= 1.0;
                    for (int i = 0; i < data.Length; i++) data[i] *= max;
                }

                Made[raw] = data;
            }

            return data;
        }
    }

    /// <summary>StkFrames::interpolate on one channel.</summary>
    public static double Interpolate(double[] data, double frame)
    {
        long i = (long)frame;
        double alpha = frame - i;
        double output = data[i];
        if (alpha > 0.0) output += alpha * (data[i + 1] - output);
        return output;
    }
}

/// <summary>FileLoop: a rawwave played in a loop at a frequency, with a phase offset (the FM operators).</summary>
internal sealed class StkFileLoop
{
    [StkTable]
    private readonly double[] data;
    private readonly double fileSize;
    private readonly int sampleRate;
    private double time, rate, phaseOffset;
    private bool interpolate;

    public StkFileLoop(short[] raw, int sampleRate)
    {
        data = StkTable.Of(raw);
        fileSize = raw.Length;
        this.sampleRate = sampleRate;
        SetRate(StkTable.FileRate / sampleRate);
    }

    public void SetRate(double r)
    {
        rate = r;
        interpolate = r % 1.0 != 0.0;
    }

    public void SetFrequency(double frequency) => SetRate(fileSize * frequency / sampleRate);

    public void AddPhaseOffset(double angle) => phaseOffset = fileSize * angle;

    public double Tick()
    {
        while (time < 0.0) time += fileSize;
        while (time >= fileSize) time -= fileSize;
        double tyme = time;
        if (phaseOffset != 0.0)
        {
            tyme += phaseOffset;
            while (tyme < 0.0) tyme += fileSize;
            while (tyme >= fileSize) tyme -= fileSize;
        }

        double last = interpolate ? StkTable.Interpolate(data, tyme) : data[(long)tyme];
        time += rate;
        return last;
    }
}

/// <summary>FM: four operators (sinewave, sinewave, sinewave, fwavblnk), their envelopes, a vibrato and a two-zero feedback filter.</summary>
internal abstract class StkFm : IStkInstrument
{
    /// <summary>The gains of the 100 FM levels (0.933033 per step down from 99).</summary>
    protected static readonly double[] FmGains = Gains();

    /// <summary>The 16 sustain levels.</summary>
    protected static readonly double[] FmSusLevels = SusLevels();

    private readonly int sampleRate;

    protected StkFm(int sampleRate)
    {
        this.sampleRate = sampleRate;
        Twozero.SetB2(-1.0);
        Twozero.Gain = 0.0;
        Vibrato = new StkSineWave(sampleRate);
        Vibrato.SetFrequency(6.0);
        for (int j = 0; j < 4; j++)
        {
            Ratios[j] = 1.0;
            OpGains[j] = 1.0;
            Adsr[j] = new StkAdsr(sampleRate);
        }

        for (int i = 0; i < 3; i++) Waves[i] = new StkFileLoop(StkRawTables.Sinewave, sampleRate);
        Waves[3] = new StkFileLoop(StkRawTables.Fwavblnk, sampleRate);
    }

    protected StkAdsr[] Adsr { get; } = new StkAdsr[4];

    protected StkFileLoop[] Waves { get; } = new StkFileLoop[4];

    protected StkSineWave Vibrato { get; }

    protected StkTwoZero Twozero { get; } = new();

    protected double[] Ratios { get; } = new double[4];

    protected double[] OpGains { get; } = new double[4];

    protected double BaseFrequency { get; set; } = 440.0;

    protected double ModDepth { get; set; }

    protected double Control1 { get; set; } = 1.0;

    protected double Control2 { get; set; } = 1.0;

    public virtual void SetFrequency(double frequency)
    {
        BaseFrequency = frequency;
        for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * Ratios[i]);
    }

    public void SetRatio(int waveIndex, double ratio)
    {
        Ratios[waveIndex] = ratio;
        if (ratio > 0.0) Waves[waveIndex].SetFrequency(BaseFrequency * ratio);
        else Waves[waveIndex].SetFrequency(ratio);
    }

    public void SetModulationSpeed(double speed) => Vibrato.SetFrequency(speed);

    public void SetModulationDepth(double depth) => ModDepth = depth;

    public void KeyOn()
    {
        for (int i = 0; i < 4; i++) Adsr[i].KeyOn();
    }

    public void KeyOff()
    {
        for (int i = 0; i < 4; i++) Adsr[i].KeyOff();
    }

    public abstract void NoteOn(double frequency, double amplitude);

    public void NoteOff(double amplitude) => KeyOff();

    public virtual void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        if (number == 2) Control1 = v * 2.0;
        else if (number == 4) Control2 = v * 2.0;
        else if (number == 11) SetModulationSpeed(v * 12.0);
        else if (number == 1) SetModulationDepth(v);
        else if (number == 128)
        {
            Adsr[1].SetTarget(v);
            Adsr[3].SetTarget(v);
        }
    }

    public abstract double Tick();

    /// <summary>Algorithm 5 (Rhodey, Wurley, TubeBell): two modulator-carrier pairs, the second modulator with feedback through the two-zero.</summary>
    protected double Algorithm5Tick()
    {
        double temp = OpGains[1] * Adsr[1].Tick() * Waves[1].Tick();
        temp *= Control1;
        Waves[0].AddPhaseOffset(temp);
        Waves[3].AddPhaseOffset(Twozero.Last);
        temp = OpGains[3] * Adsr[3].Tick() * Waves[3].Tick();
        Twozero.Tick(temp);
        Waves[2].AddPhaseOffset(temp);
        temp = (1.0 - (Control2 * 0.5)) * OpGains[0] * Adsr[0].Tick() * Waves[0].Tick();
        temp += Control2 * 0.5 * OpGains[2] * Adsr[2].Tick() * Waves[2].Tick();
        double temp2 = Vibrato.Tick() * ModDepth;
        temp *= 1.0 + temp2;
        return temp * 0.5;
    }

    /// <summary>The four gains of a note: the amplitude times the FM gains of the levels.</summary>
    protected void SetGains(double amplitude, int g0, int g1, int g2, int g3)
    {
        OpGains[0] = amplitude * FmGains[g0];
        OpGains[1] = amplitude * FmGains[g1];
        OpGains[2] = amplitude * FmGains[g2];
        OpGains[3] = amplitude * FmGains[g3];
    }

    private static double[] Gains()
    {
        double[] g = new double[100];
        double temp = 1.0;
        for (int i = 99; i >= 0; i--)
        {
            g[i] = temp;
            temp *= 0.933033;
        }

        return g;
    }

    private static double[] SusLevels()
    {
        double[] s = new double[16];
        double temp = 1.0;
        for (int i = 15; i >= 0; i--)
        {
            s[i] = temp;
            temp *= 0.707101;
        }

        return s;
    }
}

/// <summary>Rhodey: a Fender Rhodes electric piano (algorithm 5).</summary>
internal sealed class StkRhodey : StkFm
{
    public StkRhodey(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 1.0);
        SetRatio(1, 0.5);
        SetRatio(2, 1.0);
        SetRatio(3, 15.0);
        SetGains(1.0, 99, 90, 99, 67);
        Adsr[0].SetAllTimes(0.001, 1.50, 0.0, 0.04);
        Adsr[1].SetAllTimes(0.001, 1.50, 0.0, 0.04);
        Adsr[2].SetAllTimes(0.001, 1.00, 0.0, 0.04);
        Adsr[3].SetAllTimes(0.001, 0.25, 0.0, 0.04);
        Twozero.Gain = 1.0;
    }

    public override void SetFrequency(double frequency)
    {
        BaseFrequency = frequency * 2.0;
        for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * Ratios[i]);
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetGains(amplitude, 99, 90, 99, 67);
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick() => Algorithm5Tick();
}

/// <summary>Wurley: a Wurlitzer electric piano (algorithm 5, the second pair at fixed frequencies).</summary>
internal sealed class StkWurley : StkFm
{
    public StkWurley(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 1.0);
        SetRatio(1, 4.0);
        SetRatio(2, -510.0);
        SetRatio(3, -510.0);
        SetGains(1.0, 99, 82, 92, 68);
        Adsr[0].SetAllTimes(0.001, 1.50, 0.0, 0.04);
        Adsr[1].SetAllTimes(0.001, 1.50, 0.0, 0.04);
        Adsr[2].SetAllTimes(0.001, 0.25, 0.0, 0.04);
        Adsr[3].SetAllTimes(0.001, 0.15, 0.0, 0.04);
        Twozero.Gain = 2.0;
        Vibrato.SetFrequency(8.0);
    }

    public override void SetFrequency(double frequency)
    {
        BaseFrequency = frequency;
        Waves[0].SetFrequency(BaseFrequency * Ratios[0]);
        Waves[1].SetFrequency(BaseFrequency * Ratios[1]);
        Waves[2].SetFrequency(Ratios[2]);
        Waves[3].SetFrequency(Ratios[3]);
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetGains(amplitude, 99, 82, 82, 68);
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick() => Algorithm5Tick();
}

/// <summary>TubeBell: a tubular bell (algorithm 5).</summary>
internal sealed class StkTubeBell : StkFm
{
    public StkTubeBell(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 1.0 * 0.995);
        SetRatio(1, 1.414 * 0.995);
        SetRatio(2, 1.0 * 1.005);
        SetRatio(3, 1.414 * 1.000);
        SetGains(1.0, 94, 76, 99, 71);
        Adsr[0].SetAllTimes(0.005, 4.0, 0.0, 0.04);
        Adsr[1].SetAllTimes(0.005, 4.0, 0.0, 0.04);
        Adsr[2].SetAllTimes(0.001, 2.0, 0.0, 0.04);
        Adsr[3].SetAllTimes(0.004, 4.0, 0.0, 0.04);
        Twozero.Gain = 0.5;
        Vibrato.SetFrequency(2.0);
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetGains(amplitude, 94, 76, 99, 71);
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick() => Algorithm5Tick();
}

/// <summary>BeeThree: a Hammond-like organ (algorithm 8, four carriers).</summary>
internal sealed class StkBeeThree : StkFm
{
    public StkBeeThree(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 0.999);
        SetRatio(1, 1.997);
        SetRatio(2, 3.006);
        SetRatio(3, 6.009);
        SetGains(1.0, 95, 95, 99, 95);
        Adsr[0].SetAllTimes(0.005, 0.003, 1.0, 0.01);
        Adsr[1].SetAllTimes(0.005, 0.003, 1.0, 0.01);
        Adsr[2].SetAllTimes(0.005, 0.003, 1.0, 0.01);
        Adsr[3].SetAllTimes(0.005, 0.001, 0.4, 0.03);
        Twozero.Gain = 0.1;
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetGains(amplitude, 95, 95, 99, 95);
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick()
    {
        double temp;
        if (ModDepth > 0.0)
        {
            temp = 1.0 + (ModDepth * Vibrato.Tick() * 0.1);
            for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * temp * Ratios[i]);
        }

        Waves[3].AddPhaseOffset(Twozero.Last);
        temp = Control1 * 2.0 * OpGains[3] * Adsr[3].Tick() * Waves[3].Tick();
        Twozero.Tick(temp);
        temp += Control2 * 2.0 * OpGains[2] * Adsr[2].Tick() * Waves[2].Tick();
        temp += OpGains[1] * Adsr[1].Tick() * Waves[1].Tick();
        temp += OpGains[0] * Adsr[0].Tick() * Waves[0].Tick();
        return temp * 0.125;
    }
}

/// <summary>HevyMetl: a distorted FM sound (algorithm 3).</summary>
internal sealed class StkHevyMetl : StkFm
{
    public StkHevyMetl(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 1.0 * 1.000);
        SetRatio(1, 4.0 * 0.999);
        SetRatio(2, 3.0 * 1.001);
        SetRatio(3, 0.5 * 1.002);
        SetGains(1.0, 92, 76, 91, 68);
        Adsr[0].SetAllTimes(0.001, 0.001, 1.0, 0.01);
        Adsr[1].SetAllTimes(0.001, 0.010, 1.0, 0.50);
        Adsr[2].SetAllTimes(0.010, 0.005, 1.0, 0.20);
        Adsr[3].SetAllTimes(0.030, 0.010, 0.2, 0.20);
        Twozero.Gain = 2.0;
        Vibrato.SetFrequency(5.5);
        ModDepth = 0.0;
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetGains(amplitude, 92, 76, 91, 68);
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick()
    {
        double temp = Vibrato.Tick() * ModDepth * 0.2;
        for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * (1.0 + temp) * Ratios[i]);
        temp = OpGains[2] * Adsr[2].Tick() * Waves[2].Tick();
        Waves[1].AddPhaseOffset(temp);
        Waves[3].AddPhaseOffset(Twozero.Last);
        temp = (1.0 - (Control2 * 0.5)) * OpGains[3] * Adsr[3].Tick() * Waves[3].Tick();
        Twozero.Tick(temp);
        temp += Control2 * 0.5 * OpGains[1] * Adsr[1].Tick() * Waves[1].Tick();
        temp *= Control1;
        Waves[0].AddPhaseOffset(temp);
        temp = OpGains[0] * Adsr[0].Tick() * Waves[0].Tick();
        return temp * 0.5;
    }
}

/// <summary>PercFlut: a percussive flute (algorithm 4).</summary>
internal sealed class StkPercFlut : StkFm, IStkTuned
{
    public StkPercFlut(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 1.50 * 1.000);
        SetRatio(1, 3.00 * 0.995);
        SetRatio(2, 2.99 * 1.005);
        SetRatio(3, 6.00 * 0.997);
        SetGains(1.0, 99, 71, 93, 85);
        Adsr[0].SetAllTimes(0.05, 0.05, FmSusLevels[14], 0.05);
        Adsr[1].SetAllTimes(0.02, 0.50, FmSusLevels[13], 0.5);
        Adsr[2].SetAllTimes(0.02, 0.30, FmSusLevels[11], 0.05);
        Adsr[3].SetAllTimes(0.02, 0.05, FmSusLevels[13], 0.01);
        Twozero.Gain = 0.0;
        ModDepth = 0.005;
    }

    /// <inheritdoc/>
    public bool Exact { get; set; }

    // exact: the carrier runs at 1.5 times the base, so the base is the note / 1.5 (StkTuning); STK plays a fifth up
    public override void SetFrequency(double frequency) => BaseFrequency = Exact ? frequency / 1.5 : frequency;

    public override void NoteOn(double frequency, double amplitude)
    {
        OpGains[0] = amplitude * FmGains[99] * 0.5;
        OpGains[1] = amplitude * FmGains[71] * 0.5;
        OpGains[2] = amplitude * FmGains[93] * 0.5;
        OpGains[3] = amplitude * FmGains[85] * 0.5;
        SetFrequency(frequency);
        KeyOn();
    }

    public override double Tick()
    {
        double temp = Vibrato.Tick() * ModDepth * 0.2;
        for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * (1.0 + temp) * Ratios[i]);
        Waves[3].AddPhaseOffset(Twozero.Last);
        temp = OpGains[3] * Adsr[3].Tick() * Waves[3].Tick();
        Twozero.Tick(temp);
        Waves[2].AddPhaseOffset(temp);
        temp = (1.0 - (Control2 * 0.5)) * OpGains[2] * Adsr[2].Tick() * Waves[2].Tick();
        temp += Control2 * 0.5 * OpGains[1] * Adsr[1].Tick() * Waves[1].Tick();
        temp *= Control1;
        Waves[0].AddPhaseOffset(temp);
        temp = OpGains[0] * Adsr[0].Tick() * Waves[0].Tick();
        return temp * 0.5;
    }
}

/// <summary>FMVoices: a singing voice (algorithm 6, three formant carriers on one modulator).</summary>
internal sealed class StkFmVoices : StkFm
{
    private readonly double[] tilt = [1.0, 0.5, 0.2];
    private readonly double[] mods = [1.0, 1.1, 1.1];
    private int currentVowel;

    public StkFmVoices(int sampleRate)
        : base(sampleRate)
    {
        SetRatio(0, 2.00);
        SetRatio(1, 4.00);
        SetRatio(2, 12.0);
        SetRatio(3, 1.00);
        OpGains[3] = FmGains[80];
        Adsr[0].SetAllTimes(0.05, 0.05, FmSusLevels[15], 0.05);
        Adsr[1].SetAllTimes(0.05, 0.05, FmSusLevels[15], 0.05);
        Adsr[2].SetAllTimes(0.05, 0.05, FmSusLevels[15], 0.05);
        Adsr[3].SetAllTimes(0.01, 0.01, FmSusLevels[15], 0.5);
        Twozero.Gain = 0.0;
        ModDepth = 0.005;
        BaseFrequency = 110.0;
        SetFrequency(110.0);
    }

    public override void SetFrequency(double frequency)
    {
        double temp2;
        int i;
        if (currentVowel < 32)
        {
            i = currentVowel;
            temp2 = 0.9;
        }
        else if (currentVowel < 64)
        {
            i = currentVowel - 32;
            temp2 = 1.0;
        }
        else if (currentVowel < 96)
        {
            i = currentVowel - 64;
            temp2 = 1.1;
        }
        else if (currentVowel < 128)
        {
            i = currentVowel - 96;
            temp2 = 1.2;
        }
        else
        {
            return;
        }

        BaseFrequency = frequency;
        for (int p = 0; p < 3; p++)
        {
            double temp = (temp2 * StkPhonemes.FormantFrequency(i, p) / BaseFrequency) + 0.5;
            SetRatio(p, (int)temp);
        }

        OpGains[0] = 1.0;
        OpGains[1] = 1.0;
        OpGains[2] = 1.0;
    }

    public override void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        tilt[0] = amplitude;
        tilt[1] = amplitude * amplitude;
        tilt[2] = tilt[1] * amplitude;
        KeyOn();
    }

    public override void ControlChange(int number, double value)
    {
        double v = value * StkMath.OneOver128;
        if (number == 2) OpGains[3] = FmGains[(int)(v * 99.9)];
        else if (number == 4)
        {
            currentVowel = (int)(v * 127.0);
            SetFrequency(BaseFrequency);
        }
        else if (number == 11) SetModulationSpeed(v * 12.0);
        else if (number == 1) SetModulationDepth(v);
        else if (number == 128)
        {
            tilt[0] = v;
            tilt[1] = v * v;
            tilt[2] = tilt[1] * v;
        }
    }

    public override double Tick()
    {
        double temp = OpGains[3] * Adsr[3].Tick() * Waves[3].Tick();
        double temp2 = Vibrato.Tick() * ModDepth * 0.1;
        for (int i = 0; i < 4; i++) Waves[i].SetFrequency(BaseFrequency * (1.0 + temp2) * Ratios[i]);
        Waves[0].AddPhaseOffset(temp * mods[0]);
        Waves[1].AddPhaseOffset(temp * mods[1]);
        Waves[2].AddPhaseOffset(temp * mods[2]);
        Waves[3].AddPhaseOffset(Twozero.Last);
        Twozero.Tick(temp);
        temp = OpGains[0] * tilt[0] * Adsr[0].Tick() * Waves[0].Tick();
        temp += OpGains[1] * tilt[1] * Adsr[1].Tick() * Waves[1].Tick();
        temp += OpGains[2] * tilt[2] * Adsr[2].Tick() * Waves[2].Tick();
        return temp * 0.33;
    }
}
