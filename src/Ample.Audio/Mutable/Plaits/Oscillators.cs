// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/oscillator/oscillator.h, plaits/dsp/oscillator/variable_shape_oscillator.h,
// plaits/dsp/oscillator/variable_saw_oscillator.h, plaits/dsp/oscillator/sine_oscillator.h,
// plaits/dsp/oscillator/formant_oscillator.h.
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

/// <summary>The waveforms of <see cref="Oscillator"/>.</summary>
internal enum OscillatorShape
{
    /// <summary>A band-limited impulse train.</summary>
    ImpulseTrain,

    /// <summary>A saw.</summary>
    Saw,

    /// <summary>A triangle.</summary>
    Triangle,

    /// <summary>A triangle with a variable slope.</summary>
    Slope,

    /// <summary>A square with a variable width.</summary>
    Square,

    /// <summary>A square with its low end taken off.</summary>
    SquareBright,

    /// <summary>An integrated square.</summary>
    SquareDark,

    /// <summary>A square integrated into a triangle.</summary>
    SquareTriangle,
}

/// <summary>A single-waveform oscillator with optional audio-rate linear FM, through zero.</summary>
internal sealed class Oscillator
{
    private float phase, nextSample, lpState, hpState, frequencyState, pwState;
    private bool high;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.5f;
        nextSample = 0.0f;
        lpState = 1.0f;
        hpState = 0.0f;
        high = true;
        frequencyState = 0.001f;
        pwState = 0.5f;
    }

    /// <summary>Renders without external FM.</summary>
    public void Render(OscillatorShape shape, float frequency, float pw, Span<float> output) => Render(shape, frequency, pw, default, false, output);

    /// <summary>Renders with an external FM buffer (through-zero) when <paramref name="fm"/> is not empty.</summary>
    public void Render(OscillatorShape shape, float frequency, float pw, ReadOnlySpan<float> fm, Span<float> output) =>
        Render(shape, frequency, pw, fm, !fm.IsEmpty, output);

    private void Render(OscillatorShape shape, float frequency, float pw, ReadOnlySpan<float> externalFm, bool hasExternalFm, Span<float> output)
    {
        bool throughZeroFm = hasExternalFm;
        if (!hasExternalFm)
        {
            frequency = StmDsp.Constrain(frequency, PlaitsDsp.MinFrequency, PlaitsDsp.MaxFrequency);
            pw = StmDsp.Constrain(pw, MathF.Abs(frequency) * 2.0f, 1.0f - (2.0f * MathF.Abs(frequency)));
        }

        ParameterInterpolator fm = new(ref frequencyState, frequency, output.Length);
        ParameterInterpolator pwm = new(ref pwState, pw, output.Length);
        float next = nextSample;
        for (int n = 0; n < output.Length; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float f = fm.Next();
            if (hasExternalFm)
            {
                f *= 1.0f + externalFm[n];
                f = throughZeroFm
                    ? StmDsp.Constrain(f, -PlaitsDsp.MaxFrequency, PlaitsDsp.MaxFrequency)
                    : StmDsp.Constrain(f, PlaitsDsp.MinFrequency, PlaitsDsp.MaxFrequency);
            }

            float p = shape is OscillatorShape.SquareTriangle or OscillatorShape.Triangle ? 0.5f : pwm.Next();
            if (hasExternalFm) p = StmDsp.Constrain(p, MathF.Abs(f) * 2.0f, 1.0f - (2.0f * MathF.Abs(f)));
            phase += f;
            if (shape <= OscillatorShape.Saw)
            {
                if (phase >= 1.0f)
                {
                    phase -= 1.0f;
                    float t = phase / f;
                    thisSample -= Polyblep.ThisBlepSample(t);
                    next -= Polyblep.NextBlepSample(t);
                }
                else if (throughZeroFm && phase < 0.0f)
                {
                    float t = phase / f;
                    phase += 1.0f;
                    thisSample += Polyblep.ThisBlepSample(t);
                    next += Polyblep.NextBlepSample(t);
                }

                next += phase;
                if (shape == OscillatorShape.Saw)
                {
                    output[n] = (2.0f * thisSample) - 1.0f;
                }
                else
                {
                    lpState += 0.25f * (hpState - thisSample - lpState);
                    output[n] = 4.0f * lpState;
                    hpState = thisSample;
                }
            }
            else if (shape <= OscillatorShape.Slope)
            {
                float slopeUp = 2.0f, slopeDown = 2.0f;
                if (shape == OscillatorShape.Slope)
                {
                    slopeUp = 1.0f / p;
                    slopeDown = 1.0f / (1.0f - p);
                }

                if (high ^ (phase < p))
                {
                    float t = (phase - p) / f;
                    float discontinuity = (slopeUp + slopeDown) * f;
                    if (throughZeroFm && f < 0.0f) discontinuity = -discontinuity;
                    thisSample -= Polyblep.ThisIntegratedBlepSample(t) * discontinuity;
                    next -= Polyblep.NextIntegratedBlepSample(t) * discontinuity;
                    high = phase < p;
                }

                if (phase >= 1.0f)
                {
                    phase -= 1.0f;
                    float t = phase / f;
                    float discontinuity = (slopeUp + slopeDown) * f;
                    thisSample += Polyblep.ThisIntegratedBlepSample(t) * discontinuity;
                    next += Polyblep.NextIntegratedBlepSample(t) * discontinuity;
                    high = true;
                }
                else if (throughZeroFm && phase < 0.0f)
                {
                    float t = phase / f;
                    phase += 1.0f;
                    float discontinuity = (slopeUp + slopeDown) * f;
                    thisSample -= Polyblep.ThisIntegratedBlepSample(t) * discontinuity;
                    next -= Polyblep.NextIntegratedBlepSample(t) * discontinuity;
                    high = false;
                }

                next += high ? phase * slopeUp : 1.0f - ((phase - p) * slopeDown);
                output[n] = (2.0f * thisSample) - 1.0f;
            }
            else
            {
                if (high ^ (phase >= p))
                {
                    float t = (phase - p) / f;
                    float discontinuity = 1.0f;
                    if (throughZeroFm && f < 0.0f) discontinuity = -discontinuity;
                    thisSample += Polyblep.ThisBlepSample(t) * discontinuity;
                    next += Polyblep.NextBlepSample(t) * discontinuity;
                    high = phase >= p;
                }

                if (phase >= 1.0f)
                {
                    phase -= 1.0f;
                    float t = phase / f;
                    thisSample -= Polyblep.ThisBlepSample(t);
                    next -= Polyblep.NextBlepSample(t);
                    high = false;
                }
                else if (throughZeroFm && phase < 0.0f)
                {
                    float t = phase / f;
                    phase += 1.0f;
                    thisSample += Polyblep.ThisBlepSample(t);
                    next += Polyblep.NextBlepSample(t);
                    high = true;
                }

                next += phase < p ? 0.0f : 1.0f;
                if (shape == OscillatorShape.SquareTriangle)
                {
                    float integratorCoefficient = f * 0.0625f;
                    thisSample = 128.0f * (thisSample - 0.5f);
                    lpState += integratorCoefficient * (thisSample - lpState);
                    output[n] = lpState;
                }
                else if (shape == OscillatorShape.SquareDark)
                {
                    float integratorCoefficient = f * 2.0f;
                    thisSample = 4.0f * (thisSample - 0.5f);
                    lpState += integratorCoefficient * (thisSample - lpState);
                    output[n] = lpState;
                }
                else if (shape == OscillatorShape.SquareBright)
                {
                    float integratorCoefficient = f * 2.0f;
                    thisSample = (2.0f * thisSample) - 1.0f;
                    lpState += integratorCoefficient * (thisSample - lpState);
                    output[n] = (thisSample - lpState) * 0.5f;
                }
                else
                {
                    thisSample = (2.0f * thisSample) - 1.0f;
                    output[n] = thisSample;
                }
            }
        }

        nextSample = next;
    }
}

