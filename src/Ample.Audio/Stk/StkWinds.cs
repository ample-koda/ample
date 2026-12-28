// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// ADSR, PoleZero, Iir, OnePole, JetTable, ReedTable, Vector3D, Sphere, Flute, Saxofony, Brass, Recorder, BlowBotl, BlowHole, Whistle.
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

/// <summary>ADSR: an attack, decay, sustain, release envelope (rates per sample).</summary>
internal sealed class StkAdsr
{
    private const int Attack = 0, Decay = 1, Sustain = 2, Release = 3, Idle = 4;
    private readonly int sampleRate;
    private int state = Idle;
    private double target, attackRate = 0.001, decayRate = 0.001, releaseRate = 0.005, releaseTime = -1.0, sustainLevel = 0.5;

    public StkAdsr(int sampleRate) => this.sampleRate = sampleRate;

    public double Value { get; private set; }

    public void KeyOn()
    {
        if (target <= 0.0) target = 1.0;
        state = Attack;
    }

    public void KeyOff()
    {
        target = 0.0;
        state = Release;
        if (releaseTime > 0.0) releaseRate = Value / (releaseTime * sampleRate);
    }

    public void SetAttackRate(double rate)
    {
        if (rate < 0.0) return;
        attackRate = rate;
    }

    public void SetReleaseRate(double rate)
    {
        if (rate < 0.0) return;
        releaseRate = rate;
        releaseTime = -1.0;
    }

    public void SetSustainLevel(double level)
    {
        if (level < 0.0) return;
        sustainLevel = level;
    }

    public void SetAllTimes(double attackTime, double decayTime, double level, double releaseTimeSeconds)
    {
        if (attackTime > 0.0) attackRate = 1.0 / (attackTime * sampleRate);
        SetSustainLevel(level);
        if (decayTime > 0.0) decayRate = (1.0 - sustainLevel) / (decayTime * sampleRate);
        if (releaseTimeSeconds > 0.0)
        {
            releaseRate = sustainLevel / (releaseTimeSeconds * sampleRate);
            releaseTime = releaseTimeSeconds;
        }
    }

    /// <summary>Goes back to the sustain level from wherever the envelope is (a legato note: the breath goes on).</summary>
    /// <summary>Gets the sustain level.</summary>
    public double SustainLevel => sustainLevel;

    public void Hold()
    {
        target = sustainLevel;
        state = Value < sustainLevel ? Attack : Decay;
    }

    public void SetTarget(double value)
    {
        if (value < 0.0) return;
        target = value;
        SetSustainLevel(target);
        if (Value < target) state = Attack;
        if (Value > target) state = Decay;
    }

    public double Tick()
    {
        switch (state)
        {
            case Attack:
                Value += attackRate;
                if (Value >= target)
                {
                    Value = target;
                    target = sustainLevel;
                    state = Decay;
                }

                break;
            case Decay:
                if (Value > sustainLevel)
                {
                    Value -= decayRate;
                    if (Value <= sustainLevel)
                    {
                        Value = sustainLevel;
                        state = Sustain;
                    }
                }
                else
                {
                    Value += decayRate;
                    if (Value >= sustainLevel)
                    {
                        Value = sustainLevel;
                        state = Sustain;
                    }
                }

                break;
            case Release:
                Value -= releaseRate;
                if (Value <= 0.0)
                {
                    Value = 0.0;
                    state = Idle;
                }

                break;
        }

        return Value;
    }
}

/// <summary>PoleZero: y = b0 g x + b1 g x[-1] - a1 y[-1].</summary>
internal sealed class StkPoleZero
{
    private double x1;

    public double B0 { get; set; } = 1.0;

    public double B1 { get; set; }

    public double A1 { get; set; }

    public double Gain { get; set; } = 1.0;

    public double Last { get; private set; }

    public void SetBlockZero(double pole = 0.99)
    {
        B0 = 1.0;
        B1 = -1.0;
        A1 = -pole;
    }

    public void Clear()
    {
        x1 = 0;
        Last = 0;
    }

    public double Tick(double input)
    {
        double x = Gain * input;
        Last = (B0 * x) + (B1 * x1) - (A1 * Last);
        x1 = x;
        return Last;
    }
}

/// <summary>OnePole with the gain of the source: y = b0 g x - a1 y[-1].</summary>
internal sealed class StkOnePoleGain
{
    public StkOnePoleGain(double pole = 0.9) => SetPole(pole);

    public double B0 { get; private set; }

    public double A1 { get; private set; }

    public double Gain { get; set; } = 1.0;

    public double Last { get; private set; }

    public void SetPole(double pole)
    {
        if (Math.Abs(pole) >= 1.0) return;
        B0 = pole > 0.0 ? 1.0 - pole : 1.0 + pole;
        A1 = -pole;
    }

    public void Clear() => Last = 0;

    public double Tick(double input)
    {
        Last = (B0 * (Gain * input)) - (A1 * Last);
        return Last;
    }

    /// <summary>Filter::phaseDelay of a one-pole (numerator b0, denominator 1, a1).</summary>
    public double PhaseDelay(double frequency, int sampleRate) => StkPhase.Delay([B0], [1.0, A1], Gain, frequency, sampleRate);
}

/// <summary>Filter::phaseDelay for any numerator and denominator.</summary>
internal static class StkPhase
{
    public static double Delay(ReadOnlySpan<double> b, ReadOnlySpan<double> a, double gain, double frequency, int sampleRate)
    {
        if (frequency <= 0.0 || frequency > 0.5 * sampleRate) return 0.0;
        double omegaT = 2 * StkMath.Pi * frequency / sampleRate;
        double real = 0.0, imag = 0.0;
        for (int i = 0; i < b.Length; i++)
        {
            real += b[i] * StkMath.Cos(i * omegaT);
            imag -= b[i] * StkMath.Sin(i * omegaT);
        }

        real *= gain;
        imag *= gain;
        double phase = StkMath.Atan2(imag, real);
        real = 0.0;
        imag = 0.0;
        for (int i = 0; i < a.Length; i++)
        {
            real += a[i] * StkMath.Cos(i * omegaT);
            imag -= a[i] * StkMath.Sin(i * omegaT);
        }

        phase -= StkMath.Atan2(imag, real);
        phase = -phase % (2 * StkMath.Pi);
        return phase / omegaT;
    }
}

