// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/bass_drum_engine.h, plaits/dsp/engine/bass_drum_engine.cc, plaits/dsp/drums/analog_bass_drum.h,
// plaits/dsp/drums/synthetic_bass_drum.h, plaits/dsp/fx/overdrive.h.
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
/// Analog bass drum: a pulse into a resonant filter with attack FM and self FM, then an overdrive. HARMONICS: the attack and self FM and
/// the drive, TIMBRE: the brightness, MORPH: the decay. AUX: a synthetic bass drum (distorted sine, click and noise transient).
/// </summary>
internal sealed class BassDrumEngine : Engine
{
    private readonly AnalogBassDrum analog = new();
    private readonly Overdrive overdrive = new();
    private SyntheticBassDrum synthetic = null!;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        analog.Init();
        synthetic = new SyntheticBassDrum(random);
        synthetic.Init();
        overdrive.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float attackFmAmount = MathF.Min(parameters.Harmonics * 4.0f, 1.0f);
        float selfFmAmount = MathF.Max(MathF.Min((parameters.Harmonics * 4.0f) - 1.0f, 1.0f), 0.0f);
        float drive = MathF.Max((parameters.Harmonics * 2.0f) - 1.0f, 0.0f) * MathF.Max(1.0f - (16.0f * f0), 0.0f);
        bool sustain = (parameters.Trigger & TriggerState.Unpatched) != 0;
        bool trigger = (parameters.Trigger & TriggerState.RisingEdge) != 0;
        analog.Render(sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph, attackFmAmount, selfFmAmount, output);
        overdrive.Process(0.5f + (0.5f * drive), output);
        synthetic.Render(
            sustain, trigger, parameters.Accent, f0, parameters.Timbre, parameters.Morph,
            sustain ? parameters.Harmonics : 0.4f - (0.25f * parameters.Morph * parameters.Morph), MathF.Min(parameters.Harmonics * 2.0f, 1.0f),
            MathF.Max((parameters.Harmonics * 2.0f) - 1.0f, 0.0f), aux);
    }
}

/// <summary>A soft-clipping overdrive with gain compensation.</summary>
internal sealed class Overdrive
{
    private float preGain, postGain;

    /// <summary>Clears the state.</summary>
    public void Init() => preGain = postGain = 0.0f;

    /// <summary>Drives a buffer in place.</summary>
    public void Process(float drive, Span<float> inOut)
    {
        int size = inOut.Length;
        float drive2 = drive * drive;
        float preGainA = drive * 0.5f;
        float preGainB = drive2 * drive2 * drive * 24.0f;
        float pre = preGainA + ((preGainB - preGainA) * drive2);
        float driveSquashed = drive * (2.0f - drive);
        float post = 1.0f / StmDsp.SoftClip(0.33f + (driveSquashed * (pre - 0.33f)));
        ParameterInterpolator preModulation = new(ref preGain, pre, size);
        ParameterInterpolator postModulation = new(ref postGain, post, size);
        for (int i = 0; i < size; i++)
        {
            float p = preModulation.Next() * inOut[i];
            inOut[i] = StmDsp.SoftClip(p) * postModulation.Next();
        }
    }
}