/// <summary>
/// A continuously variable waveform, triangle to saw to square, with variable slope and pulse width, and an optional hard sync to a master
/// frequency; it can also output the master phase plus the slave signal (for phase distortion).
/// </summary>
internal sealed class VariableShapeOscillator
{
    private float masterPhase, slavePhase, nextSample, previousPw;
    private bool high;
    private float masterFrequencyState, slaveFrequencyState, pwState, waveshapeState, phaseModulationState;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        masterPhase = 0.0f;
        slavePhase = 0.0f;
        nextSample = 0.0f;
        previousPw = 0.5f;
        high = false;
        masterFrequencyState = 0.0f;
        slaveFrequencyState = 0.01f;
        pwState = 0.5f;
        waveshapeState = 0.0f;
        phaseModulationState = 0.0f;
    }

    /// <summary>Sets the master phase.</summary>
    public void SetMasterPhase(float phase) => masterPhase = phase;

    /// <summary>Renders without sync.</summary>
    public void Render(float frequency, float pw, float waveshape, Span<float> output) =>
        Render(false, false, 0.0f, frequency, pw, waveshape, 0.0f, output);

    /// <summary>Renders synced to a master frequency.</summary>
    public void Render(float masterFrequency, float frequency, float pw, float waveshape, Span<float> output) =>
        Render(true, false, masterFrequency, frequency, pw, waveshape, 0.0f, output);

    /// <summary>Renders, with sync and phase output chosen by the flags (the template parameters of the source).</summary>
    public void Render(
        bool enableSync, bool outputPhase, float masterFrequency, float frequency, float pw, float waveshape, float phaseModulationAmount, Span<float> output)
    {
        if (masterFrequency >= PlaitsDsp.MaxFrequency) masterFrequency = PlaitsDsp.MaxFrequency;
        if (frequency >= PlaitsDsp.MaxFrequency) frequency = PlaitsDsp.MaxFrequency;
        if (frequency >= 0.25f) pw = 0.5f;
        else pw = StmDsp.Constrain(pw, frequency * 2.0f, 1.0f - (2.0f * frequency));

        int size = output.Length;
        ParameterInterpolator masterFm = new(ref masterFrequencyState, masterFrequency, size);
        ParameterInterpolator fm = new(ref slaveFrequencyState, frequency, size);
        ParameterInterpolator pwm = new(ref pwState, pw, size);
        ParameterInterpolator waveshapeModulation = new(ref waveshapeState, waveshape, size);
        ParameterInterpolator phaseModulation = new(ref phaseModulationState, phaseModulationAmount, size);
        float next = nextSample;
        for (int n = 0; n < size; n++)
        {
            bool reset = false;
            bool transitionDuringReset = false;
            float resetTime = 0.0f;
            float thisSample = next;
            next = 0.0f;
            float masterF = masterFm.Next();
            float slaveF = fm.Next();
            float p = pwm.Next();
            float shape = waveshapeModulation.Next();
            float squareAmount = MathF.Max(shape - 0.5f, 0.0f) * 2.0f;
            float triangleAmount = MathF.Max(1.0f - (shape * 2.0f), 0.0f);
            float slopeUp = 1.0f / p;
            float slopeDown = 1.0f / (1.0f - p);
            if (enableSync)
            {
                masterPhase += masterF;
                if (masterPhase >= 1.0f)
                {
                    masterPhase -= 1.0f;
                    resetTime = masterPhase / masterF;
                    float slavePhaseAtReset = slavePhase + ((1.0f - resetTime) * slaveF);
                    reset = true;
                    if (slavePhaseAtReset >= 1.0f)
                    {
                        slavePhaseAtReset -= 1.0f;
                        transitionDuringReset = true;
                    }

                    if (!high && slavePhaseAtReset >= p) transitionDuringReset = true;
                    float value = ComputeNaiveSample(slavePhaseAtReset, p, slopeUp, slopeDown, triangleAmount, squareAmount);
                    thisSample -= value * Polyblep.ThisBlepSample(resetTime);
                    next -= value * Polyblep.NextBlepSample(resetTime);
                }
            }
            else if (outputPhase)
            {
                masterPhase += masterF;
                if (masterPhase >= 1.0f) masterPhase -= 1.0f;
            }

            slavePhase += slaveF;
            while (transitionDuringReset || !reset)
            {
                if (!high)
                {
                    if (slavePhase < p) break;
                    float t = (slavePhase - p) / (previousPw - p + slaveF);
                    float triangleStep = (slopeUp + slopeDown) * slaveF;
                    triangleStep *= triangleAmount;
                    thisSample += squareAmount * Polyblep.ThisBlepSample(t);
                    next += squareAmount * Polyblep.NextBlepSample(t);
                    thisSample -= triangleStep * Polyblep.ThisIntegratedBlepSample(t);
                    next -= triangleStep * Polyblep.NextIntegratedBlepSample(t);
                    high = true;
                }

                if (high)
                {
                    if (slavePhase < 1.0f) break;
                    slavePhase -= 1.0f;
                    float t = slavePhase / slaveF;
                    float triangleStep = (slopeUp + slopeDown) * slaveF;
                    triangleStep *= triangleAmount;
                    thisSample -= (1.0f - triangleAmount) * Polyblep.ThisBlepSample(t);
                    next -= (1.0f - triangleAmount) * Polyblep.NextBlepSample(t);
                    thisSample += triangleStep * Polyblep.ThisIntegratedBlepSample(t);
                    next += triangleStep * Polyblep.NextIntegratedBlepSample(t);
                    high = false;
                }
            }

            if (enableSync && reset)
            {
                slavePhase = resetTime * slaveF;
                high = false;
            }

            next += ComputeNaiveSample(slavePhase, p, slopeUp, slopeDown, triangleAmount, squareAmount);
            previousPw = p;
            if (outputPhase)
            {
                float phasor = masterPhase;
                if (enableSync)
                {
                    // a trick to prevent discontinuities when the phase wraps around
                    float w = 4.0f * (1.0f - masterPhase) * masterPhase;
                    thisSample *= w * (2.0f - w);

                    // some asymmetry on the main phasor too
                    float p2 = phasor * phasor;
                    phasor += ((p2 * p2) - phasor) * MathF.Abs(p - 0.5f) * 2.0f;
                }

                output[n] = phasor + (phaseModulation.Next() * thisSample);
            }
            else
            {
                output[n] = (2.0f * thisSample) - 1.0f;
            }
        }

        nextSample = next;
    }

    private static float ComputeNaiveSample(float phase, float pw, float slopeUp, float slopeDown, float triangleAmount, float squareAmount)
    {
        float saw = phase;
        float square = phase < pw ? 0.0f : 1.0f;
        float triangle = phase < pw ? phase * slopeUp : 1.0f - ((phase - pw) * slopeDown);
        saw += (square - saw) * squareAmount;
        saw += (triangle - saw) * triangleAmount;
        return saw;
    }
}

