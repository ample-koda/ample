// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/oscillator/grainlet_oscillator.h, plaits/dsp/oscillator/z_oscillator.h.
// A modification; not endorsed by the author.
//
// Copyright 2016 Emilie Gillet.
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
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Plaits;

/// <summary>A phase-distorted single cycle sine (the carrier) times a sine (the formant), reset by the carrier: the grainlets of the grain engine.</summary>
internal sealed class GrainletOscillator
{
    private float carrierPhase, formantPhase, nextSample, carrierFrequency, formantFrequency, carrierShape, carrierBleed;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        carrierPhase = formantPhase = nextSample = 0.0f;
        carrierFrequency = formantFrequency = carrierShape = carrierBleed = 0.0f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float carrierF, float formantF, float shape, float bleed, Span<float> output)
    {
        int size = output.Length;
        if (carrierF >= PlaitsDsp.MaxFrequency * 0.5f) carrierF = PlaitsDsp.MaxFrequency * 0.5f;
        if (formantF >= PlaitsDsp.MaxFrequency) formantF = PlaitsDsp.MaxFrequency;
        ParameterInterpolator carrierFm = new(ref carrierFrequency, carrierF, size);
        ParameterInterpolator formantFm = new(ref formantFrequency, formantF, size);
        ParameterInterpolator shapeM = new(ref carrierShape, shape, size);
        ParameterInterpolator bleedM = new(ref carrierBleed, bleed, size);
        float next = nextSample;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float f0 = carrierFm.Next();
            float f1 = formantFm.Next();
            carrierPhase += f0;
            if (carrierPhase >= 1.0f)
            {
                carrierPhase -= 1.0f;
                float resetTime = carrierPhase / f0;
                float before = Grainlet(1.0f, formantPhase + ((1.0f - resetTime) * f1), shapeM.Subsample(1.0f - resetTime), bleedM.Subsample(1.0f - resetTime));
                float after = Grainlet(0.0f, 0.0f, shapeM.Subsample(1.0f), bleedM.Subsample(1.0f));
                float discontinuity = after - before;
                thisSample += discontinuity * Polyblep.ThisBlepSample(resetTime);
                next += discontinuity * Polyblep.NextBlepSample(resetTime);
                formantPhase = resetTime * f1;
            }
            else
            {
                formantPhase += f1;
                if (formantPhase >= 1.0f) formantPhase -= 1.0f;
            }

            next += Grainlet(carrierPhase, formantPhase, shapeM.Next(), bleedM.Next());
            output[n] = thisSample;
        }

        nextSample = next;
    }

    private static float Carrier(float phase, float shape)
    {
        shape *= 3.0f;
        int shapeIntegral = (int)shape;
        float shapeFractional = shape - shapeIntegral;
        float t = 1.0f - shapeFractional;
        if (shapeIntegral == 0)
        {
            phase *= 1.0f + (t * t * t * 15.0f);
            if (phase >= 1.0f) phase = 1.0f;
            phase += 0.75f;
        }
        else if (shapeIntegral == 1)
        {
            float breakpoint = 0.001f + (0.499f * t * t * t);
            phase = phase < breakpoint ? phase * (0.5f / breakpoint) : 0.5f + ((phase - breakpoint) * 0.5f / (1.0f - breakpoint));
            phase += 0.75f;
        }
        else
        {
            t = 1.0f - t;
            phase = 0.25f + (phase * (0.5f + (t * t * t * 14.5f)));
            if (phase >= 0.75f) phase = 0.75f;
        }

        return (PlaitsDsp.Sine(phase) + 1.0f) * 0.25f;
    }

    private static float Grainlet(float carrierPhase, float formantPhase, float shape, float bleed)
    {
        float carrier = Carrier(carrierPhase, shape);
        float formant = PlaitsDsp.Sine(formantPhase);
        return carrier * (formant + bleed) / (1.0f + bleed);
    }
}

