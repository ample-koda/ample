// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/snare_drum_engine.h, plaits/dsp/engine/snare_drum_engine.cc, plaits/dsp/drums/analog_snare_drum.h,
// plaits/dsp/drums/synthetic_snare_drum.h.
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
/// Analog snare drum: five resonant shell modes and filtered noise. HARMONICS: the balance of shell and snare (snappy), TIMBRE: the
/// balance of the modes, MORPH: the decay. AUX: a synthetic snare (two distorted sines and filtered noise).
/// </summary>
internal sealed class SnareDrumEngine : Engine
{
    private AnalogSnareDrum analog = null!;
    private SyntheticSnareDrum synthetic = null!;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        analog = new AnalogSnareDrum(random);
        analog.Init();
        synthetic = new SyntheticSnareDrum(random);
        synthetic.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        bool sustain = (parameters.Trigger & TriggerState.Unpatched) != 0;
        bool trigger = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        analog.Render(sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph, parameters.Harmonics, output);
        synthetic.Render(sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph, parameters.Harmonics, aux);
    }
}

/// <summary>The 808-style snare: a pulse into five band-pass modes (sines when sustained) and band-passed noise.</summary>
internal sealed class AnalogSnareDrum(StmRandom random)
{
    private const int NumModes = 5;
    private const float PulseDecayTime = 0.1e-3f * PlaitsDsp.SampleRate;
    private static readonly int TriggerPulseDuration = (int)(1.0e-3f * PlaitsDsp.SampleRate);
    private static readonly float[] ModeFrequencies = [1.00f, 2.00f, 3.18f, 4.16f, 5.62f];
    private readonly Svf[] resonator = [new(), new(), new(), new(), new()];
    private readonly Svf noiseFilter = new();
    private readonly SineOscillator[] oscillator = [new(), new(), new(), new(), new()];
    private readonly float[] f = new float[NumModes];
    private readonly float[] gain = new float[NumModes];
    private int pulseRemainingSamples;
    private float pulse, pulseHeight, pulseLp, noiseEnvelope, sustainGain;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        pulseRemainingSamples = 0;
        pulse = pulseHeight = pulseLp = noiseEnvelope = sustainGain = 0.0f;
        for (int i = 0; i < NumModes; i++)
        {
            resonator[i].Init();
            oscillator[i].Init();
        }

        noiseFilter.Init();
    }

    /// <summary>Renders a block.</summary>
    public void Render(bool sustain, bool trigger, float accent, float f0, float tone, float decay, float snappy, Span<float> output)
    {
        int size = output.Length;
        float decayXt = decay * (1.0f + (decay * (decay - 1.0f)));
        float q = 2000.0f * Units.SemitonesToRatio(decayXt * 84.0f);
        float noiseEnvelopeDecay = 1.0f - (0.0017f * Units.SemitonesToRatio(-decay * (50.0f + (snappy * 10.0f))));
        float exciterLeak = snappy * (2.0f - snappy) * 0.1f;
        snappy = StmDsp.Constrain((snappy * 1.1f) - 0.05f, 0.0f, 1.0f);
        if (trigger)
        {
            pulseRemainingSamples = TriggerPulseDuration;
            pulseHeight = 3.0f + (7.0f * accent);
            noiseEnvelope = 2.0f;
        }

        for (int i = 0; i < NumModes; i++)
        {
            f[i] = MathF.Min(f0 * ModeFrequencies[i], 0.499f);
            resonator[i].SetFQ(FrequencyApproximation.Fast, f[i], 1.0f + (f[i] * (i == 0 ? q : q * 0.25f)));
        }

        if (tone < 0.666667f)
        {
            tone *= 1.5f;
            gain[0] = 1.5f + ((1.0f - tone) * (1.0f - tone) * 4.5f);
            gain[1] = (2.0f * tone) + 0.15f;
            Array.Clear(gain, 2, NumModes - 2);
        }
        else
        {
            tone = (tone - 0.666667f) * 3.0f;
            gain[0] = 1.5f - (tone * 0.5f);
            gain[1] = 2.15f - (tone * 0.7f);
            for (int i = 2; i < NumModes; i++)
            {
                gain[i] = tone;
                tone *= tone;
            }
        }

        float fNoise = StmDsp.Constrain(f0 * 16.0f, 0.0f, 0.499f);
        noiseFilter.SetFQ(FrequencyApproximation.Fast, fNoise, 1.0f + (fNoise * 1.5f));
        ParameterInterpolator sustainGainModulation = new(ref sustainGain, accent * decay, size);
        for (int n = 0; n < size; n++)
        {
            float p;
            if (pulseRemainingSamples != 0)
            {
                --pulseRemainingSamples;
                p = pulseRemainingSamples != 0 ? pulseHeight : pulseHeight - 1.0f;
                pulse = p;
            }
            else
            {
                pulse *= 1.0f - (1.0f / PulseDecayTime);
                p = pulse;
            }

            float sustainGainValue = sustainGainModulation.Next();
            StmDsp.OnePole(ref pulseLp, p, 0.75f);
            float shell = 0.0f;
            for (int i = 0; i < NumModes; i++)
            {
                float excitation = i == 0 ? p - pulseLp + (0.006f * p) : 0.026f * p;
                shell += gain[i] * (sustain
                    ? oscillator[i].Next(f[i]) * sustainGainValue * 0.25f
                    : resonator[i].Process(FilterMode.BandPass, excitation) + (excitation * exciterLeak));
            }

            shell = StmDsp.SoftClip(shell);
            float noise = (2.0f * random.GetFloat()) - 1.0f;
            if (noise < 0.0f) noise = 0.0f;
            noiseEnvelope *= noiseEnvelopeDecay;
            noise *= (sustain ? sustainGainValue : noiseEnvelope) * snappy * 2.0f;
            noise = noiseFilter.Process(FilterMode.BandPass, noise);
            output[n] = noise + (shell * (1.0f - snappy));
        }
    }
}