/// <summary>Iir: a direct-form filter of any order; the coefficients are divided by a[0] as the source does.</summary>
internal sealed class StkIir
{
    // STK resizes its vectors when an order changes (to zeros); here they have room for the largest order the models use, so a twin's state keeps its shape
    private const int Most = 8;
    private readonly double[] b = new double[Most], a = new double[Most], inputs = new double[Most], outputs = new double[Most];
    private int nb = 1, na = 1;

    public StkIir()
    {
        b[0] = a[0] = 1.0;
    }

    public double Last { get; private set; }

    public void SetCoefficients(ReadOnlySpan<double> numerator, ReadOnlySpan<double> denominator)
    {
        if (numerator.Length > Most || denominator.Length > Most) throw new ArgumentException("an order above " + (Most - 1), nameof(numerator));
        if (nb != numerator.Length)
        {
            nb = numerator.Length;
            Array.Clear(inputs);
        }

        numerator.CopyTo(b);
        if (na != denominator.Length)
        {
            na = denominator.Length;
            Array.Clear(outputs);
        }

        denominator.CopyTo(a);
        if (a[0] != 1.0)
        {
            for (int i = 0; i < nb; i++) b[i] /= a[0];
            for (int i = 1; i < na; i++) a[i] /= a[0];
        }
    }

    public void Clear()
    {
        Array.Clear(inputs);
        Array.Clear(outputs);
        Last = 0;
    }

    public double Tick(double input)
    {
        outputs[0] = 0.0;
        inputs[0] = input;
        for (int i = nb - 1; i > 0; i--)
        {
            outputs[0] += b[i] * inputs[i];
            inputs[i] = inputs[i - 1];
        }

        outputs[0] += b[0] * inputs[0];
        for (int i = na - 1; i > 0; i--)
        {
            outputs[0] += -a[i] * outputs[i];
            outputs[i] = outputs[i - 1];
        }

        Last = outputs[0];
        return Last;
    }
}

/// <summary>The tables of the winds and the bow.</summary>
internal static class StkTables
{
    /// <summary>JetTable: x (x^2 - 1), held to -1..1.</summary>
    public static double Jet(double input)
    {
        double y = input * ((input * input) - 1.0);
        if (y > 1.0) y = 1.0;
        if (y < -1.0) y = -1.0;
        return y;
    }

    /// <summary>ReedTable: offset + slope x, held to -1..1.</summary>
    public static double Reed(double offset, double slope, double input)
    {
        double y = offset + (slope * input);
        if (y > 1.0) y = 1.0;
        if (y < -1.0) y = -1.0;
        return y;
    }
}