/// <summary>A saw with a variable slope or notch.</summary>
internal sealed class VariableSawOscillator
{
    private const float NotchDepth = 0.2f;
    private float phase, nextSample, previousPw, frequencyState, pwState, waveshapeState;
    private bool high;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        nextSample = 0.0f;
        previousPw = 0.5f;
        high = false;
        frequencyState = 0.01f;
        pwState = 0.5f;
        waveshapeState = 0.0f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float frequency, float pw, float waveshape, Span<float> output)
    {
        if (frequency >= PlaitsDsp.MaxFrequency) frequency = PlaitsDsp.MaxFrequency;
        if (frequency >= 0.25f) pw = 0.5f;
        else pw = StmDsp.Constrain(pw, frequency * 2.0f, 1.0f - (2.0f * frequency));

        int size = output.Length;
        ParameterInterpolator fm = new(ref frequencyState, frequency, size);
        ParameterInterpolator pwm = new(ref pwState, pw, size);
        ParameterInterpolator waveshapeModulation = new(ref waveshapeState, waveshape, size);
        float next = nextSample;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float f = fm.Next();
            float p = pwm.Next();
            float shape = waveshapeModulation.Next();
            float triangleAmount = shape;
            float notchAmount = 1.0f - shape;
            float slopeUp = 1.0f / p;
            float slopeDown = 1.0f / (1.0f - p);
            phase += f;
            if (!high && phase >= p)
            {
                float triangleStep = (slopeUp + slopeDown) * f * triangleAmount;
                float notch = (NotchDepth + 1.0f - p) * notchAmount;
                float t = (phase - p) / (previousPw - p + f);
                thisSample += notch * Polyblep.ThisBlepSample(t);
                next += notch * Polyblep.NextBlepSample(t);
                thisSample -= triangleStep * Polyblep.ThisIntegratedBlepSample(t);
                next -= triangleStep * Polyblep.NextIntegratedBlepSample(t);
                high = true;
            }
            else if (phase >= 1.0f)
            {
                phase -= 1.0f;
                float triangleStep = (slopeUp + slopeDown) * f * triangleAmount;
                float notch = (NotchDepth + 1.0f) * notchAmount;
                float t = phase / f;
                thisSample -= notch * Polyblep.ThisBlepSample(t);
                next -= notch * Polyblep.NextBlepSample(t);
                thisSample += triangleStep * Polyblep.ThisIntegratedBlepSample(t);
                next += triangleStep * Polyblep.NextIntegratedBlepSample(t);
                high = false;
            }

            next += ComputeNaiveSample(phase, p, slopeUp, slopeDown, triangleAmount, notchAmount);
            previousPw = p;
            output[n] = ((2.0f * thisSample) - 1.0f) / (1.0f + NotchDepth);
        }

        nextSample = next;
    }

    private static float ComputeNaiveSample(float phase, float pw, float slopeUp, float slopeDown, float triangleAmount, float notchAmount)
    {
        float notchSaw = phase < pw ? phase : 1.0f + NotchDepth;
        float triangle = phase < pw ? phase * slopeUp : 1.0f - ((phase - pw) * slopeDown);
        return (notchSaw * notchAmount) + (triangle * triangleAmount);
    }
}

