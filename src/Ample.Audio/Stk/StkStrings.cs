// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Bowed, BowTable, Plucked, Sitar, Fir, Twang, FileWvIn (as Mandolin reads its raw waves), Mandolin, Guitar.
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

using System.Reflection;

namespace Ample.Audio.Stk;

/// <summary>Bowed: a bowed string (BowTable) between a neck and a bridge delay, with a body of six BiQuads, after Smith and Cook.</summary>
internal sealed class StkBowed : IStkInstrument, IStkBreath, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkDelayL neckDelay = new(), bridgeDelay = new();
    private readonly StkOnePoleGain stringFilter = new();
    private readonly StkBiQuad[] bodyFilters = [.. Enumerable.Range(0, 6).Select(_ => new StkBiQuad())];
    private readonly StkSineWave vibrato;
    private readonly StkAdsr adsr;
    private double maxVelocity, baseDelay, bowSlope;

    public StkBowed(int sampleRate, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        vibrato = new StkSineWave(sampleRate);
        adsr = new StkAdsr(sampleRate);
        int nDelays = (int)(sampleRate / lowestFrequency);
        neckDelay.SetMaximumDelay(nDelays + 1);
        neckDelay.SetDelay(100.0);
        bridgeDelay.SetMaximumDelay(nDelays + 1);
        bridgeDelay.SetDelay(29.0);
        bowSlope = 3.0;
        BowDown = false;
        maxVelocity = 0.25;
        vibrato.SetFrequency(6.12723);
        VibratoGain = 0.0;
        stringFilter.SetPole(0.75 - (0.2 * 22050.0 / sampleRate));
        stringFilter.Gain = 0.95;
        double[,] body =
        {
            { 1.0, 1.5667, 0.3133, -0.5509, -0.3925 }, { 1.0, -1.9537, 0.9542, -1.6357, 0.8697 }, { 1.0, -1.6683, 0.8852, -1.7674, 0.8735 },
            { 1.0, -1.8585, 0.9653, -1.8498, 0.9516 }, { 1.0, -1.9299, 0.9621, -1.9354, 0.9590 }, { 1.0, -1.9800, 0.9888, -1.9867, 0.9923 },
        };
        for (int i = 0; i < 6; i++)
        {
            bodyFilters[i].B0 = body[i, 0];
            bodyFilters[i].B1 = body[i, 1];
            bodyFilters[i].B2 = body[i, 2];
            bodyFilters[i].A1 = body[i, 3];
            bodyFilters[i].A2 = body[i, 4];
        }

        adsr.SetAllTimes(0.02, 0.005, 0.9, 0.01);
        BetaRatio = 0.127236;
        SetFrequency(220.0);
        neckDelay.Clear();
        bridgeDelay.Clear();
        stringFilter.Clear();
    }

    public bool BowDown { get; private set; }

    public double BowSlope => bowSlope;

    public double BetaRatio { get; private set; }

    public double VibratoGain { get; private set; }

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        // exact: both delay lines are read one sample late and the string filter delays (StkTuning); STK takes off 4
        baseDelay = Exact ? (sampleRate / frequency) - 2.0 - stringFilter.PhaseDelay(frequency, sampleRate) : (sampleRate / frequency) - 4.0;
        if (baseDelay <= 0.0) baseDelay = 0.3;
        bridgeDelay.SetDelay(baseDelay * BetaRatio);
        neckDelay.SetDelay(baseDelay * (1.0 - BetaRatio));
    }

    /// <summary>startBowing.</summary>
    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        adsr.SetAttackRate(rate);
        adsr.KeyOn();
        maxVelocity = 0.03 + (0.2 * amplitude);
        BowDown = true;
    }

    public void StopBowing(double rate)
    {
        if (rate < 0.0) return;
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void SetPressure(double value) => adsr.SetTarget(value);

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        StartBlowing(amplitude, amplitude * 0.001);
        SetFrequency(frequency);
    }

    public void NoteOff(double amplitude) => StopBowing((1.0 - amplitude) * 0.005);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2:
                BowDown = normalized > 0.0;
                bowSlope = 5.0 - (4.0 * normalized);
                break;
            case 4:
                BetaRatio = normalized;
                bridgeDelay.SetDelay(baseDelay * BetaRatio);
                neckDelay.SetDelay(baseDelay * (1.0 - BetaRatio));
                break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.4; break;
            case 100: adsr.SetTarget(normalized); break;
            case 101: SetFrequency(value); break;
            case 128: adsr.SetTarget(normalized); break;
        }
    }

    public double Tick()
    {
        double bowVelocity = maxVelocity * adsr.Tick();
        double bridgeReflection = -stringFilter.Tick(bridgeDelay.Last);
        double nutReflection = -neckDelay.Last;
        double stringVelocity = bridgeReflection + nutReflection;
        double deltaV = bowVelocity - stringVelocity;
        double newVelocity = 0.0;
        if (BowDown) newVelocity = deltaV * BowTable(deltaV);
        neckDelay.Tick(bridgeReflection + newVelocity);
        bridgeDelay.Tick(nutReflection + newVelocity);
        if (VibratoGain > 0.0)
        {
            neckDelay.SetDelay((baseDelay * (1.0 - BetaRatio)) + (baseDelay * VibratoGain * vibrato.Tick()));
        }

        double y = bridgeDelay.Last;
        for (int i = 0; i < 6; i++) y = bodyFilters[i].Tick(y);
        return 0.1248 * y;
    }

    // BowTable: offset 0.001, slope as set, (|x| + 0.75)^-4 held to 0.01..0.98
    private double BowTable(double input)
    {
        double sample = input + 0.001;
        sample *= bowSlope;
        double y = Math.Abs(sample) + 0.75;
        y = StkMath.Pow(y, -4.0);
        if (y < 0.01) y = 0.01;
        if (y > 0.98) y = 0.98;
        return y;
    }
}

