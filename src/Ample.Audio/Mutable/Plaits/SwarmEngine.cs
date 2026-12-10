// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/swarm_engine.h, plaits/dsp/engine/swarm_engine.cc.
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
/// Swarm: eight enveloped sawtooth (AUX: sine) grains around the note. HARMONICS: the pitch spread, TIMBRE: the grain density,
/// MORPH: the grain duration and overlap. With a trigger, a burst of grains on each note.
/// </summary>
internal sealed class SwarmEngine : Engine
{
    private const int NumSwarmVoices = 8;
    private readonly SwarmVoice[] voices = new SwarmVoice[NumSwarmVoices];

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        for (int i = 0; i < NumSwarmVoices; i++) voices[i] = new SwarmVoice(random);
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        const float n = (NumSwarmVoices - 1) / 2;
        for (int i = 0; i < NumSwarmVoices; i++) voices[i].Init((i - n) / n);
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float controlRate = size;
        float density = PlaitsDsp.NoteToFrequency(parameters.Timbre * 120.0f) * 0.025f * controlRate;
        float spread = parameters.Harmonics * parameters.Harmonics * parameters.Harmonics;
        float sizeRatio = 0.25f * Units.SemitonesToRatio((1.0f - parameters.Morph) * 84.0f);
        bool burstMode = (parameters.Trigger & TriggerState.Unpatched) == 0;
        bool startBurst = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        output.Clear();
        aux.Clear();
        for (int i = 0; i < NumSwarmVoices; i++)
        {
            voices[i].Render(f0, density, burstMode, startBurst, spread, sizeRatio, output, aux);
            sizeRatio *= 0.97f;
        }
    }

    private sealed class SwarmVoice(StmRandom random)
    {
        private const float Scale = 1.0f / NumSwarmVoices;
        private readonly AdditiveSawOscillator saw = new();
        private readonly FastSineOscillator sine = new();
        private float rank;

        // the grain envelope
        private float from, interval, phase, fm, amplitude, previousSizeRatio, filterCoefficient;

        public void Init(float r)
        {
            rank = r;
            from = 0.0f;
            interval = 1.0f;
            phase = 1.0f;
            fm = 0.0f;
            amplitude = 0.5f;
            previousSizeRatio = 0.0f;
            filterCoefficient = 0.0f;
            saw.Init();
            sine.Init();
        }

        public void Render(float f0, float density, bool burstMode, bool startBurst, float spread, float sizeRatio, Span<float> sawOut, Span<float> sineOut)
        {
            Step(density, burstMode, startBurst);
            float amp = Amplitude(sizeRatio) * Scale;
            float expoAmount = Frequency(sizeRatio);
            f0 *= Units.SemitonesToRatio(48.0f * expoAmount * spread * rank);
            float linearAmount = rank * (rank + 0.01f) * spread * 0.25f;
            f0 *= 1.0f + linearAmount;
            saw.Render(f0, amp, sawOut);
            sine.Render(f0, amp, sineOut);
        }

        private void Step(float rate, bool burstMode, bool startBurst)
        {
            bool randomize = false;
            if (startBurst)
            {
                phase = 0.5f;
                fm = 16.0f;
                randomize = true;
            }
            else
            {
                phase += rate * fm;
                if (phase >= 1.0f)
                {
                    phase -= (int)phase;
                    randomize = true;
                }
            }

            if (randomize)
            {
                from += interval;
                interval = random.GetFloat() - from;
                if (burstMode) fm *= 0.8f + (0.2f * random.GetFloat());
                else fm = 0.5f + (1.5f * random.GetFloat());
            }
        }

        private float Frequency(float sizeRatio) => sizeRatio < 1.0f ? (2.0f * (from + (interval * phase))) - 1.0f : from;

        private float Amplitude(float sizeRatio)
        {
            float targetAmplitude = 1.0f;
            if (sizeRatio >= 1.0f)
            {
                float p = StmDsp.Constrain((phase - 0.5f) * sizeRatio, -1.0f, 1.0f);
                float e = PlaitsDsp.Sine((0.5f * p) + 1.25f);
                targetAmplitude = 0.5f * (e + 1.0f);
            }

            if ((sizeRatio >= 1.0f) ^ (previousSizeRatio >= 1.0f)) filterCoefficient = 0.5f;
            filterCoefficient *= 0.95f;
            previousSizeRatio = sizeRatio;
            StmDsp.OnePole(ref amplitude, targetAmplitude, 0.5f - filterCoefficient);
            return amplitude;
        }
    }
}

/// <summary>A band-limited saw added to a buffer.</summary>
internal sealed class AdditiveSawOscillator
{
    private float phase, nextSample, frequency, gain;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        nextSample = 0.0f;
        frequency = 0.01f;
        gain = 0.0f;
    }

    /// <summary>Adds a block.</summary>
    public void Render(float f, float level, Span<float> output)
    {
        int size = output.Length;
        if (f >= PlaitsDsp.MaxFrequency) f = PlaitsDsp.MaxFrequency;
        ParameterInterpolator fm = new(ref frequency, f, size);
        ParameterInterpolator g = new(ref gain, level, size);
        float next = nextSample;
        float p = phase;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float fr = fm.Next();
            p += fr;
            if (p >= 1.0f)
            {
                p -= 1.0f;
                float t = p / fr;
                thisSample -= Polyblep.ThisBlepSample(t);
                next -= Polyblep.NextBlepSample(t);
            }

            next += p;
            output[n] += ((2.0f * thisSample) - 1.0f) * g.Next();
        }

        phase = p;
        nextSample = next;
    }
}
