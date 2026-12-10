// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/hi_hat_engine.h, plaits/dsp/engine/hi_hat_engine.cc, plaits/dsp/drums/hi_hat.h.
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
/// Analog hi-hat: six square waves (metallic noise) through a band pass and a high pass, mixed with clocked noise. HARMONICS: the balance
/// of metallic and plain noise, TIMBRE: the filter cutoff, MORPH: the decay. AUX: three ring-modulated pairs with a two-stage envelope.
/// </summary>
internal sealed class HiHatEngine : Engine
{
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize * 2];
    private HiHat hiHat1 = null!;
    private HiHat hiHat2 = null!;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        hiHat1 = new HiHat(random, new SquareNoise(), swingVca: true, resonance: true, twoStageEnvelope: false);
        hiHat2 = new HiHat(random, new RingModNoise(), swingVca: false, resonance: false, twoStageEnvelope: true);
        hiHat1.Init();
        hiHat2.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        bool sustain = (parameters.Trigger & TriggerState.Unpatched) != 0;
        bool trigger = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        Span<float> temp1 = tempBuffer.AsSpan(0, size);
        Span<float> temp2 = tempBuffer.AsSpan(size, size);
        hiHat1.Render(sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph, parameters.Harmonics, temp1, temp2, output);
        hiHat2.Render(sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph, parameters.Harmonics, temp1, temp2, aux);
    }

    /// <summary>A source of metallic noise.</summary>
    private interface IMetallicNoise
    {
        void Init();

        void Render(float f0, Span<float> temp1, Span<float> temp2, Span<float> output);
    }

    /// <summary>Six square waves at inharmonic ratios, summed.</summary>
    private sealed class SquareNoise : IMetallicNoise
    {
        private static readonly float[] Ratios = [1.0f, 1.304f, 1.466f, 1.787f, 1.932f, 2.536f];
        private readonly uint[] phase = new uint[6];
        private readonly uint[] increment = new uint[6];

        public void Init() => Array.Clear(phase);

        public void Render(float f0, Span<float> temp1, Span<float> temp2, Span<float> output)
        {
            for (int i = 0; i < 6; i++)
            {
                float f = f0 * Ratios[i];
                if (f >= 0.499f) f = 0.499f;
                increment[i] = (uint)(f * 4294967296.0f);
            }

            for (int n = 0; n < output.Length; n++)
            {
                uint noise = 0;
                for (int i = 0; i < 6; i++)
                {
                    phase[i] += increment[i];
                    noise += phase[i] >> 31;
                }

                output[n] = (0.33f * noise) - 1.0f;
            }
        }
    }

    /// <summary>Three pairs of a square and a saw, ring modulated.</summary>
    private sealed class RingModNoise : IMetallicNoise
    {
        private readonly Oscillator[] oscillator = [new(), new(), new(), new(), new(), new()];

        public void Init()
        {
            foreach (Oscillator o in oscillator) o.Init();
        }

        public void Render(float f0, Span<float> temp1, Span<float> temp2, Span<float> output)
        {
            float ratio = f0 / (0.01f + f0);
            float f1a = 200.0f / PlaitsDsp.SampleRate * ratio;
            float f1b = 7530.0f / PlaitsDsp.SampleRate * ratio;
            float f2a = 510.0f / PlaitsDsp.SampleRate * ratio;
            float f2b = 8075.0f / PlaitsDsp.SampleRate * ratio;
            float f3a = 730.0f / PlaitsDsp.SampleRate * ratio;
            float f3b = 10500.0f / PlaitsDsp.SampleRate * ratio;
            output.Clear();
            RenderPair(0, f1a, f1b, temp1, temp2, output);
            RenderPair(2, f2a, f2b, temp1, temp2, output);
            RenderPair(4, f3a, f3b, temp1, temp2, output);
        }

        private void RenderPair(int index, float fa, float fb, Span<float> temp1, Span<float> temp2, Span<float> output)
        {
            oscillator[index].Render(OscillatorShape.Square, fa, 0.5f, temp1);
            oscillator[index + 1].Render(OscillatorShape.Saw, fb, 0.5f, temp2);
            for (int n = 0; n < output.Length; n++) output[n] += temp1[n] * temp2[n];
        }
    }

    /// <summary>A hi-hat voice: metallic noise, coloration filter, clocked noise, VCA and high pass.</summary>
    private sealed class HiHat(StmRandom random, IMetallicNoise metallicNoise, bool swingVca, bool resonance, bool twoStageEnvelope)
    {
        private readonly Svf noiseColorationSvf = new();
        private readonly Svf hpf = new();
        private float envelope, noiseClock, noiseSample, sustainGain;

        public void Init()
        {
            envelope = noiseClock = noiseSample = sustainGain = 0.0f;
            metallicNoise.Init();
            noiseColorationSvf.Init();
            hpf.Init();
        }

        private float Vca(float s, float gain)
        {
            if (!swingVca) return s * gain;
            s *= s > 0.0f ? 4.0f : 0.1f;
            s /= 1.0f + MathF.Abs(s);
            return (s + 0.1f) * gain;
        }

        public void Render(
            bool sustain, bool trigger, float accent, float f0, float tone, float decay, float noisiness, Span<float> temp1, Span<float> temp2,
            Span<float> output)
        {
            int size = output.Length;
            float envelopeDecay = 1.0f - (0.003f * Units.SemitonesToRatio(-decay * 84.0f));
            float cutDecay = 1.0f - (0.0025f * Units.SemitonesToRatio(-decay * 36.0f));
            if (trigger) envelope = (1.5f + (0.5f * (1.0f - decay))) * (0.3f + (0.7f * accent));
            metallicNoise.Render(2.0f * f0, temp1, temp2, output);
            float cutoff = 150.0f / PlaitsDsp.SampleRate * Units.SemitonesToRatio(tone * 72.0f);
            cutoff = StmDsp.Constrain(cutoff, 0.0f, 16000.0f / PlaitsDsp.SampleRate);
            noiseColorationSvf.SetFQ(FrequencyApproximation.Accurate, cutoff, resonance ? 3.0f + (3.0f * tone) : 1.0f);
            noiseColorationSvf.Process(FilterMode.BandPass, output, output);
            noisiness *= noisiness;
            float noiseF = StmDsp.Constrain(f0 * (16.0f + (16.0f * (1.0f - noisiness))), 0.0f, 0.5f);
            for (int i = 0; i < size; i++)
            {
                noiseClock += noiseF;
                if (noiseClock >= 1.0f)
                {
                    noiseClock -= 1.0f;
                    noiseSample = random.GetFloat() - 0.5f;
                }

                output[i] += noisiness * (noiseSample - output[i]);
            }

            ParameterInterpolator sustainGainModulation = new(ref sustainGain, accent * decay, size);
            for (int i = 0; i < size; i++)
            {
                envelope *= envelope > 0.5f || !twoStageEnvelope ? envelopeDecay : cutDecay;
                output[i] = Vca(output[i], sustain ? sustainGainModulation.Next() : envelope);
            }

            hpf.SetFQ(FrequencyApproximation.Accurate, cutoff, 0.5f);
            hpf.Process(FilterMode.HighPass, output, output);
        }
    }
}
