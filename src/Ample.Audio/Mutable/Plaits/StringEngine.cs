// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/string_engine.h, plaits/dsp/engine/string_engine.cc, plaits/dsp/physical_modelling/string_voice.h,
// plaits/dsp/physical_modelling/string_voice.cc, plaits/dsp/physical_modelling/string.h,
// plaits/dsp/physical_modelling/string.cc.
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
/// Inharmonic string: three Karplus-Strong strings (the lite string of Rings), played in turn. HARMONICS: the non-linearity (curved bridge
/// below the middle, dispersion above), TIMBRE: the brightness, MORPH: the decay. AUX: the excitation.
/// </summary>
internal sealed class StringEngine : Engine
{
    private const int NumStrings = 3;
    private readonly StringVoice[] voices = new StringVoice[NumStrings];
    private readonly float[] f0 = new float[NumStrings];
    private readonly DelayLine f0Delay = new(16);
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize];
    private int activeString;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        for (int i = 0; i < NumStrings; i++)
        {
            voices[i] = new StringVoice(random);
            voices[i].Init();
            f0[i] = 0.01f;
        }

        activeString = NumStrings - 1;
        f0Delay.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        f0Delay.Reset();
        foreach (StringVoice v in voices) v.Reset();
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        if ((parameters.Trigger & TriggerState.RisingEdge) != 0)
        {
            f0[activeString] = f0Delay.Read(14);
            activeString = (activeString + 1) % NumStrings;
        }

        float f = PlaitsDsp.NoteToFrequency(parameters.Note);
        f0[activeString] = f;
        f0Delay.Write(f);
        output.Clear();
        aux.Clear();
        Span<float> temp = tempBuffer.AsSpan(0, output.Length);
        for (int i = 0; i < NumStrings; i++)
        {
            voices[i].Render(
                (parameters.Trigger & TriggerState.Unpatched) != 0 && i == activeString,
                (parameters.Trigger & TriggerState.RisingEdge) != 0 && i == activeString,
                parameters.Accent,
                f0[i],
                parameters.Harmonics,
                parameters.Timbre * parameters.Timbre,
                parameters.Morph,
                temp,
                output,
                aux);
        }
    }
}

/// <summary>Extended Karplus-Strong with the niceties of Rings: a filtered noise burst (or dust when sustained) into a string.</summary>
internal sealed class StringVoice(StmRandom random)
{
    private readonly Svf excitationFilter = new();
    private readonly KarplusString str = new(random);
    private int remainingNoiseSamples;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        excitationFilter.Init();
        str.Init();
        remainingNoiseSamples = 0;
    }

    /// <summary>Clears the string.</summary>
    public void Reset() => str.Reset();

    /// <summary>Renders a block, adding the string to <paramref name="output"/> and the excitation to <paramref name="aux"/>.</summary>
    public void Render(
        bool sustain, bool trigger, float accent, float f0, float structure, float brightness, float damping, Span<float> temp, Span<float> output,
        Span<float> aux)
    {
        int size = output.Length;
        float density = brightness * brightness;
        brightness += 0.25f * accent * (1.0f - brightness);
        damping += 0.25f * accent * (1.0f - damping);

        // the excitation
        if (trigger || sustain)
        {
            const float range = 72.0f;
            float f = 4.0f * f0;
            float cutoff = MathF.Min(f * Units.SemitonesToRatio(((brightness * (2.0f - brightness)) - 0.5f) * range), 0.499f);
            float q = sustain ? 1.0f : 0.5f;
            remainingNoiseSamples = (int)(1.0f / f0);
            excitationFilter.SetFQ(FrequencyApproximation.Dirty, cutoff, q);
        }

        if (sustain)
        {
            float dustF = 0.00005f + (0.99995f * density * density);
            for (int i = 0; i < size; i++) temp[i] = PlaitsDsp.Dust(random, dustF) * (8.0f - (dustF * 6.0f)) * accent;
        }
        else if (remainingNoiseSamples != 0)
        {
            int noiseSamples = Math.Min(remainingNoiseSamples, size);
            remainingNoiseSamples -= noiseSamples;
            for (int i = 0; i < size; i++) temp[i] = i < noiseSamples ? (2.0f * random.GetFloat()) - 1.0f : 0.0f;
        }
        else
        {
            temp.Clear();
        }

        excitationFilter.Process(FilterMode.LowPass, temp, temp);
        for (int i = 0; i < size; i++) aux[i] += temp[i];
        float nonLinearity = structure < 0.24f ? (structure - 0.24f) * 4.166f : structure > 0.26f ? (structure - 0.26f) * 1.35135f : 0.0f;
        str.Process(f0, nonLinearity, brightness, damping, temp, output);
    }
}

/// <summary>A comb filter / Karplus-Strong string, the lite version of the one in Rings.</summary>
internal sealed class KarplusString(StmRandom random)
{
    private const int DelayLineSize = 1024;
    private readonly DelayLine line = new(DelayLineSize);
    private readonly DelayLine stretch = new(DelayLineSize / 4);
    private readonly Svf iirDampingFilter = new();
    private readonly DcBlocker dcBlocker = new();
    private readonly float[] outSample = new float[2];
    private readonly float[] one = new float[1];
    private float delay, dispersionNoise, curvedBridge, srcPhase;

