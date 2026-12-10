// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/noise_engine.h, plaits/dsp/engine/noise_engine.cc, plaits/dsp/noise/clocked_noise.h,
// plaits/dsp/engine/particle_engine.h, plaits/dsp/engine/particle_engine.cc, plaits/dsp/noise/particle.h.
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
using System.Runtime.InteropServices;
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Plaits;

/// <summary>
/// Filtered noise: clocked noise through a low pass to high pass filter. HARMONICS: the filter type, TIMBRE: the clock frequency,
/// MORPH: the resonance. AUX: two band passes, the second at the note moved by HARMONICS.
/// </summary>
internal sealed class NoiseEngine : Engine
{
    private readonly ClockedNoise[] clockedNoise = new ClockedNoise[2];
    private readonly Svf lpHpFilter = new();
    private readonly Svf[] bpFilter = [new(), new()];
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize];
    private float previousF0, previousF1, previousQ, previousMode;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        clockedNoise[0] = new ClockedNoise(random);
        clockedNoise[1] = new ClockedNoise(random);
        clockedNoise[0].Init();
        clockedNoise[1].Init();
        lpHpFilter.Init();
        bpFilter[0].Init();
        bpFilter[1].Init();
        previousF0 = previousF1 = previousQ = previousMode = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0Target = PlaitsDsp.NoteToFrequency(parameters.Note);
        float f1Target = PlaitsDsp.NoteToFrequency(parameters.Note + (parameters.Harmonics * 48.0f) - 24.0f);
        float clockLowestNote = (parameters.Trigger & TriggerState.Unpatched) != 0 ? 0.0f : -24.0f;
        float clockF = PlaitsDsp.NoteToFrequency((parameters.Timbre * (128.0f - clockLowestNote)) + clockLowestNote);
        float qTarget = 0.5f * Units.SemitonesToRatio(parameters.Morph * 120.0f);
        bool sync = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        Span<float> temp = tempBuffer.AsSpan(0, size);
        clockedNoise[0].Render(sync, clockF, aux);
        clockedNoise[1].Render(sync, clockF * f1Target / f0Target, temp);
        ParameterInterpolator f0Modulation = new(ref previousF0, f0Target, size);
        ParameterInterpolator f1Modulation = new(ref previousF1, f1Target, size);
        ParameterInterpolator qModulation = new(ref previousQ, qTarget, size);
        ParameterInterpolator modeModulation = new(ref previousMode, parameters.Harmonics, size);
        for (int i = 0; i < size; i++)
        {
            float f0 = f0Modulation.Next();
            float f1 = f1Modulation.Next();
            float q = qModulation.Next();
            float gain = 1.0f / StmDsp.Sqrt((0.5f + q) * 40.0f * f0);
            lpHpFilter.SetFQ(FrequencyApproximation.Accurate, f0, q);
            bpFilter[0].SetFQ(FrequencyApproximation.Accurate, f0, q);
            bpFilter[1].SetFQ(FrequencyApproximation.Accurate, f1, q);
            float input1 = aux[i] * gain;
            float input2 = temp[i] * gain;
            lpHpFilter.ProcessMultimodeLpToHp(MemoryMarshal.CreateReadOnlySpan(ref input1, 1), output.Slice(i, 1), modeModulation.Next());
            aux[i] = bpFilter[0].Process(FilterMode.BandPass, input1) + bpFilter[1].Process(FilterMode.BandPass, input2);
        }
    }
}