/// <summary>A sine formant windowed by a carrier and reset twice per period: the Z synthesis of the grain engine's AUX.</summary>
internal sealed class ZOscillator
{
    private float carrierPhase, discontinuityPhase, formantPhase, nextSample, carrierFrequency, formantFrequency, carrierShape, modeState;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        carrierPhase = discontinuityPhase = formantPhase = nextSample = 0.0f;
        carrierFrequency = formantFrequency = carrierShape = modeState = 0.0f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float carrierF, float formantF, float shape, float mode, Span<float> output)
    {
        int size = output.Length;
        if (carrierF >= PlaitsDsp.MaxFrequency * 0.5f) carrierF = PlaitsDsp.MaxFrequency * 0.5f;
        if (formantF >= PlaitsDsp.MaxFrequency) formantF = PlaitsDsp.MaxFrequency;
        ParameterInterpolator carrierFm = new(ref carrierFrequency, carrierF, size);
        ParameterInterpolator formantFm = new(ref formantFrequency, formantF, size);
        ParameterInterpolator shapeM = new(ref carrierShape, shape, size);
        ParameterInterpolator modeM = new(ref modeState, mode, size);
        float next = nextSample;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float f0 = carrierFm.Next();
            float f1 = formantFm.Next();
            discontinuityPhase += 2.0f * f0;
            carrierPhase += f0;
            if (discontinuityPhase >= 1.0f)
            {
                discontinuityPhase -= 1.0f;
                float resetTime = discontinuityPhase / (2.0f * f0);
                float before = Z(
                    carrierPhase >= 1.0f ? 1.0f : 0.5f, 1.0f, formantPhase + ((1.0f - resetTime) * f1), shapeM.Subsample(1.0f - resetTime),
                    modeM.Subsample(1.0f - resetTime));
                float after = Z(carrierPhase >= 1.0f ? 0.0f : 0.5f, 0.0f, 0.0f, shapeM.Subsample(1.0f), modeM.Subsample(1.0f));
                float discontinuity = after - before;
                thisSample += discontinuity * Polyblep.ThisBlepSample(resetTime);
                next += discontinuity * Polyblep.NextBlepSample(resetTime);
                formantPhase = resetTime * f1;
                if (carrierPhase > 1.0f) carrierPhase = discontinuityPhase * 0.5f;
            }
            else
            {
                formantPhase += f1;
                if (formantPhase >= 1.0f) formantPhase -= 1.0f;
            }

            if (carrierPhase >= 1.0f) carrierPhase -= 1.0f;
            next += Z(carrierPhase, discontinuityPhase, formantPhase, shapeM.Next(), modeM.Next());
            output[n] = thisSample;
        }

        nextSample = next;
    }

    private static float Z(float c, float d, float f, float shape, float mode)
    {
        float rampDown = 0.5f * (1.0f + PlaitsDsp.Sine((0.5f * d) + 0.25f));
        float offset;
        float phaseShift;
        if (mode < 0.333f)
        {
            offset = 1.0f;
            phaseShift = 0.25f + (mode * 1.50f);
        }
        else if (mode < 0.666f)
        {
            phaseShift = 0.7495f - ((mode - 0.33f) * 0.75f);
            offset = -PlaitsDsp.Sine(phaseShift);
        }
        else
        {
            phaseShift = 0.7495f - ((mode - 0.33f) * 0.75f);
            offset = 0.001f;
        }

        float discontinuity = PlaitsDsp.Sine(f + phaseShift);
        float contour;
        if (shape < 0.5f)
        {
            shape *= 2.0f;
            if (c >= 0.5f) rampDown *= shape;
            contour = 1.0f + ((PlaitsDsp.Sine(c + 0.25f) - 1.0f) * shape);
        }
        else
        {
            contour = PlaitsDsp.Sine(c + (shape * 0.5f));
        }

        return ((rampDown * (offset + discontinuity)) - offset) * contour;
    }
}