/// <summary>Flute: a jet (JetTable) driving a bore, after Cook.</summary>
internal sealed class StkFlute : IStkInstrument, IStkBreath, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayL jetDelay = new(), boreDelay = new();
    private readonly StkOnePoleGain filter = new();
    private readonly StkPoleZero dcBlock = new();
    private readonly StkAdsr adsr;
    private readonly StkSineWave vibrato;
    private double maxPressure, jetReflection, endReflection, outputGain, jetRatio, boreDelayValue, jetBase, boreNow, jetNow, boreTo, jetTo, boreStep, jetStep;
    private int glideLeft, noiseAge, speakAge, primeAge, primeLength;
    private double primePeriod = 1.0, highNow, highTo;

    // the factor on the reflections now: it moves to ReleaseDamp after a note-off and back to 1 at a note-on by 0.005 of the way per sample (about 5 ms),
    // so that a note-off one sample before the next note-on (rounded note ends) does not put a step into the loop
    private double dampNow = 1.0;
    private bool released;

    public StkFlute(int sampleRate, StkRandom random, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        adsr = new StkAdsr(sampleRate);
        vibrato = new StkSineWave(sampleRate);
        int nDelays = (int)(sampleRate / lowestFrequency);
        boreDelay.SetMaximumDelay(nDelays + 1);
        jetDelay.SetMaximumDelay(nDelays + 1);
        jetDelay.SetDelay(49.0);
        vibrato.SetFrequency(5.925);
        filter.SetPole(0.7 - (0.1 * 22050.0 / sampleRate));
        dcBlock.SetBlockZero();
        adsr.SetAllTimes(0.005, 0.01, 0.8, 0.010);
        endReflection = 0.5;
        jetReflection = 0.5;
        NoiseGain = 0.15;
        VibratoGain = 0.05;
        jetRatio = 0.32;
        maxPressure = 0.0;
        Clear();
        SetFrequency(220.0);
    }

    public double NoiseGain { get; set; }

    public double VibratoGain { get; set; }

    public double JetRatio => jetRatio;

    public void Clear()
    {
        jetDelay.Clear();
        boreDelay.Clear();
        filter.Clear();
        dcBlock.Clear();
    }

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        frequency *= TuneOf(frequency);

        // STK's lengths; the jet keeps its length in exact too (a longer jet brings the low notes near the third harmonic)
        double legacy = (sampleRate / (frequency * 0.66666)) - filter.PhaseDelay(frequency * 0.66666, sampleRate) - 1.0;

        // exact: the jet pulls the note up, the bore is made longer by a measured ratio and part of a sample (StkTuning)
        double lastFrequency = frequency * 0.66666 * StkTuning.FluteRatio;
        double delay = Exact
            ? (sampleRate / lastFrequency) - filter.PhaseDelay(lastFrequency, sampleRate) - 1.0 + (StkTuning.FluteSamples * sampleRate / 44100.0)
            : legacy;
        if (ChuckLoop)
        {
            // ChucK's flute (STK 4): the bore is the period of the jet's frequency less two samples, no filter delay taken off
            legacy = (sampleRate / (frequency * 0.66666)) - 2.0;
            delay = legacy;
        }

        boreDelayValue = delay;
        jetBase = legacy;
        if (GlideSamples > 0 && adsr.Value > 0.0)
        {
            // glide: bore and jet move to their new lengths in equal steps, one per sample
            boreTo = delay;
            jetTo = legacy * jetRatio;
            boreStep = (boreTo - boreNow) / GlideSamples;
            jetStep = (jetTo - jetNow) / GlideSamples;
            glideLeft = GlideSamples;
            return;
        }

        glideLeft = 0;
        boreNow = delay;
        jetNow = legacy * jetRatio;
        boreDelay.SetDelay(boreNow);
        jetDelay.SetDelay(jetNow);
    }

    /// <summary>Gets or sets a preset's own tuning: pairs of a note's frequency in Hz and its correction in cents, rising, interpolated in Hz (null: none).</summary>
    public double[]? TuneTable { get; set; }

    /// <summary>Gets or sets the attack of a note that blows from the start, in samples (0: STK's, from the velocity).</summary>
    public int AttackSamples { get; set; }

    /// <summary>Gets or sets how long the breath noise waits at the start of a note, in samples; it then comes up over as many samples (0: at once).</summary>
    public int NoiseDelaySamples { get; set; }

    /// <summary>Gets or sets how long the breath noise of a note that blows from the start lasts: it fades out over this many samples (0: it stays).</summary>
    public int NoiseFadeSamples { get; set; }

    /// <summary>Gets or sets the jet reflection at the start of a note that blows from silence (with <see cref="SpeakSamples"/>; 0 samples: none).
    /// It goes back to the set value over that many samples, so that a setting with a weak jet speaks at once instead of after half a second.</summary>
    public double SpeakReflection { get; set; }

    /// <summary>Gets or sets over how many samples the jet reflection goes from <see cref="SpeakReflection"/> back to its value (0: none).</summary>
    public int SpeakSamples { get; set; }

    /// <summary>Gets or sets whether a note from silence blows straight to the sustain level over <see cref="AttackSamples"/>, instead of to full
    /// pressure first and then down (STK's envelope: with a low sustain a burst of several times the breath, off the note's pitch).</summary>
    public bool BlowToSustain { get; set; }

    /// <summary>Gets or sets the level of a triangle wave at the note's period fed into the bore at a note from silence, over two bore lengths and
    /// faded in and out (0: none), so that a weak setting starts at once and the same way after any rest.</summary>
    public double PrimeLevel { get; set; }

    /// <summary>Gets or sets the factor on both reflections after a note-off (1: none), so that a bore that rings on by itself dies away.</summary>
    public double ReleaseDamp { get; set; } = 1.0;

    /// <summary>Gets or sets a factor on the output (a preset's level; 1: none).</summary>
    public double OutputTrim { get; set; } = 1.0;

    /// <summary>Gets or sets what the breath is multiplied by at the top of the range (<see cref="Ample.Language.HighNotes"/>):
    /// from 1 at g5 to this at e6 and above; 1 leaves every note as it is.</summary>
    public double HighBreath { get; set; } = 1.0;

    /// <summary>Gets or sets what the jet reflection gains at the top of the range, over the same notes.</summary>
    public double HighReflection { get; set; }

    // how far a note is on the way from g5 to e6, 0 to 1
    private static double HighOf(double frequency) => Math.Clamp((frequency - 783.991) / (1318.510 - 783.991), 0.0, 1.0);

    /// <summary>Gets or sets ChucK's loop (STK 4, the flute of ChucK's flute.ck): the bore is sr / f - 2 and the DC blocker sits on the reflection
    /// instead of after the jet.</summary>
    public bool ChuckLoop { get; set; }

    /// <summary>Gets or sets legato: a note that starts while the breath is still on only changes the length of the bore.</summary>
    public bool Legato { get; set; }

    /// <summary>Gets or sets the glide in samples: the bore takes that long to reach the length of a new note while the breath is on (0: at once).</summary>
    public int GlideSamples { get; set; }

    // the ratio the preset's table gives a frequency: the cents of the two nearest points, interpolated in Hz, held at both ends
    private double TuneOf(double frequency)
    {
        if (TuneTable is not { Length: >= 2 } t) return 1.0;
        double cents = t[1];
        if (frequency >= t[^2]) cents = t[^1];
        else
        {
            for (int i = 0; i + 2 < t.Length; i += 2)
            {
                if (frequency >= t[i] && frequency < t[i + 2]) cents = t[i + 1] + ((t[i + 3] - t[i + 1]) * (frequency - t[i]) / (t[i + 2] - t[i]));
            }
        }

        return StkMath.Pow(2.0, cents / 1200.0);
    }

    public void SetJetDelay(double ratio)
    {
        jetRatio = ratio;
        jetNow = jetBase * ratio;
        jetTo = jetNow;
        jetStep = 0.0;
        jetDelay.SetDelay(jetNow);
    }

    /// <summary>The part of the bore's wave that goes back into the jet (STK 0.5).</summary>
    public void SetJetReflection(double coefficient) => jetReflection = coefficient;

    /// <summary>The part of the bore's wave that the open end sends back (STK 0.5).</summary>
    public void SetEndReflection(double coefficient) => endReflection = coefficient;

    /// <summary>The breath level after the attack (STK 0.8); decay and release times stay 10 ms, as ChucK's pressure control sets them.</summary>
    public void SetBreathSustain(double level) => adsr.SetAllTimes(0.005, 0.01, level, 0.010);

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        adsr.SetAttackRate(rate);
        maxPressure = amplitude / 0.8;
        adsr.KeyOn();
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void SetPressure(double value) => adsr.SetTarget(value);

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        highTo = HighOf(frequency);
        released = false;
        if (Legato && adsr.Value > 0.0)
        {
            adsr.Hold();
            return;
        }

        highNow = highTo;
        noiseAge = 0;
        speakAge = 0;
        if (PrimeLevel > 0.0)
        {
            primePeriod = sampleRate / frequency;
            primeLength = (int)Math.Ceiling(2.0 * boreDelayValue);
            primeAge = 0;
        }
        StartBlowing(1.1 + (amplitude * 0.20), AttackSamples > 0 ? 1.0 / AttackSamples : amplitude * 0.02);
        if (BlowToSustain && AttackSamples > 0)
        {
            adsr.Hold();
            adsr.SetAttackRate(adsr.SustainLevel / AttackSamples);
        }

        outputGain = amplitude + 0.001;
    }

    public void NoteOff(double amplitude)
    {
        released = true;
        StopBlowing(amplitude * 0.02);
    }

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: SetJetDelay(0.08 + (0.48 * normalized)); break;
            case 4: NoiseGain = normalized * 0.4; break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.4; break;
            case 128: adsr.SetTarget(normalized); break;
        }
    }

    public double Tick()
    {
        if (glideLeft > 0)
        {
            glideLeft--;
            boreNow = glideLeft == 0 ? boreTo : boreNow + boreStep;
            jetNow = glideLeft == 0 ? jetTo : jetNow + jetStep;
            boreDelay.SetDelay(boreNow);
            jetDelay.SetDelay(jetNow);
        }

        double noiseWeight = 1.0;
        if (NoiseDelaySamples > 0 || NoiseFadeSamples > 0)
        {
            if (NoiseDelaySamples > 0) noiseWeight = Math.Clamp((noiseAge - NoiseDelaySamples) / (double)NoiseDelaySamples, 0.0, 1.0);
            if (NoiseFadeSamples > 0) noiseWeight *= Math.Max(0.0, 1.0 - (noiseAge / (double)NoiseFadeSamples));
            if (noiseAge < Math.Max(2 * NoiseDelaySamples, NoiseFadeSamples)) noiseAge++;
        }

        double breathPressure = maxPressure * adsr.Tick();
        highNow += (highTo - highNow) * 0.005;   // a legato step moves there in about 5 ms, as the damping does
        breathPressure *= 1.0 + (highNow * (HighBreath - 1.0));
        breathPressure += breathPressure * ((NoiseGain * noiseWeight * random.Noise()) + (VibratoGain * vibrato.Tick()));
        double temp = -filter.Tick(boreDelay.Last);
        if (ChuckLoop) temp = dcBlock.Tick(temp);
        dampNow += ((released ? ReleaseDamp : 1.0) - dampNow) * 0.005;
        double damp = dampNow;
        double jet = jetReflection + (highNow * HighReflection), reflection = jet;
        // after a note-off the two reflections add up to what they do on a low note
        if (released && HighReflection > 0.0) damp *= (jetReflection + endReflection) / (jet + endReflection);
        if (speakAge < SpeakSamples)
        {
            reflection += (SpeakReflection - jet) * (1.0 - (speakAge / (double)SpeakSamples));
            speakAge++;
        }

        double pressureDiff = breathPressure - (reflection * damp * temp);
        pressureDiff = jetDelay.Tick(pressureDiff);
        pressureDiff = (ChuckLoop ? StkTables.Jet(pressureDiff) : dcBlock.Tick(StkTables.Jet(pressureDiff))) + (endReflection * damp * temp);
        if (primeAge < primeLength)
        {
            // the priming wave goes into the bore over two bore lengths, faded in and out (a triangle window), so nothing jumps
            double phase = primeAge / primePeriod;
            phase -= Math.Floor(phase);
            double window = 1.0 - Math.Abs((2.0 * primeAge / primeLength) - 1.0);
            pressureDiff += PrimeLevel * window * (phase < 0.5 ? (4.0 * phase) - 1.0 : 3.0 - (4.0 * phase));
            primeAge++;
        }

        double y = 0.3 * boreDelay.Tick(pressureDiff);
        return y * outputGain * OutputTrim;
    }
}