/// <summary>Plucked: the Karplus-Strong string, a noise burst through a one-pole into a DelayA loop with a one-zero loss.</summary>
internal sealed class StkPlucked : IStkInstrument, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayA delayLine = new();
    private readonly StkOneZero loopFilter = new();
    private readonly StkOnePoleGain pickFilter = new();
    private double delay;

    public StkPlucked(int sampleRate, StkRandom random, double lowestFrequency = 10.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        delayLine.SetMaximumDelay((int)(sampleRate / lowestFrequency) + 1);
        SetFrequency(220.0);
    }

    public double LoopGain { get; private set; }

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        // exact: the loop reads the last output, one sample more (StkTuning)
        delay = (sampleRate / frequency) - loopFilter.PhaseDelay(frequency, sampleRate) - (Exact ? 1.0 : 0.0);
        delayLine.SetDelay(delay);
        LoopGain = 0.995 + (frequency * 0.000005);
        if (LoopGain >= 1.0) LoopGain = 0.99999;
    }

    public void Pluck(double amplitude)
    {
        pickFilter.SetPole(0.999 - (amplitude * 0.15));
        pickFilter.Gain = amplitude * 0.5;
        for (ulong i = 0; i < delay; i++) delayLine.Tick((0.6 * delayLine.Last) + pickFilter.Tick(random.Noise()));
    }

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        Pluck(amplitude);
    }

    public void NoteOff(double amplitude) => LoopGain = 1.0 - amplitude;

    public void ControlChange(int number, double value)
    {
    }

    public double Tick() => 3.0 * delayLine.Tick(loopFilter.Tick(delayLine.Last * LoopGain));
}

/// <summary>Sitar: a string whose delay wanders towards its target, excited by enveloped noise, after Cook.</summary>
internal sealed class StkSitar : IStkInstrument, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayA delayLine = new();
    private readonly StkOneZero loopFilter = new();
    private readonly StkAdsr envelope;
    private double amGain, delay, targetDelay;

    public StkSitar(int sampleRate, StkRandom random, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        envelope = new StkAdsr(sampleRate);
        int length = (int)((sampleRate / lowestFrequency) + 1);
        delayLine.SetMaximumDelay(length);
        delay = 0.5 * length;
        delayLine.SetDelay(delay);
        targetDelay = delay;
        loopFilter.SetZero(0.01);
        LoopGain = 0.999;
        envelope.SetAllTimes(0.001, 0.04, 0.0, 0.5);
        delayLine.Clear();
        loopFilter.Clear();
    }

    public double LoopGain { get; private set; }

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        // exact: the loop reads the last output and the loss filter delays (StkTuning)
        targetDelay = Exact ? (sampleRate / frequency) - loopFilter.PhaseDelay(frequency, sampleRate) - 1.0 : sampleRate / frequency;
        delay = targetDelay * (1.0 + (0.05 * random.Noise()));
        delayLine.SetDelay(delay);
        LoopGain = 0.995 + (frequency * 0.0000005);
        if (LoopGain > 0.9995) LoopGain = 0.9995;
    }

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        envelope.KeyOn();
        amGain = 0.1 * amplitude;
    }

    public void NoteOff(double amplitude) => LoopGain = 1.0 - amplitude;

    public void ControlChange(int number, double value)
    {
    }

    public double Tick()
    {
        if (Math.Abs(targetDelay - delay) > 0.001)
        {
            delay *= targetDelay < delay ? 0.99999 : 1.00001;
            delayLine.SetDelay(delay);
        }

        return delayLine.Tick(loopFilter.Tick(delayLine.Last * LoopGain) + (amGain * envelope.Tick() * random.Noise()));
    }
}

