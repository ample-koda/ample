// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Clarinet.h, Clarinet.cpp, ReedTable.h, Instrmnt.h.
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

/// <summary>An instrument of STK as the Voicer plays it.</summary>
internal interface IStkInstrument
{
    void NoteOn(double frequency, double amplitude);

    void NoteOff(double amplitude);

    void ControlChange(int number, double value);

    double Tick();
}

/// <summary>An instrument blown with a breath pressure (control 128 holds it; startBlowing sets a target and a rate).</summary>
internal interface IStkBreath
{
    void StartBlowing(double amplitude, double rate);

    void SetPressure(double value);
}

/// <summary>Clarinet: a reed (ReedTable) on a waveguide (DelayL) with a one-zero loss, breath from an envelope with noise and vibrato.</summary>
internal sealed class StkClarinet : IStkInstrument, IStkBreath
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayL delayLine = new();
    private readonly StkOneZero filter = new();
    private readonly StkEnvelope envelope = new();
    private readonly StkSineWave vibrato;
    private double outputGain, noiseGain, vibratoGain;

    public StkClarinet(int sampleRate, StkRandom random, double lowestFrequency = 8.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        vibrato = new StkSineWave(sampleRate);
        int nDelays = (int)(0.5 * sampleRate / lowestFrequency);
        delayLine.SetMaximumDelay(nDelays + 1);
        ReedOffset = 0.7;
        ReedSlope = -0.3;
        vibrato.SetFrequency(5.735);
        outputGain = 1.0;
        noiseGain = 0.2;
        vibratoGain = 0.1;
        SetFrequency(220.0);
        delayLine.Clear();
        filter.Tick(0.0);
    }

    public double ReedOffset { get; set; }

    public double ReedSlope { get; set; }

    public double NoiseGain => noiseGain;

    public double VibratoGain => vibratoGain;

    /// <summary>Gets the breath pressure the envelope holds now.</summary>
    public double Pressure => envelope.Value;

    public void SetFrequency(double frequency)
    {
        double delay = (sampleRate / frequency * 0.5) - filter.PhaseDelay(frequency, sampleRate) - 1.0;
        delayLine.SetDelay(delay);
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

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        StartBlowing(0.55 + (amplitude * 0.30), amplitude * 0.005);
        outputGain = amplitude + 0.001;
    }

    public void NoteOff(double amplitude) => StopBlowing(amplitude * 0.01);

    public void ControlChange(int number, double value)
    {
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 2: ReedSlope = -0.44 + (0.26 * normalized); break;
            case 4: noiseGain = normalized * 0.4; break;
            case 11: vibrato.SetFrequency(normalized * 12.0); break;
            case 1: vibratoGain = normalized * 0.5; break;
            case 128: envelope.SetValue(normalized); break;
        }
    }

    /// <summary>Sets the vibrato rate in Hz (control 11 is 0..12 Hz).</summary>
    public void SetVibratoFrequency(double hz) => vibrato.SetFrequency(hz);

    /// <summary>Holds the breath pressure at a value (control 128 without its 1/128 step).</summary>
    public void SetPressure(double value) => envelope.SetValue(value);

    public double Tick()
    {
        double breathPressure = envelope.Tick();
        breathPressure += breathPressure * noiseGain * random.Noise();
        breathPressure += breathPressure * vibratoGain * vibrato.Tick();
        double pressureDiff = -0.95 * filter.Tick(delayLine.Last);
        pressureDiff -= breathPressure;
        double reed = ReedOffset + (ReedSlope * pressureDiff);
        if (reed > 1.0) reed = 1.0;
        if (reed < -1.0) reed = -1.0;
        double y = delayLine.Tick(breathPressure + (pressureDiff * reed));
        return y * outputGain;
    }
}