/// <summary>Saxofony: a reed on a conical bore of two delay lines, after Scavone.</summary>
internal sealed class StkSaxofony : IStkInstrument, IStkBreath, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayL delay0 = new(), delay1 = new();
    private readonly StkOneZero filter = new();
    private readonly StkEnvelope envelope = new();
    private readonly StkSineWave vibrato;
    private double outputGain, position, delay0Value, delay1Value, last;

    public StkSaxofony(int sampleRate, StkRandom random, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        vibrato = new StkSineWave(sampleRate);
        int nDelays = (int)(sampleRate / lowestFrequency);
        delay0.SetMaximumDelay(nDelays + 1);
        delay1.SetMaximumDelay(nDelays + 1);
        position = 0.2;
        ReedOffset = 0.7;
        ReedSlope = 0.3;
        vibrato.SetFrequency(5.735);
        outputGain = 0.3;
        NoiseGain = 0.2;
        VibratoGain = 0.1;
        SetFrequency(220.0);
        delay0.Clear();
        delay1.Clear();
        filter.Clear();
    }

    public double ReedOffset { get; private set; }

    public double ReedSlope { get; private set; }

    public double NoiseGain { get; private set; }

    public double VibratoGain { get; private set; }

    public double Position => position;

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        // exact: both delay lines are read one sample late (STK takes off one) (StkTuning)
        double delay = (sampleRate / frequency) - filter.PhaseDelay(frequency, sampleRate) - (Exact ? 2.0 : 1.0);
        delay0Value = (1.0 - position) * delay;
        delay1Value = position * delay;
        delay0.SetDelay(delay0Value);
        delay1.SetDelay(delay1Value);
    }

    public void SetBlowPosition(double value)
    {
        if (position == value) return;
        position = Math.Clamp(value, 0.0, 1.0);
        double total = delay0Value + delay1Value;
        delay0Value = (1.0 - position) * total;
        delay1Value = position * total;
        delay0.SetDelay(delay0Value);
        delay1.SetDelay(delay1Value);
    }

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        envelope.Rate = rate;
        envelope.SetTarget(amplitude);
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        envelope.Rate = rate;
        envelope.SetTarget(0.0);
    }

    public void SetPressure(double value) => envelope.SetValue(value);

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005);
        outputGain = amplitude + 0.001;
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.01);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: ReedSlope = 0.1 + (0.4 * normalized); break;
            case 4: NoiseGain = normalized * 0.4; break;
            case 29: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.5; break;
            case 128: envelope.SetValue(normalized); break;
            case 11: SetBlowPosition(normalized); break;
            case 26: ReedOffset = 0.4 + (normalized * 0.6); break;
        }
    }

    public double Tick()
    {
        double breathPressure = envelope.Tick();
        breathPressure += breathPressure * NoiseGain * random.Noise();
        breathPressure += breathPressure * VibratoGain * vibrato.Tick();
        double temp = -0.95 * filter.Tick(delay0.Last);
        last = temp - delay1.Last;
        double pressureDiff = breathPressure - last;
        delay1.Tick(temp);
        delay0.Tick(breathPressure - (pressureDiff * StkTables.Reed(ReedOffset, ReedSlope, pressureDiff)) - temp);
        last *= outputGain;
        return last;
    }
}