/// <summary>The 808-style bass drum: a pulse exciting a resonant band pass (or a sine when sustained).</summary>
internal sealed class AnalogBassDrum
{
    private static readonly int TriggerPulseDuration = (int)(1.0e-3f * PlaitsDsp.SampleRate);
    private static readonly int FmPulseDuration = (int)(6.0e-3f * PlaitsDsp.SampleRate);
    private const float PulseDecayTime = 0.2e-3f * PlaitsDsp.SampleRate;
    private const float PulseFilterTime = 0.1e-3f * PlaitsDsp.SampleRate;
    private const float RetrigPulseDuration = 0.05f * PlaitsDsp.SampleRate;
    private readonly Svf resonator = new();
    private readonly SineOscillator oscillator = new();
    private int pulseRemainingSamples, fmPulseRemainingSamples;
    private float pulse, pulseHeight, pulseLp, fmPulseLp, retrigPulse, lpOut, toneLp, sustainGain;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        pulseRemainingSamples = fmPulseRemainingSamples = 0;
        pulse = pulseHeight = pulseLp = fmPulseLp = retrigPulse = lpOut = toneLp = sustainGain = 0.0f;
        resonator.Init();
        oscillator.Init();
    }

    private static float Diode(float x)
    {
        if (x >= 0.0f) return x;
        x *= 2.0f;
        return 0.7f * x / (1.0f + MathF.Abs(x));
    }

    /// <summary>Renders a block.</summary>
    public void Render(
        bool sustain, bool trigger, float accent, float f0, float tone, float decay, float attackFmAmount, float selfFmAmount, Span<float> output)
    {
        int size = output.Length;
        float scale = 0.001f / f0;
        float q = 1500.0f * Units.SemitonesToRatio(decay * 80.0f);
        float toneF = MathF.Min(4.0f * f0 * Units.SemitonesToRatio(tone * 108.0f), 1.0f);
        float exciterLeak = 0.08f * (tone + 0.25f);
        if (trigger)
        {
            pulseRemainingSamples = TriggerPulseDuration;
            fmPulseRemainingSamples = FmPulseDuration;
            pulseHeight = 3.0f + (7.0f * accent);
            lpOut = 0.0f;
        }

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

            if (sustain) p = 0.0f;
            StmDsp.OnePole(ref pulseLp, p, 1.0f / PulseFilterTime);
            p = Diode(p - pulseLp + (p * 0.044f));
            float fmPulse = 0.0f;
            if (fmPulseRemainingSamples != 0)
            {
                --fmPulseRemainingSamples;
                fmPulse = 1.0f;
                retrigPulse = fmPulseRemainingSamples != 0 ? 0.0f : -0.8f;
            }
            else
            {
                retrigPulse *= 1.0f - (1.0f / RetrigPulseDuration);
            }

            if (sustain) fmPulse = 0.0f;
            StmDsp.OnePole(ref fmPulseLp, fmPulse, 1.0f / PulseFilterTime);
            float punch = 0.7f + Diode((10.0f * lpOut) - 1.0f);
            float attackFm = fmPulseLp * 1.7f * attackFmAmount;
            float selfFm = punch * 0.08f * selfFmAmount;
            float f = StmDsp.Constrain(f0 * (1.0f + attackFm + selfFm), 0.0f, 0.4f);
            float resonatorOut;
            if (sustain)
            {
                oscillator.Next(f, sustainGainModulation.Next(), out resonatorOut, out lpOut);
            }
            else
            {
                resonator.SetFQ(FrequencyApproximation.Dirty, f, 1.0f + (q * f));
                resonator.Process(FilterMode.BandPass, FilterMode.LowPass, (p - (retrigPulse * 0.2f)) * scale, out resonatorOut, out lpOut);
            }

            StmDsp.OnePole(ref toneLp, (p * exciterLeak) + resonatorOut, toneF);
            output[n] = toneLp;
        }
    }
}