/// <summary>A sine from the table.</summary>
internal sealed class SineOscillator
{
    private float phase, frequencyState, amplitudeState;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        frequencyState = 0.0f;
        amplitudeState = 0.0f;
    }

    /// <summary>The next sample at a frequency.</summary>
    public float Next(float frequency)
    {
        if (frequency >= 0.5f) frequency = 0.5f;
        phase += frequency;
        if (phase >= 1.0f) phase -= 1.0f;
        return PlaitsDsp.SineNoWrap(phase);
    }

    /// <summary>The next sine and cosine at a frequency and amplitude.</summary>
    public void Next(float frequency, float amplitude, out float sin, out float cos)
    {
        if (frequency >= 0.5f) frequency = 0.5f;
        phase += frequency;
        if (phase >= 1.0f) phase -= 1.0f;
        sin = amplitude * PlaitsDsp.SineNoWrap(phase);
        cos = amplitude * PlaitsDsp.SineNoWrap(phase + 0.25f);
    }

    /// <summary>Adds a block times an amplitude to the output.</summary>
    public void Render(float frequency, float amplitude, Span<float> output) => RenderInternal(true, frequency, amplitude, output);

    /// <summary>Writes a block.</summary>
    public void Render(float frequency, Span<float> output) => RenderInternal(false, frequency, 1.0f, output);

    private void RenderInternal(bool additive, float frequency, float amplitude, Span<float> output)
    {
        if (frequency >= 0.5f) frequency = 0.5f;
        ParameterInterpolator fm = new(ref frequencyState, frequency, output.Length);
        ParameterInterpolator am = new(ref amplitudeState, amplitude, output.Length);
        for (int n = 0; n < output.Length; n++)
        {
            phase += fm.Next();
            if (phase >= 1.0f) phase -= 1.0f;
            float s = PlaitsDsp.SineNoWrap(phase);
            if (additive) output[n] += am.Next() * s;
            else output[n] = s;
        }
    }
}