/// <summary>Brass: a lip (BiQuad resonance) on a bore with a slide (DelayA), after Cook.</summary>
internal sealed class StkBrass : IStkInstrument, IStkBreath
{
    private const double LipGain = 0.03;
    private readonly int sampleRate;
    private readonly StkDelayA delayLine = new();
    private readonly StkBiQuad lipFilter = new();
    private readonly StkPoleZero dcBlock = new();
    private readonly StkAdsr adsr;
    private readonly StkSineWave vibrato;
    private double lipTarget, slideTarget, maxPressure;

    public StkBrass(int sampleRate, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        adsr = new StkAdsr(sampleRate);
        vibrato = new StkSineWave(sampleRate);
        int nDelays = (int)(sampleRate / lowestFrequency);
        delayLine.SetMaximumDelay(nDelays + 1);
        dcBlock.SetBlockZero();
        adsr.SetAllTimes(0.005, 0.001, 1.0, 0.010);
        vibrato.SetFrequency(6.137);
        VibratoGain = 0.0;
        maxPressure = 0.0;
        lipTarget = 0.0;
        delayLine.Clear();
        dcBlock.Clear();
        SetFrequency(220.0);
    }

    public double VibratoGain { get; private set; }

    /// <summary>Gets the frequency the lip resonates at.</summary>
    public double Lip { get; private set; }

    /// <summary>Gets the delay of the slide in samples.</summary>
    public double Slide { get; private set; }

    public void SetFrequency(double frequency)
    {
        slideTarget = (sampleRate / frequency * 2.0) + 3.0;
        Slide = slideTarget;
        delayLine.SetDelay(slideTarget);
        lipTarget = frequency;
        SetLip(frequency);
    }

    public void SetLip(double frequency)
    {
        Lip = frequency;
        lipFilter.A2 = 0.997 * 0.997;
        lipFilter.A1 = -2.0 * 0.997 * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        lipFilter.B0 = 1.0;
        lipFilter.B1 = 0.0;
        lipFilter.B2 = 0.0;
    }

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        adsr.SetAttackRate(rate);
        maxPressure = amplitude;
        adsr.KeyOn();
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void SetPressure(double value) => adsr.SetTarget(value);

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(amplitude, amplitude * 0.001);
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.005);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: SetLip(lipTarget * StkMath.Pow(4.0, (2.0 * normalized) - 1.0)); break;
            case 4:
                Slide = slideTarget * (0.5 + normalized);
                delayLine.SetDelay(Slide);
                break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.4; break;
            case 128: adsr.SetTarget(normalized); break;
        }
    }

    public double Tick()
    {
        double breathPressure = maxPressure * adsr.Tick();
        breathPressure += VibratoGain * vibrato.Tick();
        double mouthPressure = 0.3 * breathPressure;
        double borePressure = 0.85 * delayLine.Last;
        double deltaPressure = mouthPressure - borePressure;
        deltaPressure = lipFilter.Tick(LipGain * deltaPressure);
        deltaPressure *= deltaPressure;
        if (deltaPressure > 1.0) deltaPressure = 1.0;
        double y = (deltaPressure * mouthPressure) + ((1.0 - deltaPressure) * borePressure);
        return delayLine.Tick(dcBlock.Tick(y));
    }
}

/// <summary>Recorder: a jet and a bore with radiation and viscous losses, after Verge and others (STK Recorder, Mathias Bredholt).</summary>
internal sealed class StkRecorder : IStkInstrument, IStkBreath
{
    private const double Rho = 1.2041, C0 = 343.21, Lc = 0.02, H1 = 0.001, H = 0.02, W = 4 * H1, Sp = H * H, Sm = W * H;
    private const double Din = 0.0030, Dout = 0.0063, Dm = Din + Dout, Dd = 0.0035, Bj = 0.4 * H1, B2 = Sp / (Rho * C0);
    private static readonly double Rp = Math.Sqrt(Sp / StkMath.Pi);
    private static readonly double[] BVisco = [0.83820223947141, -0.16888603248373, -0.64759781930259, 0.07424498608506];
    private static readonly double[] AVisco = [1.0, -0.33623476246554, -0.71257915055968, 0.14508304017256];
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayL pinDelay = new(), poutDelay = new(), jetDelay = new();
    private readonly StkIir radiationFilter = new(), viscoInFilter = new(), viscoOutFilter = new(), jetFilter = new(), turbFilter = new();
    private readonly StkSineWave vibrato;
    private readonly StkAdsr adsr;
    private readonly double[] bJet = new double[3], aJet = new double[3];
    private readonly double b1, b3, b4;
    private double maxPressure, outputGain, poutL, pout, poutm1, poutm2, pin, pinm1, pinm2;
    private double uj, ujm1, qj, qjm1, qjm2, q1, q1m1, qp, qpm1, pm;