/// <summary>Twang: the string of Mandolin and Guitar, a DelayA loop with a two-point average and a pluck-position comb.</summary>
internal sealed class StkTwang
{
    // the two-point average of the loop filter: one array for all notes (a collection expression made two new arrays, 72 bytes, at every note on)
    private static readonly double[] TwoPointAverage = [0.5, 0.5];
    private readonly int sampleRate;
    private readonly StkDelayA delayLine = new();
    private readonly StkDelayL combDelay = new();
    private double filterGain = 1.0, filterX1, frequency;

    public StkTwang(int sampleRate, double lowestFrequency = 50.0)
    {
        this.sampleRate = sampleRate;
        SetLowestFrequency(lowestFrequency);
        LoopGain = 0.995;
        PluckPosition = 0.4;
        SetFrequency(220.0);
    }

    public double LoopGain { get; private set; }

    public double PluckPosition { get; set; }

    public double Last { get; private set; }

    /// <summary>Gets or sets a value indicating whether the string plays the exact tuning (StkTuning).</summary>
    public bool Exact { get; set; }

    public void SetLowestFrequency(double lowest)
    {
        int nDelays = (int)(sampleRate / lowest);
        delayLine.SetMaximumDelay(nDelays + 1);
        combDelay.SetMaximumDelay(nDelays + 1);
    }

    public void SetFrequency(double value)
    {
        frequency = value;
        // exact: the loop reads the last output, one sample more (StkTuning)
        double delay = (sampleRate / value) - StkPhase.Delay(TwoPointAverage, ReadOnlySpan<double>.Empty, filterGain, value, sampleRate) - (Exact ? 1.0 : 0.0);
        delayLine.SetDelay(delay);
        SetLoopGain(LoopGain);
        combDelay.SetDelay(0.5 * PluckPosition * delay);
    }

    public void SetLoopGain(double loopGain)
    {
        if (loopGain < 0.0 || loopGain >= 1.0) return;   // STK warns and keeps the gain it has
        LoopGain = loopGain;
        double gain = LoopGain + (frequency * 0.000005);
        if (gain >= 1.0) gain = 0.99999;
        filterGain = gain;
    }

    public void Clear()
    {
        delayLine.Clear();
        combDelay.Clear();
        filterX1 = 0;
        Last = 0.0;
    }

    public double Tick(double input)
    {
        // Fir {0.5, 0.5} with its gain: y = 0.5 x[-1] + 0.5 x
        double x = filterGain * delayLine.Last;
        double fir = 0.5 * filterX1;
        fir += 0.5 * x;
        filterX1 = x;
        double y = delayLine.Tick(input + fir);
        y -= combDelay.Tick(y);
        y *= 0.5;
        Last = y;
        return y;
    }
}

/// <summary>The raw waves STK's Mandolin plucks its strings with (rawwaves/mand1.raw .. mand12.raw: 16-bit big-endian, 22050 Hz).</summary>
internal static class StkRawWaves
{
    private static readonly double[][] Mandolin = [.. Enumerable.Range(1, 12).Select(i => Read($"stk-mand{i}.raw"))];

    /// <summary>Gets body wave i (0..11), scaled to a peak of 1 as FileWvIn normalizes.</summary>
    public static double[] Body(int i) => Mandolin[i];

    private static double[] Read(string name)
    {
        using Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
        using MemoryStream m = new();
        s.CopyTo(m);
        byte[] b = m.ToArray();
        double[] data = new double[b.Length / 2];
        const double Gain = 1.0 / 32768.0;
        for (int i = 0; i < data.Length; i++) data[i] = (short)((b[2 * i] << 8) | b[(2 * i) + 1]) * Gain;
        double max = 0.0;
        foreach (double v in data) max = Math.Max(max, Math.Abs(v));
        if (max > 0.0)
        {
            max = 1.0 / max;
            max *= 1.0;
            for (int i = 0; i < data.Length; i++) data[i] *= max;
        }

        return data;
    }
}