/// <summary>A sine by the magic circle; it may glitch a little under heavy frequency modulation.</summary>
internal sealed class FastSineOscillator
{
    private float x, y, epsilonState, amplitudeState;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        x = 1.0f;
        y = 0.0f;
        epsilonState = 0.0f;
        amplitudeState = 0.0f;
    }

    /// <summary>2 sin(pi f) by a third-order polynomial.</summary>
    public static float Fast2Sin(float f)
    {
        float fPi = f * OnePole.PiF;
        return fPi * (2.0f - ((2.0f * 0.96f / 6.0f) * fPi * fPi));
    }

    /// <summary>Writes a block.</summary>
    public void Render(float frequency, Span<float> output) => RenderInternal(0, frequency, 1.0f, output, default);

    /// <summary>Adds a block times an amplitude.</summary>
    public void Render(float frequency, float amplitude, Span<float> output) => RenderInternal(1, frequency, amplitude, output, default);

    /// <summary>Writes the sine and the cosine of a block.</summary>
    public void RenderQuadrature(float frequency, float amplitude, Span<float> outX, Span<float> outY) =>
        RenderInternal(2, frequency, amplitude, outX, outY);

    private void RenderInternal(int mode, float frequency, float amplitude, Span<float> output, Span<float> output2)
    {
        if (frequency >= 0.25f)
        {
            frequency = 0.25f;
            amplitude = 0.0f;
        }
        else
        {
            amplitude *= 1.0f - (frequency * 4.0f);
        }

        ParameterInterpolator epsilon = new(ref epsilonState, Fast2Sin(frequency), output.Length);
        ParameterInterpolator am = new(ref amplitudeState, amplitude, output.Length);
        float lx = x, ly = y;
        float norm = (lx * lx) + (ly * ly);
        if (norm <= 0.5f || norm >= 2.0f)
        {
            float scale = Rsqrt.FastRsqrtCarmack(norm);
            lx *= scale;
            ly *= scale;
        }

        for (int n = 0; n < output.Length; n++)
        {
            float e = epsilon.Next();
            lx += e * ly;
            ly -= e * lx;
            if (mode == 1)
            {
                output[n] += am.Next() * lx;
            }
            else if (mode == 0)
            {
                output[n] = lx;
            }
            else
            {
                float a = am.Next();
                output[n] = lx * a;
                output2[n] = ly * a;
            }
        }

        x = lx;
        y = ly;
    }
}