    public StkRecorder(int sampleRate, StkRandom random)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        vibrato = new StkSineWave(sampleRate);
        adsr = new StkAdsr(sampleRate);
        VibratoGain = 0.0;
        NoiseGain = 0.2;
        Softness = 1.0;
        pinDelay.Tick(0);
        poutDelay.Tick(0);
        jetDelay.Tick(0);
        jetDelay.SetDelay(200);
        vibrato.SetFrequency(4);
        double t = 1.0 / sampleRate;
        b1 = Rho / (4.0 * StkMath.Pi * C0 * t * t);
        b3 = Dm * Sp / (t * Sm * C0);
        b4 = Rho * Dout / (Sm * t);
        double a = Rp * Rp / (4 * C0 * C0 * t * t);
        double b = 0.82 * Rp / (C0 * t);
        radiationFilter.SetCoefficients([1 + a - b, b - (2 * a), a], [a - b - 1, b - (2 * a), a]);
        viscoInFilter.SetCoefficients(BVisco, AVisco);
        viscoOutFilter.SetCoefficients(BVisco, AVisco);
        SetBreathCutoff(500);
        SetFrequency(880);
    }

    public double VibratoGain { get; private set; }

    public double NoiseGain { get; private set; }

    /// <summary>Gets psi, the softness of the jet.</summary>
    public double Softness { get; private set; }

    public double BreathCutoff { get; private set; }

    public void SetFrequency(double frequency)
    {
        double m = (sampleRate / frequency) - 4 - 3;
        pinDelay.SetDelay(m);
        poutDelay.SetDelay(m);
    }

    public void SetBreathCutoff(double hz)
    {
        BreathCutoff = hz;
        const double Q = 0.99;
        double r = 2.0 * StkMath.Sin(StkMath.Pi * hz / sampleRate);
        double q = 1.0 - (r * Q);
        turbFilter.SetCoefficients([r * r], [1.0, (r * r) - q - 1, q]);
    }

    public void StartBlowing(double amplitude, double rate)
    {
        adsr.SetAttackRate(rate);
        maxPressure = 35 * amplitude;
        adsr.KeyOn();
    }

    public void StopBlowing(double rate)
    {
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void SetPressure(double value) => maxPressure = 35.0 * value;

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(1.1 + (amplitude * 0.20), amplitude * 0.02);
        outputGain = amplitude / 40.0;
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.02);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: Softness = 2.0 * normalized; break;
            case 16: SetBreathCutoff(normalized * 2000); break;
            case 4: NoiseGain = normalized; break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.4; break;
            case 128: maxPressure = 35.0 * normalized; break;
        }
    }

    public double Tick()
    {
        pinm2 = pinm1;
        pinm1 = pin;
        pin = pinDelay.Last;
        poutm2 = poutm1;
        poutm1 = pout;
        poutL = poutDelay.Last;
        pin = viscoInFilter.Tick(pin);
        poutL = viscoOutFilter.Tick(poutL);
        double pf = maxPressure * adsr.Tick() * ((vibrato.Tick() * VibratoGain) + (1 - VibratoGain));
        double t = 1.0 / sampleRate;
        ujm1 = uj;
        uj = ujm1 + (t / (Rho * Lc) * (pf - pm - (0.5 * Rho * ujm1 * ujm1)));
        qjm2 = qjm1;
        qjm1 = qj;
        qj = H1 * H * uj;
        double ujSteady = Math.Max(Math.Sqrt(2 * pf / Rho), 0.1);
        double fcJet = 0.36 / W * ujSteady;
        double gJet = 0.002004 * EngineMathExp(-0.06046 * ujSteady);
        double rJet = 0.95 - (ujSteady * 0.015);
        double b0Jet = gJet * (1 - (rJet * rJet)) / 2;
        bJet[0] = b0Jet;
        bJet[1] = 0;
        bJet[2] = -b0Jet;
        aJet[0] = 1;
        aJet[1] = -2 * rJet * StkMath.Cos(2 * StkMath.Pi * fcJet * t);
        aJet[2] = rJet * rJet;
        jetFilter.SetCoefficients(bJet, aJet);
        double eta = jetFilter.Tick(jetDelay.Last);
        q1m1 = q1;
        q1 = Bj * H * uj * (1 + EngineMathTanh(eta / (Softness * Bj)));
        double pjd = -Rho * Dd / Sm * (q1 - q1m1) / t;
        int qpSign = qp < 0 ? -1 : qp > 0 ? 1 : 0;
        double pa = -0.5 * Rho * (qp / (0.6 * Sm)) * (qp / (0.6 * Sm)) * qpSign;
        double pt = turbFilter.Tick(NoiseGain * random.Noise() * 0.5 * Rho * uj * uj);
        double dp = pjd + pa + pt;
        pout = (((b3 - (b1 * B2) - 1) * pin)
            + (((2 * b1 * B2) - b3) * (pinm1 - poutm1))
            + (b1 * B2 * (poutm2 - pinm2))
            - (b1 * (qj - (2 * qjm1) + qjm2))
            + (b4 * (qj - qjm1)) + dp) / (1 - (b1 * B2) + b3);
        qpm1 = qp;
        qp = Sp / (Rho * C0) * (pout - pin);
        pm = pout + pin - dp + (Rho * Din / Sm * (qp - qpm1) / t);
        double q1d = q1 - (0.5 * Bj * H * uj);
        double vac = (2.0 / StkMath.Pi * qp / Sm) - (0.38 * q1d / Sm);
        jetDelay.Tick(vac);
        jetDelay.SetDelay(Math.Min(W / (0.6 * ujSteady * t), 200.0));
        double pinL = radiationFilter.Tick(poutL);
        poutDelay.Tick(pout);
        pinDelay.Tick(pinL);
        return outputGain * (pout + pin);
    }

    private static double EngineMathExp(double x) => Ample.Audio.Engine.EngineMath.Exp(x);

    private static double EngineMathTanh(double x) => Ample.Audio.Engine.EngineMath.Tanh(x);
}

/// <summary>BlowBotl: a jet blown over a bottle (a BiQuad resonance), after Cook.</summary>
internal sealed class StkBlowBotl : IStkInstrument, IStkBreath
{
    private const double BottleRadius = 0.999;
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkBiQuad resonator = new();
    private readonly StkPoleZero dcBlock = new();
    private readonly StkAdsr adsr;
    private readonly StkSineWave vibrato;
    private double maxPressure, outputGain, resonatorLast;

