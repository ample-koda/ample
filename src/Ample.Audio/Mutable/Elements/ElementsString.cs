// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/string.h and string.cc
// (https://github.com/pichenettes/eurorack). Built without MIC_W, as the module.
//
// Copyright 2015 Emilie Gillet.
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

namespace Ample.Audio.Mutable.Elements;

/// <summary>The FIR damping filter of the string: a three-tap low pass whose damping and brightness glide over a block.</summary>
internal sealed class ElementsDampingFilter
{
    private float x;
    private float xx;
    private float brightness;
    private float brightnessIncrement;
    private float damping;
    private float dampingIncrement;

    public void Init()
    {
        x = 0.0f;
        xx = 0.0f;
        brightness = 0.0f;
        brightnessIncrement = 0.0f;
        damping = 0.0f;
        dampingIncrement = 0.0f;
    }

    public void Configure(float newDamping, float newBrightness, int size)
    {
        if (size == 0)
        {
            damping = newDamping;
            brightness = newBrightness;
            dampingIncrement = 0.0f;
            brightnessIncrement = 0.0f;
        }
        else
        {
            float step = 1.0f / (float)size;
            dampingIncrement = (newDamping - damping) * step;
            brightnessIncrement = (newBrightness - brightness) * step;
        }
    }

    public float Process(float input)
    {
        float h0 = (1.0f + brightness) * 0.5f;
        float h1 = (1.0f - brightness) * 0.25f;
        float y = damping * ((h0 * x) + (h1 * (input + xx)));
        xx = x;
        x = input;
        brightness += brightnessIncrement;
        damping += dampingIncrement;
        return y;
    }
}

/// <summary>The string resonator of Elements: a Karplus-Strong delay line with dispersion (an allpass), a curved bridge and damping filters.</summary>
internal sealed class ElementsString(StmRandom random)
{
    private const int DelayLineSize = 2048;

    private readonly DelayLine line = new(DelayLineSize);
    private readonly DelayLine stretch = new(DelayLineSize / 2);
    private readonly ElementsDampingFilter firDampingFilter = new();
    private readonly Svf iirDampingFilter = new();
    private readonly DcBlocker dcBlocker = new();
    private float frequency;
    private float dispersion;
    private float brightness;
    private float damping;
    private float position;
    private float delay;
    private float clampedPosition;
    private float previousDispersion;
    private float previousDampingCompensation;
    private bool enableDispersion;
    private float dispersionNoise;
    private float srcPhase;
    private float outSample0;
    private float outSample1;
    private float auxSample0;
    private float auxSample1;
    private float curvedBridge;

    public void Init(bool withDispersion)
    {
        enableDispersion = withDispersion;
        line.Init();
        stretch.Init();
        firDampingFilter.Init();
        iirDampingFilter.Init();
        SetFrequency(220.0f / ElementsPart.SampleRate);
        SetDispersion(0.25f);
        SetBrightness(0.5f);
        SetDamping(0.3f);
        SetPosition(0.8f);
        delay = 1.0f / frequency;
        clampedPosition = 0.0f;
        previousDispersion = 0.0f;
        dispersionNoise = 0.0f;
        curvedBridge = 0.0f;
        previousDampingCompensation = 0.0f;
        srcPhase = 0.0f;
        outSample0 = outSample1 = 0.0f;
        auxSample0 = auxSample1 = 0.0f;
        dcBlocker.Init(1.0f - (20.0f / ElementsPart.SampleRate));
    }

    public void SetFrequency(float value) => frequency = value;

    public void SetDispersion(float value) =>
        dispersion = value < 0.24f ? (value - 0.24f) * 4.166f : (value > 0.26f ? (value - 0.26f) * 1.35135f : 0.0f);

    public void SetBrightness(float value) => brightness = value;

    public void SetDamping(float value) => damping = value;

    public void SetPosition(float value) => position = value;