/// <summary>A sine with an aliasing-free phase reset (a formant oscillator).</summary>
internal sealed class FormantOscillator
{
    private float carrierPhase, formantPhase, nextSample, carrierFrequencyState, formantFrequencyState, phaseShiftState;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        carrierPhase = 0.0f;
        formantPhase = 0.0f;
        nextSample = 0.0f;
        carrierFrequencyState = 0.0f;
        formantFrequencyState = 0.01f;
        phaseShiftState = 0.0f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float carrierFrequency, float formantFrequency, float phaseShift, Span<float> output)
    {
        if (carrierFrequency >= PlaitsDsp.MaxFrequency) carrierFrequency = PlaitsDsp.MaxFrequency;
        if (formantFrequency >= PlaitsDsp.MaxFrequency) formantFrequency = PlaitsDsp.MaxFrequency;
        ParameterInterpolator carrierFm = new(ref carrierFrequencyState, carrierFrequency, output.Length);
        ParameterInterpolator formantFm = new(ref formantFrequencyState, formantFrequency, output.Length);
        ParameterInterpolator pm = new(ref phaseShiftState, phaseShift, output.Length);
        float next = nextSample;
        for (int n = 0; n < output.Length; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float cf = carrierFm.Next();
            float ff = formantFm.Next();
            carrierPhase += cf;
            if (carrierPhase >= 1.0f)
            {
                carrierPhase -= 1.0f;
                float resetTime = carrierPhase / cf;
                float formantPhaseAtReset = formantPhase + ((1.0f - resetTime) * ff);
                float before = PlaitsDsp.Sine(formantPhaseAtReset + pm.Subsample(1.0f - resetTime));
                float after = PlaitsDsp.Sine(0.0f + pm.Subsample(1.0f));
                float discontinuity = after - before;
                thisSample += discontinuity * Polyblep.ThisBlepSample(resetTime);
                next += discontinuity * Polyblep.NextBlepSample(resetTime);
                formantPhase = resetTime * ff;
            }
            else
            {
                formantPhase += ff;
                if (formantPhase >= 1.0f) formantPhase -= 1.0f;
            }

            float shift = pm.Next();
            next += PlaitsDsp.Sine(formantPhase + shift);
            output[n] = thisSample;
        }

        nextSample = next;
    }
}