    public StkBlowBotl(int sampleRate, StkRandom random)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        adsr = new StkAdsr(sampleRate);
        vibrato = new StkSineWave(sampleRate);
        dcBlock.SetBlockZero();
        vibrato.SetFrequency(5.925);
        VibratoGain = 0.0;
        SetFrequency(500.0);
        adsr.SetAllTimes(0.005, 0.01, 0.8, 0.010);
        NoiseGain = 20.0;
        maxPressure = 0.0;
    }

    public double NoiseGain { get; private set; }

    public double VibratoGain { get; private set; }

    /// <summary>BiQuad::setResonance with normalize: b0 = 0.5 - 0.5 r^2, b2 = -b0.</summary>
    public void SetFrequency(double frequency)
    {
        resonator.A2 = BottleRadius * BottleRadius;
        resonator.A1 = -2.0 * BottleRadius * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        resonator.B0 = 0.5 - (0.5 * resonator.A2);
        resonator.B1 = 0.0;
        resonator.B2 = -resonator.B0;
    }

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        adsr.SetAttackRate(rate);
        maxPressure = amplitude;
        adsr.KeyOn();
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        adsr.SetReleaseRate(rate);
        adsr.KeyOff();
    }

    public void SetPressure(double value) => adsr.SetTarget(value);

    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(1.1 + (amplitude * 0.20), amplitude * 0.02);
        outputGain = amplitude + 0.001;
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.02);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 4: NoiseGain = normalized * 30.0; break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: VibratoGain = normalized * 0.4; break;
            case 128: adsr.SetTarget(normalized); break;
        }
    }

    public double Tick()
    {
        double breathPressure = maxPressure * adsr.Tick();
        breathPressure += VibratoGain * vibrato.Tick();
        double pressureDiff = breathPressure - resonatorLast;
        double randPressure = NoiseGain * random.Noise();
        randPressure *= breathPressure;
        randPressure *= 1.0 + pressureDiff;
        resonatorLast = resonator.Tick(breathPressure + randPressure - (StkTables.Jet(pressureDiff) * pressureDiff));
        return 0.2 * outputGain * dcBlock.Tick(pressureDiff);
    }
}

/// <summary>BlowHole: a clarinet with a tonehole and a register vent, after Scavone and Cook.</summary>
internal sealed class StkBlowHole : IStkInstrument, IStkBreath, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayL delay0 = new(), delay1 = new(), delay2 = new();
    private readonly StkOneZero filter = new();
    private readonly StkPoleZero tonehole = new(), vent = new();
    private readonly StkEnvelope envelope = new();
    private readonly StkSineWave vibrato;
    private readonly double scatter, thCoeff, rhGain, delay0Value, delay2Value;
    private double outputGain, vibratoGain;

    public StkBlowHole(int sampleRate, StkRandom random, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        vibrato = new StkSineWave(sampleRate);
        int nDelays = (int)(0.5 * sampleRate / lowestFrequency);
        delay0Value = 5.0 * sampleRate / 22050.0;
        delay0.SetDelay(delay0Value);
        delay1.SetMaximumDelay(nDelays + 1);
        delay2Value = 4.0 * sampleRate / 22050.0;
        delay2.SetDelay(delay2Value);
        ReedOffset = 0.7;
        ReedSlope = -0.3;
        double rb = 0.0075, rth = 0.003;
        scatter = -StkMath.Pow(rth, 2) / (StkMath.Pow(rth, 2) + (2 * StkMath.Pow(rb, 2)));
        double te = 1.4 * rth;
        thCoeff = ((te * 2 * sampleRate) - 347.23) / ((te * 2 * sampleRate) + 347.23);
        tonehole.A1 = -thCoeff;
        tonehole.B0 = thCoeff;
        tonehole.B1 = -1.0;
        double rRh = 0.0015;
        te = 1.4 * rRh;
        double xi = 0.0;
        double zeta = 347.23 + (2 * StkMath.Pi * StkMath.Pow(rb, 2) * xi / 1.1769);
        double psi = 2 * StkMath.Pi * StkMath.Pow(rb, 2) * te / (StkMath.Pi * StkMath.Pow(rRh, 2));
        double rhCoeff = (zeta - (2 * sampleRate * psi)) / (zeta + (2 * sampleRate * psi));
        rhGain = -347.23 / (zeta + (2 * sampleRate * psi));
        vent.A1 = rhCoeff;
        vent.B0 = 1.0;
        vent.B1 = 1.0;
        vent.Gain = 0.0;
        vibrato.SetFrequency(5.735);
        outputGain = 1.0;
        NoiseGain = 0.2;
        vibratoGain = 0.01;
        SetFrequency(220.0);
        delay0.Clear();
        delay1.Clear();
        delay2.Clear();
        filter.Tick(0.0);
        tonehole.Tick(0.0);
        vent.Tick(0.0);
    }

    public double ReedOffset { get; private set; }

    public double ReedSlope { get; private set; }

    public double NoiseGain { get; private set; }

    public double VentGain => vent.Gain;

    public double ToneholeCoefficient => tonehole.B0;

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        double delay = (sampleRate / frequency * 0.5) - 3.5;
        delay -= delay0Value + delay2Value;

        // exact: the open tonehole (the default) shortens the period by a measured number of samples (StkTuning)
        if (Exact) delay += 0.5 * StkTuning.BlowHoleOpen * sampleRate / 44100.0;
        delay1.SetDelay(delay);
    }

    public void SetVent(double value) => vent.Gain = value <= 0.0 ? 0.0 : value >= 1.0 ? rhGain : value * rhGain;

    public void SetTonehole(double value)
    {
        double coeff = value <= 0.0 ? 0.9995 : value >= 1.0 ? thCoeff : (value * (thCoeff - 0.9995)) + 0.9995;
        tonehole.A1 = -coeff;
        tonehole.B0 = coeff;
    }

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        envelope.Rate = rate;
        envelope.SetTarget(amplitude);
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        envelope.Rate = rate;
        envelope.SetTarget(0.0);
    }

    public void SetPressure(double value) => envelope.SetValue(value);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005);
        outputGain = amplitude + 0.001;
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.01);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: ReedSlope = -0.44 + (0.26 * normalized); break;
            case 4: NoiseGain = normalized * 0.4; break;
            case 11: SetTonehole(normalized); break;
            case 1: SetVent(normalized); break;
            case 128: envelope.SetValue(normalized); break;
        }
    }

    public double Tick()
    {
        double breathPressure = envelope.Tick();
        breathPressure += breathPressure * NoiseGain * random.Noise();
        breathPressure += breathPressure * vibratoGain * vibrato.Tick();
        double pressureDiff = delay0.Last - breathPressure;
        double pa = breathPressure + (pressureDiff * StkTables.Reed(ReedOffset, ReedSlope, pressureDiff));
        double pb = delay1.Last;
        vent.Tick(pa + pb);
        double y = delay0.Tick(vent.Last + pb);
        y *= outputGain;
        pa += vent.Last;
        pb = delay2.Last;
        double pth = tonehole.Last;
        double temp = scatter * (pa + pb - (2 * pth));
        delay2.Tick(filter.Tick(pa + temp) * -0.95);
        delay1.Tick(pb + temp);
        tonehole.Tick(pa + pb - pth + temp);
        return y;
    }
}