    /// <summary>Sets the delay and clears the state.</summary>
    public void Init()
    {
        delay = 100.0f;
        Reset();
    }

    /// <summary>Clears the state.</summary>
    public void Reset()
    {
        line.Reset();
        stretch.Reset();
        iirDampingFilter.Init();
        dcBlocker.Init(1.0f - (20.0f / PlaitsDsp.SampleRate));
        dispersionNoise = 0.0f;
        curvedBridge = 0.0f;
        outSample[0] = outSample[1] = 0.0f;
        srcPhase = 0.0f;
    }

    /// <summary>Processes a block, adding the string to the output; a non-linearity below 0 curves the bridge, above 0 disperses.</summary>
    public void Process(float f0, float nonLinearityAmount, float brightness, float damping, ReadOnlySpan<float> input, Span<float> output)
    {
        if (nonLinearityAmount <= 0.0f) ProcessInternal(false, f0, -nonLinearityAmount, brightness, damping, input, output);
        else ProcessInternal(true, f0, nonLinearityAmount, brightness, damping, input, output);
    }

    private void ProcessInternal(
        bool dispersion, float f0, float nonLinearityAmount, float brightness, float damping, ReadOnlySpan<float> input, Span<float> output)
    {
        float d = StmDsp.Constrain(1.0f / f0, 4.0f, DelayLineSize - 4.0f);

        // below 11.7 Hz the delay line is too short: the lowest note plays and a linear interpolator resamples it
        float srcRatio = d * f0;
        if (srcRatio >= 0.9999f)
        {
            srcPhase = 1.0f;
            srcRatio = 1.0f;
        }

        float dampingCutoff = MathF.Min(12.0f + (damping * damping * 60.0f) + (brightness * 24.0f), 84.0f);
        float dampingF = MathF.Min(f0 * Units.SemitonesToRatio(dampingCutoff), 0.499f);

        // a crossfade to an infinite decay
        if (damping >= 0.95f)
        {
            float toInfinite = 20.0f * (damping - 0.95f);
            brightness += toInfinite * (1.0f - brightness);
            dampingF += toInfinite * (0.4999f - dampingF);
            dampingCutoff += toInfinite * (128.0f - dampingCutoff);
        }

        iirDampingFilter.SetFQ(FrequencyApproximation.Fast, dampingF, 0.5f);
        float dampingCompensation = StmDsp.Interpolate(PlaitsTables.SvfShift, dampingCutoff, 1.0f);
        ParameterInterpolator delayModulation = new(ref delay, d * dampingCompensation, output.Length);
        float stretchPoint = nonLinearityAmount * (2.0f - nonLinearityAmount) * 0.225f;
        float stretchCorrection = StmDsp.Constrain(160.0f / PlaitsDsp.SampleRate * d, 1.0f, 2.1f);
        float noiseAmountSqrt = nonLinearityAmount > 0.75f ? 4.0f * (nonLinearityAmount - 0.75f) : 0.0f;
        float noiseAmount = noiseAmountSqrt * noiseAmountSqrt * 0.1f;
        float noiseFilter = 0.06f + (0.94f * brightness * brightness);
        float bridgeCurvingSqrt = nonLinearityAmount;
        float bridgeCurving = bridgeCurvingSqrt * bridgeCurvingSqrt * 0.01f;
        float apGain = -0.618f * nonLinearityAmount / (0.15f + MathF.Abs(nonLinearityAmount));
        for (int n = 0; n < output.Length; n++)
        {
            srcPhase += srcRatio;
            if (srcPhase > 1.0f)
            {
                srcPhase -= 1.0f;
                float dl = delayModulation.Next();
                float s;
                if (dispersion)
                {
                    float noise = random.GetFloat() - 0.5f;
                    StmDsp.OnePole(ref dispersionNoise, noise, noiseFilter);
                    dl *= 1.0f + (dispersionNoise * noiseAmount);
                    float apDelay = dl * stretchPoint;
                    float mainDelay = dl - (apDelay * (0.408f - (stretchPoint * 0.308f)) * stretchCorrection);
                    if (apDelay >= 4.0f && mainDelay >= 4.0f)
                    {
                        s = line.Read(mainDelay);
                        s = stretch.Allpass(s, (int)apDelay, apGain);
                    }
                    else
                    {
                        s = line.ReadHermite(dl);
                    }
                }
                else
                {
                    dl *= 1.0f - (curvedBridge * bridgeCurving);
                    s = line.ReadHermite(dl);
                    float value = MathF.Abs(s) - 0.025f;
                    float sign = s > 0.0f ? 1.0f : -1.5f;
                    curvedBridge = (MathF.Abs(value) + value) * sign;
                }

                s += input[n];
                s = StmDsp.Constrain(s, -20.0f, +20.0f);
                one[0] = s;
                dcBlocker.Process(one);
                s = iirDampingFilter.Process(FilterMode.LowPass, one[0]);
                line.Write(s);
                outSample[1] = outSample[0];
                outSample[0] = s;
            }

            output[n] += StmDsp.Crossfade(outSample[1], outSample[0], srcPhase);
        }
    }
}
