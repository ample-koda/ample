// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/modal_engine.h, plaits/dsp/engine/modal_engine.cc, plaits/dsp/physical_modelling/modal_voice.h,
// plaits/dsp/physical_modelling/modal_voice.cc, plaits/dsp/physical_modelling/resonator.h,
// plaits/dsp/physical_modelling/resonator.cc.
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

/// <summary>
/// Modal resonator: 24 band-pass modes (the lite resonator of Rings) struck by an impulse, or fed with dust when no trigger is patched.
/// HARMONICS: the material (inharmonicity), TIMBRE: the brightness, MORPH: the decay. AUX: the excitation.
/// </summary>
internal sealed class ModalEngine : Engine
{
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize];
    private ModalVoice voice = null!;
    private float harmonicsLp;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        voice = new ModalVoice(random);
        harmonicsLp = 0.0f;
        Reset();
    }

    /// <inheritdoc/>
    public override void Reset() => voice.Init();

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        output.Clear();
        aux.Clear();
        StmDsp.OnePole(ref harmonicsLp, parameters.Harmonics, 0.01f);
        voice.Render(
            (parameters.Trigger & TriggerState.Unpatched) != 0, (parameters.Trigger & TriggerState.RisingEdge) != 0, parameters.Accent,
            PlaitsDsp.NoteToFrequency(parameters.Note), harmonicsLp, parameters.Timbre, parameters.Morph, tempBuffer.AsSpan(0, output.Length), output, aux);
    }
}

/// <summary>An excitation (impulse or dust, low-pass filtered) into a modal resonator.</summary>
internal sealed class ModalVoice(StmRandom random)
{
    private static readonly float[] One = [1.0f];
    private readonly ResonatorSvf excitationFilter = new(1);
    private readonly Resonator resonator = new();
    private readonly float[] cutoffs = new float[1];
    private readonly float[] qs = new float[1];

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        excitationFilter.Init();
        resonator.Init(0.015f, Resonator.MaxNumModes);
    }

    /// <summary>Renders a block, adding the resonator to <paramref name="output"/> and the excitation to <paramref name="aux"/>.</summary>
    public void Render(
        bool sustain, bool trigger, float accent, float f0, float structure, float brightness, float damping, Span<float> temp, Span<float> output,
        Span<float> aux)
    {
        int size = output.Length;
        float density = brightness * brightness;
        brightness += 0.25f * accent * (1.0f - brightness);
        damping += 0.25f * accent * (1.0f - damping);
        float range = sustain ? 36.0f : 60.0f;
        float f = sustain ? 4.0f * f0 : 2.0f * f0;
        float cutoff = MathF.Min(f * Units.SemitonesToRatio(((brightness * (2.0f - brightness)) - 0.5f) * range), 0.499f);
        float q = sustain ? 0.7f : 1.5f;
        if (sustain)
        {
            float dustF = 0.00005f + (0.99995f * density * density);
            for (int i = 0; i < size; i++) temp[i] = PlaitsDsp.Dust(random, dustF) * (4.0f - (dustF * 3.0f)) * accent;
        }
        else
        {
            temp.Clear();
            if (trigger)
            {
                float attenuation = 1.0f - (damping * 0.5f);
                float amplitude = (0.12f + (0.08f * accent)) * attenuation;
                temp[0] = amplitude * Units.SemitonesToRatio(cutoff * cutoff * 24.0f) / cutoff;
            }
        }

        cutoffs[0] = cutoff;
        qs[0] = q;
        excitationFilter.Process(FilterMode.LowPass, false, cutoffs, qs, One, temp, temp);
        for (int i = 0; i < size; i++) aux[i] += temp[i];
        resonator.Process(f0, structure, brightness, damping, temp, output);
    }
}