/// <summary>A synthetic snare: two distorted sines with FM, and band-limited noise.</summary>
internal sealed class SyntheticSnareDrum(StmRandom random)
{
    private readonly float[] phase = new float[2];
    private readonly OnePole drumLp = new();
    private readonly OnePole snareHp = new();
    private readonly Svf snareLp = new();
    private float drumAmplitude, snareAmplitude, fm, sustainGain;
    private int holdCounter;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase[0] = phase[1] = 0.0f;
        drumAmplitude = snareAmplitude = fm = 0.0f;
        holdCounter = 0;
        sustainGain = 0.0f;
        drumLp.Init();
        snareHp.Init();
        snareLp.Init();
    }

    private static float DistortedSine(float p)
    {
        float triangle = ((p < 0.5f ? p : 1.0f - p) * 4.0f) - 1.3f;
        return 2.0f * triangle / (1.0f + MathF.Abs(triangle));
    }

    /// <summary>Renders a block.</summary>
    public void Render(bool sustain, bool trigger, float accent, float f0, float fmAmount, float decay, float snappy, Span<float> output)
    {
        int size = output.Length;
        float decayXt = decay * (1.0f + (decay * (decay - 1.0f)));
        fmAmount *= fmAmount;
        float drumDecay = 1.0f - (1.0f / (0.015f * PlaitsDsp.SampleRate) * Units.SemitonesToRatio((-decayXt * 72.0f) - (fmAmount * 12.0f) + (snappy * 7.0f)));
        float snareDecay = 1.0f - (1.0f / (0.01f * PlaitsDsp.SampleRate) * Units.SemitonesToRatio((-decay * 60.0f) - (snappy * 7.0f)));
        float fmDecay = 1.0f - (1.0f / (0.007f * PlaitsDsp.SampleRate));
        snappy = StmDsp.Constrain((snappy * 1.1f) - 0.05f, 0.0f, 1.0f);
        float drumLevel = StmDsp.Sqrt(1.0f - snappy);
        float snareLevel = StmDsp.Sqrt(snappy);
        float snareFMin = MathF.Min(10.0f * f0, 0.5f);
        float snareFMax = MathF.Min(35.0f * f0, 0.5f);
        snareHp.SetF(FrequencyApproximation.Fast, snareFMin);
        snareLp.SetFQ(FrequencyApproximation.Fast, snareFMax, 0.5f + (2.0f * snappy));
        drumLp.SetF(FrequencyApproximation.Fast, 3.0f * f0);
        if (trigger)
        {
            snareAmplitude = drumAmplitude = 0.3f + (0.7f * accent);
            fm = 1.0f;
            phase[0] = phase[1] = 0.0f;
            holdCounter = (int)((0.04f + (decay * 0.03f)) * PlaitsDsp.SampleRate);
        }

        ParameterInterpolator sustainGainModulation = new(ref sustainGain, accent * decay, size);
        for (int n = 0; n < size; n++)
        {
            int remaining = size - 1 - n;
            if (sustain)
            {
                snareAmplitude = sustainGainModulation.Next();
                drumAmplitude = snareAmplitude;
                fm = 0.0f;
            }
            else
            {
                drumAmplitude *= drumAmplitude > 0.03f || (remaining & 1) == 0 ? drumDecay : 1.0f;
                if (holdCounter != 0) --holdCounter;
                else snareAmplitude *= snareDecay;
                fm *= fmDecay;
            }

            float resetNoise = 0.0f;
            float resetNoiseAmount = StmDsp.Constrain((0.125f - f0) * 8.0f, 0.0f, 1.0f);
            resetNoiseAmount *= resetNoiseAmount;
            resetNoiseAmount *= fmAmount;
            resetNoise += phase[0] > 0.5f ? -1.0f : 1.0f;
            resetNoise += phase[1] > 0.5f ? -1.0f : 1.0f;
            resetNoise *= resetNoiseAmount * 0.025f;
            float f = f0 * (1.0f + (fmAmount * (4.0f * fm)));
            phase[0] += f;
            phase[1] += f * 1.47f;
            if (resetNoiseAmount > 0.1f)
            {
                if (phase[0] >= 1.0f + resetNoise) phase[0] = 1.0f - phase[0];
                if (phase[1] >= 1.0f + resetNoise) phase[1] = 1.0f - phase[1];
            }
            else
            {
                if (phase[0] >= 1.0f) phase[0] -= 1.0f;
                if (phase[1] >= 1.0f) phase[1] -= 1.0f;
            }

            float drum = -0.1f;
            drum += DistortedSine(phase[0]) * 0.60f;
            drum += DistortedSine(phase[1]) * 0.25f;
            drum *= drumAmplitude * drumLevel;
            drum = drumLp.Process(FilterMode.LowPass, drum);
            float noise = random.GetFloat();
            float snare = snareLp.Process(FilterMode.LowPass, noise);
            snare = snareHp.Process(FilterMode.HighPass, snare);
            snare = (snare + 0.1f) * (snareAmplitude + fm) * snareLevel;
            output[n] = snare + drum;
        }
    }
}