/// <summary>FileWvIn as Mandolin uses it: a wave read once at a rate, with linear interpolation when the rate is not whole.</summary>
internal sealed class StkWaveIn(double[] wave, int sampleRate)
{
    [StkTable]
    private readonly double[] data = wave;
    private double time, rate = 22050.0 / sampleRate;
    private bool interpolate = (22050.0 / sampleRate) % 1.0 != 0.0;

    public bool Finished { get; private set; }

    public void SetRate(double value)
    {
        rate = value;
        if (rate < 0 && time == 0.0) time = data.Length - 1.0;
        interpolate = rate % 1.0 != 0.0;
    }

    public void Reset()
    {
        time = 0.0;
        Finished = false;
    }

    public double Tick()
    {
        if (Finished) return 0.0;
        if (time < 0.0 || time > data.Length - 1.0)
        {
            Finished = true;
            return 0.0;
        }

        double y;
        if (interpolate)
        {
            int index = (int)time;
            double alpha = time - index;
            y = data[index];
            if (alpha > 0.0) y += alpha * (data[index + 1] - y);
        }
        else
        {
            y = data[(int)time];
        }

        time += rate;
        return y;
    }
}

/// <summary>Mandolin: two detuned Twang strings plucked by a recorded body wave, after Cook.</summary>
internal sealed class StkMandolin : IStkInstrument, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkTwang[] strings;
    private readonly StkWaveIn[] soundfile;
    private double frequency, pluckAmplitude;

    public StkMandolin(int sampleRate, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        strings = [new StkTwang(sampleRate), new StkTwang(sampleRate)];
        soundfile = [.. Enumerable.Range(0, 12).Select(i => new StkWaveIn(StkRawWaves.Body(i), sampleRate))];
        Mic = 0;
        Detuning = 0.995;
        pluckAmplitude = 0.5;
        strings[0].SetLowestFrequency(lowestFrequency);
        strings[1].SetLowestFrequency(lowestFrequency);
        SetFrequency(220.0);
        SetPluckPosition(0.4);
    }

    public int Mic { get; set; }

    public double Detuning { get; private set; }

    public double LoopGain => strings[0].LoopGain;

    /// <inheritdoc/>
    public bool Exact
    {
        get => strings[0].Exact;
        set
        {
            strings[0].Exact = value;
            strings[1].Exact = value;
        }
    }

    public double PluckPosition => strings[0].PluckPosition;

    public void SetPluckPosition(double position)
    {
        strings[0].PluckPosition = position;
        strings[1].PluckPosition = position;
    }

    public void SetBodySize(double size)
    {
        double rate = size * 22050.0 / sampleRate;
        foreach (StkWaveIn w in soundfile) w.SetRate(rate);
    }

    public void SetFrequency(double value)
    {
        frequency = value;
        strings[0].SetFrequency(frequency);
        strings[1].SetFrequency(frequency * Detuning);
    }

    public void NoteOn(double value, double amplitude)
    {
        SetFrequency(value);
        soundfile[Mic].Reset();
        pluckAmplitude = amplitude;
    }

    public void NoteOff(double amplitude)
    {
    }

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: SetBodySize(normalized * 2.0); break;
            case 4: SetPluckPosition(normalized); break;
            case 11:
                strings[0].SetLoopGain(0.97 + (normalized * 0.03));
                strings[1].SetLoopGain(0.97 + (normalized * 0.03));
                break;
            case 1:
                Detuning = 1.0 - (normalized * 0.1);
                strings[1].SetFrequency(frequency * Detuning);
                break;
            case 128: Mic = (int)(normalized * 11.0); break;
        }
    }

    public double Tick()
    {
        double temp = 0.0;
        if (!soundfile[Mic].Finished) temp = soundfile[Mic].Tick() * pluckAmplitude;
        double y = strings[0].Tick(temp);
        y += strings[1].Tick(temp);
        y *= 0.2;
        return y;
    }
}

/// <summary>
/// Guitar: Twang strings that share a body through a coupling filter, plucked by a windowed noise burst (STK makes it with rand() when it is
/// built). Notes go to the strings in turn (the first note to string 0, the next to string 1, ...); a note-off ends the note only while its
/// string still plays it.
/// </summary>
internal sealed class StkGuitar : IStkPoly, IStkTuned
{
    private const double BaseCouplingGain = 0.01;
    private readonly int sampleRate;
    private readonly StkTwang[] strings;
    private readonly int[] stringState;
    private readonly uint[] decayCounter, filePointer;
    private readonly double[] pluckGains;
    [StkTable]
    private readonly double[] excitation;
    private readonly long[] tags;
    private readonly StkOnePoleGain couplingFilter = new(), pickFilter = new();
    private long nextTag = 23456, notes;
    private double last;