/// <summary>Sample-and-hold noise at a clock rate, band-limited at the steps and crossfading to raw noise at high rates.</summary>
internal sealed class ClockedNoise(StmRandom random)
{
    private float phase, sample, nextSample, frequency;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        sample = 0.0f;
        nextSample = 0.0f;
        frequency = 0.001f;
    }

    /// <summary>Renders a block; <paramref name="sync"/> restarts the clock.</summary>
    public void Render(bool sync, float f, Span<float> output)
    {
        int size = output.Length;
        f = StmDsp.Constrain(f, 0.0f, 1.0f);
        ParameterInterpolator fm = new(ref frequency, f, size);
        float next = nextSample;
        float s = sample;
        if (sync) phase = 1.0f;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float fr = fm.Next();
            float rawSample = (random.GetFloat() * 2.0f) - 1.0f;
            float rawAmount = StmDsp.Constrain(4.0f * (fr - 0.25f), 0.0f, 1.0f);
            phase += fr;
            if (phase >= 1.0f)
            {
                phase -= 1.0f;
                float t = phase / fr;
                float newSample = rawSample;
                float discontinuity = newSample - s;
                thisSample += discontinuity * Polyblep.ThisBlepSample(t);
                next += discontinuity * Polyblep.NextBlepSample(t);
                s = newSample;
            }

            next += s;
            output[n] = thisSample + (rawAmount * (rawSample - thisSample));
        }

        nextSample = next;
        sample = s;
    }
}

/// <summary>
/// Particle noise: dust through six resonant band passes with random frequencies, then a diffuser. HARMONICS: the frequency
/// randomization, TIMBRE: the density, MORPH: the filter type (all-pass diffusion below the middle, resonance above). AUX: the raw dust.
/// </summary>
internal sealed class ParticleEngine : Engine
{
    private const int NumParticles = 6;
    private readonly Particle[] particles = new Particle[NumParticles];
    private readonly Diffuser diffuser = new();
    private readonly Svf postFilter = new();

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        for (int i = 0; i < NumParticles; i++)
        {
            particles[i] = new Particle(random);
            particles[i].Init();
        }

        diffuser.Init();
        postFilter.Init();
    }

    /// <inheritdoc/>
    public override void Reset() => diffuser.Reset();

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float densitySqrt = PlaitsDsp.NoteToFrequency(60.0f + (parameters.Timbre * parameters.Timbre * 72.0f));
        float density = densitySqrt * densitySqrt * (1.0f / NumParticles);
        float gain = 1.0f / density;
        float qSqrt = Units.SemitonesToRatio(parameters.Morph >= 0.5f ? (parameters.Morph - 0.5f) * 120.0f : 0.0f);
        float q = 0.5f + (qSqrt * qSqrt);
        float spread = 48.0f * parameters.Harmonics * parameters.Harmonics;
        float rawDiffusionSqrt = 2.0f * MathF.Abs(parameters.Morph - 0.5f);
        float rawDiffusion = rawDiffusionSqrt * rawDiffusionSqrt;
        float diffusion = parameters.Morph < 0.5f ? rawDiffusion : 0.0f;
        bool sync = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        output.Clear();
        aux.Clear();
        for (int i = 0; i < NumParticles; i++) particles[i].Render(sync, density, gain, f0, spread, q, output, aux);
        postFilter.SetFQ(FrequencyApproximation.Dirty, MathF.Min(f0, 0.49f), 0.5f);
        postFilter.Process(FilterMode.LowPass, output, output);
        diffuser.Process(0.8f * diffusion * diffusion, (0.5f * diffusion) + 0.25f, output);
    }

    private sealed class Particle(StmRandom random)
    {
        private readonly Svf filter = new();
        private float preGain;

        public void Init()
        {
            preGain = 0.0f;
            filter.Init();
        }

        public void Render(bool sync, float density, float gain, float frequency, float spread, float q, Span<float> output, Span<float> aux)
        {
            float u = random.GetFloat();
            if (sync) u = density;
            bool canRandomizeFrequency = true;
            for (int n = 0; n < output.Length; n++)
            {
                float s = 0.0f;
                if (u <= density)
                {
                    s = u * gain;
                    if (canRandomizeFrequency)
                    {
                        float v = (2.0f * random.GetFloat()) - 1.0f;
                        float f = MathF.Min(Units.SemitonesToRatio(spread * v) * frequency, 0.25f);
                        preGain = 0.5f / StmDsp.Sqrt(q * f * StmDsp.Sqrt(density));
                        filter.SetFQ(FrequencyApproximation.Dirty, f, q);
                        canRandomizeFrequency = false;
                    }
                }

                aux[n] += s;
                output[n] += filter.Process(FilterMode.BandPass, preGain * s);
                u = random.GetFloat();
            }
        }
    }
}