/// <summary>A batch of state variable filters fed by one input and summed.</summary>
internal sealed class ResonatorSvf(int batchSize)
{
    private readonly float[] state1 = new float[batchSize];
    private readonly float[] state2 = new float[batchSize];
    private readonly float[] g = new float[batchSize];
    private readonly float[] rPlusG = new float[batchSize];
    private readonly float[] h = new float[batchSize];

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        Array.Clear(state1);
        Array.Clear(state2);
    }

    /// <summary>Filters a block (low pass or band pass), writing or adding the weighted sum.</summary>
    public void Process(
        FilterMode mode, bool add, ReadOnlySpan<float> f, ReadOnlySpan<float> q, ReadOnlySpan<float> gain, ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < batchSize; i++)
        {
            g[i] = OnePole.Tan(FrequencyApproximation.Fast, f[i]);
            float r = 1.0f / q[i];
            h[i] = 1.0f / (1.0f + (r * g[i]) + (g[i] * g[i]));
            rPlusG[i] = r + g[i];
        }

        bool lowPass = mode == FilterMode.LowPass;
        for (int n = 0; n < input.Length; n++)
        {
            float sIn = input[n];
            float sOut = 0.0f;
            for (int i = 0; i < batchSize; i++)
            {
                float hp = (sIn - (rPlusG[i] * state1[i]) - state2[i]) * h[i];
                float bp = (g[i] * hp) + state1[i];
                state1[i] = (g[i] * hp) + bp;
                float lp = (g[i] * bp) + state2[i];
                state2[i] = (g[i] * bp) + lp;
                sOut += gain[i] * (lowPass ? lp : bp);
            }

            if (add) output[n] += sOut;
            else output[n] = sOut;
        }
    }
}

/// <summary>A bank of up to 24 modes with stretched (inharmonic) frequencies, as in Rings.</summary>
internal sealed class Resonator
{
    /// <summary>The number of modes.</summary>
    public const int MaxNumModes = 24;

    private const int ModeBatchSize = 4;
    private readonly float[] modeAmplitude = new float[MaxNumModes];
    private readonly ResonatorSvf[] modeFilters = new ResonatorSvf[MaxNumModes / ModeBatchSize];
    private readonly float[] modeQ = new float[ModeBatchSize];
    private readonly float[] modeF = new float[ModeBatchSize];
    private readonly float[] modeA = new float[ModeBatchSize];
    private int resolution;

    /// <summary>Makes the batches.</summary>
    public Resonator()
    {
        for (int i = 0; i < modeFilters.Length; i++) modeFilters[i] = new ResonatorSvf(ModeBatchSize);
    }

    /// <summary>Sets the amplitudes of the modes from the excitation position and clears the filters.</summary>
    public void Init(float position, int res)
    {
        resolution = Math.Min(res, MaxNumModes);
        CosineOscillator amplitudes = new();
        amplitudes.Init(false, position);
        for (int i = 0; i < res; i++) modeAmplitude[i] = amplitudes.Next() * 0.25f;
        foreach (ResonatorSvf f in modeFilters) f.Init();
    }

    private static float NthHarmonicCompensation(int n, float stiffness)
    {
        float stretchFactor = 1.0f;
        for (int i = 0; i < n - 1; i++)
        {
            stretchFactor += stiffness;
            stiffness *= stiffness < 0.0f ? 0.93f : 0.98f;
        }

        return 1.0f / stretchFactor;
    }

    /// <summary>Adds the response of the modes to <paramref name="output"/>.</summary>
    public void Process(float f0, float structure, float brightness, float damping, ReadOnlySpan<float> input, Span<float> output)
    {
        float stiffness = StmDsp.Interpolate(PlaitsTables.Stiffness, structure, 64.0f);
        f0 *= NthHarmonicCompensation(3, stiffness);
        float harmonic = f0;
        float stretchFactor = 1.0f;
        float qSqrt = Units.SemitonesToRatio(damping * 79.7f);
        float q = 500.0f * qSqrt * qSqrt;
        brightness *= 1.0f - (structure * 0.3f);
        brightness *= 1.0f - (damping * 0.3f);
        float qLoss = (brightness * (2.0f - brightness) * 0.85f) + 0.15f;
        int batchCounter = 0;
        int batch = 0;
        for (int i = 0; i < resolution; i++)
        {
            float modeFrequency = harmonic * stretchFactor;
            if (modeFrequency >= 0.499f) modeFrequency = 0.499f;
            float modeAttenuation = 1.0f - (modeFrequency * 2.0f);
            modeF[batchCounter] = modeFrequency;
            modeQ[batchCounter] = 1.0f + (modeFrequency * q);
            modeA[batchCounter] = modeAmplitude[i] * modeAttenuation;
            ++batchCounter;
            if (batchCounter == ModeBatchSize)
            {
                batchCounter = 0;
                modeFilters[batch++].Process(FilterMode.BandPass, true, modeF, modeQ, modeA, input, output);
            }

            stretchFactor += stiffness;
            stiffness *= stiffness < 0.0f ? 0.93f : 0.98f;
            harmonic += f0;
            q *= qLoss;
        }
    }
}
