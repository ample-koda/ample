// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// StifKarp.h, StifKarp.cpp.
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

/// <summary>StifKarp: a plucked string (Karplus-Strong) with four allpass biquads for stiffness and a comb for the pickup position.</summary>
internal sealed class StkStifKarp : IStkInstrument, IStkTuned
{
    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly StkDelayA delayLine = new();
    private readonly StkDelayL combDelay = new();
    private readonly StkOneZero filter = new();
    private readonly StkBiQuad[] biquads = [new(), new(), new(), new()];
    private double loopGain, lastFrequency, lastLength, pluckAmplitude;

    public StkStifKarp(int sampleRate, StkRandom random, double lowestFrequency = 10.0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        int nDelays = (int)(sampleRate / lowestFrequency);
        delayLine.SetMaximumDelay(nDelays + 1);
        combDelay.SetMaximumDelay(nDelays + 1);
        pluckAmplitude = 0.3;
        PickupPosition = 0.4;
        Stretching = 0.9999;
        BaseLoopGain = 0.995;
        loopGain = 0.999;
        delayLine.Clear();
        combDelay.Clear();
        filter.Clear();
        SetFrequency(220.0);
    }

    public double PickupPosition { get; private set; }

    public double Stretching { get; private set; }

    public double BaseLoopGain { get; private set; }

    public double LoopGain => loopGain;

    /// <inheritdoc/>
    public bool Exact { get; set; }

    public void SetFrequency(double frequency)
    {
        lastFrequency = frequency;
        lastLength = sampleRate / lastFrequency;
        double delay = lastLength - 0.5;
        delayLine.SetDelay(delay);
        loopGain = BaseLoopGain + (frequency * 0.000005);
        if (loopGain >= 1.0) loopGain = 0.99999;
        SetStretch(Stretching);
        combDelay.SetDelay(0.5 * PickupPosition * lastLength);
    }

    public void SetStretch(double stretch)
    {
        Stretching = stretch;
        double freq = lastFrequency * 2.0;
        double dFreq = ((0.5 * sampleRate) - freq) * 0.25;
        double temp = 0.5 + (stretch * 0.5);
        if (temp > 0.99999) temp = 0.99999;
        for (int i = 0; i < 4; i++)
        {
            double coefficient = temp * temp;
            biquads[i].A2 = coefficient;
            biquads[i].B0 = coefficient;
            biquads[i].B2 = 1.0;
            coefficient = -2.0 * temp * StkMath.Cos(StkMath.TwoPi * freq / sampleRate);
            biquads[i].A1 = coefficient;
            biquads[i].B1 = coefficient;
            freq += dFreq;
        }

        if (Exact) ExactDelay();
    }

    // exact: the loop is read one sample late, and the loss filter and the four stiffness allpasses delay the note (StkTuning)
    private void ExactDelay()
    {
        double delay = lastLength - 1.0 - filter.PhaseDelay(lastFrequency, sampleRate);
        foreach (StkBiQuad q in biquads)
        {
            delay -= StkPhase.Delay([q.B0, q.B1, q.B2], [1.0, q.A1, q.A2], 1.0, lastFrequency, sampleRate);
        }

        delayLine.SetDelay(delay);
    }

    public void SetPickupPosition(double position)
    {
        if (position < 0.0 || position > 1.0) return;
        PickupPosition = position;
        combDelay.SetDelay(0.5 * PickupPosition * lastLength);
    }

    public void SetBaseLoopGain(double gain)
    {
        BaseLoopGain = gain;
        loopGain = BaseLoopGain + (lastFrequency * 0.000005);
        if (loopGain > 0.99999) loopGain = 0.99999;
    }

    public void Pluck(double amplitude)
    {
        if (amplitude < 0.0 || amplitude > 1.0) return;
        pluckAmplitude = amplitude;
        for (ulong i = 0; i < lastLength; i++)
        {
            delayLine.Tick((delayLine.Last * 0.6) + (0.4 * random.Noise() * pluckAmplitude));
        }
    }

    public void NoteOn(double frequency, double amplitude)
    {
        SetFrequency(frequency);
        Pluck(amplitude);
    }

    public void NoteOff(double amplitude)
    {
        if (amplitude < 0.0 || amplitude > 1.0) return;
        loopGain = (1.0 - amplitude) * 0.5;
    }

    public void ControlChange(int number, double value)
    {
        double normalized = value * StkMath.OneOver128;
        switch (number)
        {
            case 4: SetPickupPosition(normalized); break;
            case 11: SetBaseLoopGain(0.97 + (normalized * 0.03)); break;
            case 1: SetStretch(0.9 + (0.1 * (1.0 - normalized))); break;
        }
    }

    public double Tick()
    {
        double temp = delayLine.Last * loopGain;
        for (int i = 0; i < 4; i++) temp = biquads[i].Tick(temp);
        temp = filter.Tick(temp);
        double y = delayLine.Tick(temp);
        return y - combDelay.Tick(y);
    }
}