/// <summary>Whistle: a pea bouncing in a can (spheres), its distance to the fipple shaping a sine and noise, after Cook.</summary>
internal sealed class StkWhistle : IStkInstrument, IStkBreath
{
    private const int CanRadius = 100, PeaRadius = 30, BumpRadius = 5;
    private const double CanLoss = 0.97, Gravity = 20.0, TickSize = 0.004, EnvRate = 0.001;
    private readonly StkRandom random;
    private readonly StkOnePoleGain onepole = new();
    private readonly StkEnvelope envelope = new();
    private readonly StkSineWave sine;
    private double baseFrequency, subSample, subSampCount;
    private double peaX, peaY, peaZ, velX, velY, velZ;

    public StkWhistle(int sampleRate, StkRandom random)
    {
        this.random = random;
        sine = new StkSineWave(sampleRate);
        sine.SetFrequency(2800.0);
        onepole.SetPole(0.95);
        peaX = 0;
        peaY = CanRadius / 2;
        peaZ = 0;
        velX = 35;
        velY = 15;
        velZ = 0;
        envelope.Rate = EnvRate;
        envelope.SetTarget(1.0);
        FippleFreqMod = 0.5;
        FippleGainMod = 0.5;
        BlowFreqMod = 0.25;
        NoiseGain = 0.125;
        baseFrequency = 2000;
        subSample = 1;
        subSampCount = subSample;
    }

    public double NoiseGain { get; private set; }

    public double FippleFreqMod { get; private set; }

    public double FippleGainMod { get; private set; }

    public double BlowFreqMod { get; private set; }

    public void SetFrequency(double frequency) => baseFrequency = frequency * 4;

    public void StartBlowing(double amplitude, double rate)
    {
        if (amplitude <= 0.0 || rate <= 0.0) return;
        envelope.Rate = EnvRate;
        envelope.SetTarget(amplitude);
    }

    public void StopBlowing(double rate)
    {
        if (rate < 0.0) return;
        envelope.Rate = rate;
        envelope.SetTarget(0.0);
    }

    public void SetPressure(double value) => envelope.SetTarget(value * 2.0);

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(amplitude * 2.0, amplitude * 0.2);
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.02);

    public void ControlChange(int number, double value)
    {
        if (value is < 0.0 or > 128.0) return;
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 4: NoiseGain = 0.25 * normalized; break;
            case 11: FippleFreqMod = normalized; break;
            case 1: FippleGainMod = normalized; break;
            case 128: envelope.SetTarget(normalized * 2.0); break;
            case 2: BlowFreqMod = normalized * 0.5; break;
            case 64:
                subSample = (int)value;
                if (subSample < 1.0) subSample = 1;
                envelope.Rate = EnvRate / subSample;
                break;
        }
    }

    public double Tick()
    {
        double envOut = 0, temp, tempX, tempY;
        double gain = 0.5;
        if (--subSampCount <= 0)
        {
            subSampCount = subSample;
            temp = Length(peaX, peaY - (CanRadius - BumpRadius), peaZ) - BumpRadius;   // bumper.isInside(pea)
            envOut = envelope.Tick();
            if (temp < BumpRadius + PeaRadius)
            {
                tempX = envOut * TickSize * 2000 * random.Noise();
                tempY = -envOut * TickSize * 1000 * (1.0 + random.Noise());
                velX += tempX;
                velY += tempY;
                velZ += 0;
                Move();
            }

            double mod = Ample.Audio.Engine.EngineMath.Exp(-temp * 0.01);
            temp = onepole.Tick(mod);
            gain = (1.0 - (FippleGainMod * 0.5)) + (2.0 * FippleGainMod * temp);
            gain *= gain;
            double tempFreq = 1.0 + (FippleFreqMod * (0.25 - temp)) + (BlowFreqMod * (envOut - 1.0));
            tempFreq *= baseFrequency;
            sine.SetFrequency(tempFreq);
            temp = Length(peaX, peaY, peaZ) - CanRadius;   // can.isInside(pea)
            temp = -temp;
            if (temp < PeaRadius * 1.25)
            {
                double vx = velX, vy = velY;
                tempX = peaX;
                tempY = peaY;
                double phi = -StkMath.Atan2(tempY, tempX);
                double cosphi = StkMath.Cos(phi), sinphi = StkMath.Sin(phi);
                double temp1 = (cosphi * vx) - (sinphi * vy);
                double temp2 = (sinphi * vx) + (cosphi * vy);
                temp1 = -temp1;
                tempX = (cosphi * temp1) + (sinphi * temp2);
                tempY = (-sinphi * temp1) + (cosphi * temp2);
                velX = tempX;
                velY = tempY;
                velZ = 0;
                Move();
                velX = tempX * CanLoss;
                velY = tempY * CanLoss;
                velZ = 0;
                Move();
            }

            temp = Length(peaX, peaY, peaZ);
            if (temp > 0.01)
            {
                tempX = peaX;
                tempY = peaY;
                double phi = StkMath.Atan2(tempY, tempX);
                phi += 0.3 * temp / CanRadius;
                double cosphi = StkMath.Cos(phi), sinphi = StkMath.Sin(phi);
                tempX = 3.0 * temp * cosphi;
                tempY = 3.0 * temp * sinphi;
            }
            else
            {
                tempX = 0.0;
                tempY = 0.0;
            }

            temp = (0.9 + (0.1 * subSample * random.Noise())) * envOut * 0.6 * TickSize;
            velX += temp * tempX;
            velY += (temp * tempY) - (Gravity * TickSize);
            velZ += 0;
            Move();
        }

        temp = envOut * envOut * gain / 2;
        double soundMix = temp * (sine.Tick() + (NoiseGain * random.Noise()));
        return 0.20 * soundMix;
    }

    // Vector3D::getLength
    private static double Length(double x, double y, double z)
    {
        double t = x * x;
        t += y * y;
        t += z * z;
        return Math.Sqrt(t);
    }

    // Sphere::tick
    private void Move()
    {
        peaX += TickSize * velX;
        peaY += TickSize * velY;
        peaZ += TickSize * velZ;
    }
}