/// <summary>A synthetic bass drum: a distorted sine with a pitch envelope, a click and a noise transient.</summary>
internal sealed class SyntheticBassDrum(StmRandom random)
{
    private readonly Svf clickFilter = new();
    private float clickLp, clickHp, noiseLp, noiseHp;
    private float f0State, phase, phaseNoise, fm, fmLp, bodyEnv, bodyEnvLp, transientEnv, transientEnvLp, sustainGain, toneLp;
    private int bodyEnvPulseWidth, fmPulseWidth;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = phaseNoise = f0State = fm = fmLp = bodyEnvLp = bodyEnv = 0.0f;
        bodyEnvPulseWidth = fmPulseWidth = 0;
        toneLp = sustainGain = 0.0f;
        clickLp = clickHp = 0.0f;
        clickFilter.Init();
        clickFilter.SetFQ(FrequencyApproximation.Fast, 5000.0f / PlaitsDsp.SampleRate, 2.0f);
        noiseLp = noiseHp = 0.0f;
    }

    private float Click(float input)
    {
        StmDsp.Slope(ref clickLp, input, 0.5f, 0.1f);
        StmDsp.OnePole(ref clickHp, clickLp, 0.04f);
        return clickFilter.Process(FilterMode.LowPass, clickLp - clickHp);
    }

    private float Noise()
    {
        float sample = random.GetFloat();
        StmDsp.OnePole(ref noiseLp, sample, 0.05f);
        StmDsp.OnePole(ref noiseHp, noiseLp, 0.005f);
        return noiseLp - noiseHp;
    }

    private static float DistortedSine(float p, float noise, float dirtiness)
    {
        p += noise * dirtiness;
        p -= (int)p;
        float triangle = ((p < 0.5f ? p : 1.0f - p) * 4.0f) - 1.0f;
        float sine = 2.0f * triangle / (1.0f + MathF.Abs(triangle));
        float cleanSine = PlaitsDsp.Sine(p + 0.75f);
        return sine + ((1.0f - dirtiness) * (cleanSine - sine));
    }

    private static float TransistorVca(float s, float gain)
    {
        s = (s - 0.6f) * gain;
        return (3.0f * s / (2.0f + MathF.Abs(s))) + (gain * 0.3f);
    }

    /// <summary>Renders a block.</summary>
    public void Render(
        bool sustain, bool trigger, float accent, float f0, float tone, float decay, float dirtiness, float fmEnvelopeAmount, float fmEnvelopeDecay,
        Span<float> output)
    {
        int size = output.Length;
        decay *= decay;
        fmEnvelopeDecay *= fmEnvelopeDecay;
        ParameterInterpolator f0Mod = new(ref f0State, f0, size);
        dirtiness *= MathF.Max(1.0f - (8.0f * f0), 0.0f);
        float fmDecay = 1.0f - (1.0f / (0.008f * (1.0f + (fmEnvelopeDecay * 4.0f)) * PlaitsDsp.SampleRate));
        float bodyEnvDecay = 1.0f - (1.0f / (0.02f * PlaitsDsp.SampleRate) * Units.SemitonesToRatio(-decay * 60.0f));
        float transientEnvDecay = 1.0f - (1.0f / (0.005f * PlaitsDsp.SampleRate));
        float toneF = MathF.Min(4.0f * f0 * Units.SemitonesToRatio(tone * 108.0f), 1.0f);
        float transientLevel = tone;
        if (trigger)
        {
            fm = 1.0f;
            bodyEnv = transientEnv = 0.3f + (0.7f * accent);
            bodyEnvPulseWidth = (int)(PlaitsDsp.SampleRate * 0.001f);
            fmPulseWidth = (int)(PlaitsDsp.SampleRate * 0.0013f);
        }

        ParameterInterpolator sustainGainModulation = new(ref sustainGain, accent * decay, size);
        for (int n = 0; n < size; n++)
        {
            StmDsp.OnePole(ref phaseNoise, random.GetFloat() - 0.5f, 0.002f);
            float mix = 0.0f;
            if (sustain)
            {
                phase += f0Mod.Next();
                if (phase >= 1.0f) phase -= 1.0f;
                float body = DistortedSine(phase, phaseNoise, dirtiness);
                mix -= TransistorVca(body, sustainGainModulation.Next());
            }
            else
            {
                if (fmPulseWidth != 0)
                {
                    --fmPulseWidth;
                    phase = 0.25f;
                }
                else
                {
                    fm *= fmDecay;
                    float fmAmount = 1.0f + (fmEnvelopeAmount * 3.5f * fmLp);
                    phase += MathF.Min(f0Mod.Next() * fmAmount, 0.5f);
                    if (phase >= 1.0f) phase -= 1.0f;
                }

                if (bodyEnvPulseWidth != 0)
                {
                    --bodyEnvPulseWidth;
                }
                else
                {
                    bodyEnv *= bodyEnvDecay;
                    transientEnv *= transientEnvDecay;
                }

                const float envelopeLpF = 0.1f;
                StmDsp.OnePole(ref bodyEnvLp, bodyEnv, envelopeLpF);
                StmDsp.OnePole(ref transientEnvLp, transientEnv, envelopeLpF);
                StmDsp.OnePole(ref fmLp, fm, envelopeLpF);
                float body = DistortedSine(phase, phaseNoise, dirtiness);
                float transient = Click(bodyEnvPulseWidth != 0 ? 0.0f : 1.0f) + Noise();
                mix -= TransistorVca(body, bodyEnvLp);
                mix -= transient * transientEnvLp * transientLevel;
            }

            StmDsp.OnePole(ref toneLp, mix, toneF);
            output[n] = toneLp;
        }
    }
}