    /// <inheritdoc/>
    public bool Exact
    {
        get => strings[0].Exact;
        set
        {
            foreach (StkTwang s in strings) s.Exact = value;
        }
    }

    public StkGuitar(int sampleRate, StkRandom random, int nStrings = 6)
    {
        this.sampleRate = sampleRate;
        strings = [.. Enumerable.Range(0, nStrings).Select(_ => new StkTwang(sampleRate))];
        stringState = new int[nStrings];
        decayCounter = new uint[nStrings];
        filePointer = new uint[nStrings];
        pluckGains = new double[nStrings];
        tags = new long[nStrings];
        Array.Fill(tags, -1);

        // setBodyFile(""): 200 samples of noise, a Hann window on the first and last 40, the pick filter (still at its first pole, 0.9), no mean
        const int M = 200;
        excitation = new double[M];
        for (int i = 0; i < M; i++) excitation[i] = random.Noise();
        uint n = (uint)(M * 0.2);
        for (uint i = 0; i < n; i++)
        {
            double weight = 0.5 * (1.0 - StkMath.Cos(i * StkMath.Pi / (n - 1)));
            excitation[i] *= weight;
            excitation[M - i - 1] *= weight;
        }

        for (int i = 0; i < M; i++) excitation[i] = pickFilter.Tick(excitation[i]);
        double mean = 0.0;
        for (int i = 0; i < M; i++) mean += excitation[i];
        mean /= M;
        for (int i = 0; i < M; i++) excitation[i] -= mean;
        CouplingGain = BaseCouplingGain;
        couplingFilter.SetPole(0.9);
        pickFilter.SetPole(0.95);
    }

    public double CouplingGain { get; private set; }

    public int Count => strings.Length;

    public double PluckPosition => strings[0].PluckPosition;

    public bool IsHeld(int voice) => stringState[voice] == 2;

    public IStkInstrument? Voice(int voice) => null;

    public long Tag(int voice) => tags[voice];

    public long NoteOn(double noteNumber, double amplitude) => NoteOn(noteNumber, StkVoicer.Frequency(noteNumber), amplitude);

    public long NoteOn(double noteNumber, double frequency, double amplitude)
    {
        int s = (int)(notes++ % strings.Length);
        tags[s] = nextTag++;
        NoteOnString(frequency, amplitude * StkMath.OneOver128, s);
        return tags[s];
    }

    public void NoteOff(long tag, double amplitude)
    {
        for (int s = 0; s < strings.Length; s++)
        {
            if (tags[s] != tag) continue;
            NoteOffString(amplitude * StkMath.OneOver128, s);
            tags[s] = -1;
        }
    }

    public void NoteOnString(double frequency, double amplitude, int s)
    {
        strings[s].SetFrequency(frequency);
        stringState[s] = 2;
        filePointer[s] = 0;
        strings[s].SetLoopGain(0.995);
        pluckGains[s] = amplitude;
    }

    public void NoteOffString(double amplitude, int s)
    {
        strings[s].SetLoopGain((1.0 - amplitude) * 0.9);
        stringState[s] = 1;
    }

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: CouplingGain = 1.5 * BaseCouplingGain * normalized; break;
            case 4:
                foreach (StkTwang t in strings) t.PluckPosition = normalized;
                break;
            case 11:
                foreach (StkTwang t in strings) t.SetLoopGain(0.97 + (normalized * 0.03));
                break;
            case 1: couplingFilter.SetPole(0.98 * normalized); break;
            case 128: pickFilter.SetPole(0.95 * normalized); break;
        }
    }

    public double Tick()
    {
        double output = 0.0;
        last = CouplingGain * couplingFilter.Tick(last) / strings.Length;
        uint silentFor = (uint)Math.Floor(0.1 * sampleRate);
        for (int i = 0; i < strings.Length; i++)
        {
            if (stringState[i] == 0) continue;
            double temp = 0.0;
            if (filePointer[i] < excitation.Length && pluckGains[i] > 0.2) temp += pluckGains[i] * excitation[filePointer[i]++];
            temp += last;
            output += strings[i].Tick(temp);
            if (stringState[i] == 1)
            {
                if (Math.Abs(strings[i].Last) < 0.001) decayCounter[i]++;
                else decayCounter[i] = 0;
                if (decayCounter[i] > silentFor)
                {
                    stringState[i] = 0;
                    decayCounter[i] = 0;
                }
            }
        }

        last = output;
        return output;
    }
}