    /// <summary>Adds the string's output to <paramref name="output"/> and its pickup at the position to <paramref name="aux"/>.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output, Span<float> aux)
    {
        int size = input.Length;
        float newDelay = 1.0f / frequency;
        newDelay = Math.Clamp(newDelay, 4.0f, DelayLineSize - 4.0f);

        // Below 11.7 Hz the delay line is too short: the string plays at the lowest note and a linear interpolator upsamples it.
        float srcRatio = newDelay * frequency;
        if (srcRatio >= 0.9999f)
        {
            srcPhase = 1.0f;
            srcRatio = 1.0f;
        }

        float newClampedPosition = 0.5f - (0.98f * Math.Abs(position - 0.5f));

        // Linearly interpolate all comb-related CV parameters for each sample (stmlib's ParameterInterpolator, inline).
        float delayValue = delay, delayIncrement = (newDelay - delay) / (float)size;
        float positionValue = clampedPosition, positionIncrement = (newClampedPosition - clampedPosition) / (float)size;
        float dispersionValue = previousDispersion, dispersionIncrement = (dispersion - previousDispersion) / (float)size;

        // For damping/absorption, the interpolation is done in the filter code.
        float lfDamping = damping * (2.0f - damping);
        float rt60 = 0.07f * Units.SemitonesToRatio(lfDamping * 96.0f) * ElementsPart.SampleRate;
        float rt60Base2To12 = Math.Max(-120.0f * newDelay / srcRatio / rt60, -127.0f);
        float dampingCoefficient = Units.SemitonesToRatio(rt60Base2To12);
        float b = brightness * brightness;
        float noiseFilter = Units.SemitonesToRatio((brightness - 1.0f) * 48.0f);
        float dampingCutoff = Math.Min(24.0f + (damping * damping * 48.0f) + (brightness * brightness * 24.0f), 84.0f);
        float dampingF = Math.Min(frequency * Units.SemitonesToRatio(dampingCutoff), 0.499f);

        // Crossfade to infinite decay.
        if (damping >= 0.95f)
        {
            float toInfinite = 20.0f * (damping - 0.95f);
            dampingCoefficient += toInfinite * (1.0f - dampingCoefficient);
            b += toInfinite * (1.0f - b);
            dampingF += toInfinite * (0.4999f - dampingF);
            dampingCutoff += toInfinite * (128.0f - dampingCutoff);
        }

        firDampingFilter.Configure(dampingCoefficient, b, size);
        iirDampingFilter.SetFQ(FrequencyApproximation.Accurate, dampingF, 0.5f);
        float compensationTarget = 1.0f - StmDsp.Interpolate(ElementsTables.SvfShift, dampingCutoff, 1.0f);
        float compensationValue = previousDampingCompensation;
        float compensationIncrement = (compensationTarget - previousDampingCompensation) / (float)size;

        Span<float> one = stackalloc float[1];
        for (int n = 0; n < size; n++)
        {
            srcPhase += srcRatio;
            if (srcPhase > 1.0f)
            {
                srcPhase -= 1.0f;
                delayValue += delayIncrement;
                positionValue += positionIncrement;
                float d = delayValue;
                float combDelay = d * positionValue;
                compensationValue += compensationIncrement;
                d *= compensationValue;   // IIR delay.
                d -= 1.0f;   // FIR delay.
                float s;
                if (enableDispersion)
                {
                    float noise = (2.0f * random.GetFloat()) - 1.0f;
                    noise *= 1.0f / (0.2f + noiseFilter);
                    dispersionNoise += noiseFilter * (noise - dispersionNoise);

                    dispersionValue += dispersionIncrement;
                    float disp = dispersionValue;
                    float stretchPoint = disp <= 0.0f ? 0.0f : disp * (2.0f - disp) * 0.475f;
                    float noiseAmount = disp > 0.75f ? 4.0f * (disp - 0.75f) : 0.0f;
                    float bridgeCurving = disp < 0.0f ? -disp : 0.0f;
                    noiseAmount = noiseAmount * noiseAmount * 0.025f;
                    float acBlockingAmount = bridgeCurving;
                    bridgeCurving = bridgeCurving * bridgeCurving * 0.01f;
                    float apGain = -0.618f * disp / (0.15f + Math.Abs(disp));
                    float delayFm = 1.0f;
                    delayFm += dispersionNoise * noiseAmount;
                    delayFm -= curvedBridge * bridgeCurving;
                    d *= delayFm;
                    float apDelay = d * stretchPoint;
                    float mainDelay = d - apDelay;
                    if (apDelay >= 4.0f && mainDelay >= 4.0f)
                    {
                        s = line.ReadHermite(mainDelay);
                        s = stretch.Allpass(s, (int)apDelay, apGain);
                    }
                    else
                    {
                        s = line.ReadHermite(d);
                    }

                    one[0] = s;
                    dcBlocker.Process(one);
                    s += acBlockingAmount * (one[0] - s);
                    float value = Math.Abs(s) - 0.025f;
                    float sign = s > 0.0f ? 1.0f : -1.5f;
                    curvedBridge = (Math.Abs(value) + value) * sign;
                }
                else
                {
                    s = line.ReadHermite(d);
                }

                s += input[n];   // When f0 < 11.7 Hz, causes ugly bitcrushing on the input!
                s = firDampingFilter.Process(s);
                s = iirDampingFilter.Process(FilterMode.LowPass, s);
                line.Write(s);
                outSample1 = outSample0;
                auxSample1 = auxSample0;
                outSample0 = s;
                auxSample0 = line.Read(combDelay);
            }

            output[n] += StmDsp.Crossfade(outSample1, outSample0, srcPhase);
            aux[n] += StmDsp.Crossfade(auxSample1, auxSample0, srcPhase);
        }

        delay = delayValue;
        clampedPosition = positionValue;
        previousDispersion = dispersionValue;
        previousDampingCompensation = compensationValue;
    }
}
