// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/envelope.h, plaits/dsp/fx/low_pass_gate.h.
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

/// <summary>The envelope of the internal low pass gate: a vactrol model that gives a gain, a cutoff and a high-frequency bleed.</summary>
internal sealed class LpgEnvelope
{
    private float vactrolState;
    private bool rampUp;

    /// <summary>Gets the gain.</summary>
    public float Gain { get; private set; }

    /// <summary>Gets the cutoff over the rate.</summary>
    public float Frequency { get; private set; }

    /// <summary>Gets the high-frequency bleed.</summary>
    public float HfBleed { get; private set; }

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        vactrolState = 0.0f;
        Gain = 1.0f;
        Frequency = 0.5f;
        HfBleed = 0.0f;
        rampUp = false;
    }

    /// <summary>Starts the attack of a ping.</summary>
    public void Trigger() => rampUp = true;

    /// <summary>A ping: ramps up by <paramref name="attack"/> per block to 1, then decays.</summary>
    public void ProcessPing(float attack, float shortDecay, float decayTail, float hf)
    {
        if (rampUp)
        {
            vactrolState += attack;
            if (vactrolState >= 1.0f)
            {
                vactrolState = 1.0f;
                rampUp = false;
            }
        }

        ProcessLp(rampUp ? vactrolState : 0.0f, shortDecay, decayTail, hf);
    }

    /// <summary>Follows a level.</summary>
    public void ProcessLp(float level, float shortDecay, float decayTail, float hf)
    {
        float vactrolInput = level;
        float vactrolError = vactrolInput - vactrolState;
        float vactrolState2 = vactrolState * vactrolState;
        float vactrolState4 = vactrolState2 * vactrolState2;
        float tail = 1.0f - vactrolState;
        float tail2 = tail * tail;
        float vactrolCoefficient = vactrolError > 0.0f ? 0.6f : shortDecay + ((1.0f - vactrolState4) * decayTail);
        vactrolState += vactrolCoefficient * vactrolError;
        Gain = vactrolState;
        Frequency = 0.003f + (0.3f * vactrolState4) + (hf * 0.04f);
        HfBleed = (tail2 + ((1.0f - tail2) * hf)) * hf * hf;
    }
}

/// <summary>A decay envelope: 1 on a trigger, then multiplied by 1 - decay each block.</summary>
internal sealed class DecayEnvelope
{
    /// <summary>Gets the value.</summary>
    public float Value { get; private set; }

    /// <summary>Clears the value.</summary>
    public void Init() => Value = 0.0f;

    /// <summary>Sets the value to 1.</summary>
    public void Trigger() => Value = 1.0f;

    /// <summary>One block of decay.</summary>
    public void Process(float decay) => Value *= 1.0f - decay;
}

/// <summary>An approximate low pass gate: a gain and a resonant low pass with some of the unfiltered signal bled in.</summary>
internal sealed class LowPassGate
{
    private readonly Svf filter = new();
    private float previousGain;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        previousGain = 0.0f;
        filter.Init();
    }

    /// <summary>Processes a block in place.</summary>
    public void Process(float gain, float frequency, float hfBleed, Span<float> inOut)
    {
        ParameterInterpolator gainModulation = new(ref previousGain, gain, inOut.Length);
        filter.SetFQ(FrequencyApproximation.Dirty, frequency, 0.4f);
        for (int i = 0; i < inOut.Length; i++)
        {
            float s = inOut[i] * gainModulation.Next();
            float lp = filter.Process(FilterMode.LowPass, s);
            inOut[i] = lp + ((s - lp) * hfBleed);
        }
    }

    /// <summary>Processes a block into 16-bit samples, as the codec output of the module.</summary>
    public void Process(float gain, float frequency, float hfBleed, ReadOnlySpan<float> input, Span<short> output)
    {
        ParameterInterpolator gainModulation = new(ref previousGain, gain, input.Length);
        filter.SetFQ(FrequencyApproximation.Dirty, frequency, 0.4f);
        for (int i = 0; i < input.Length; i++)
        {
            float s = input[i] * gainModulation.Next();
            float lp = filter.Process(FilterMode.LowPass, s);
            output[i] = (short)StmDsp.Clip16(1 + (int)(lp + ((s - lp) * hfBleed)));
        }
    }
}
