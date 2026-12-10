// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine2/virtual_analog_vcf_engine.h, plaits/dsp/engine2/virtual_analog_vcf_engine.cc,
// plaits/dsp/engine2/phase_distortion_engine.h, plaits/dsp/engine2/phase_distortion_engine.cc.
// A modification; not endorsed by the author.
//
// Copyright 2021 Emilie Gillet.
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
/// Virtual analog with a filter: a variable-shape oscillator and a sub through two state variable filters. HARMONICS: the resonance and
/// filter character, TIMBRE: the cutoff, MORPH: the waveform and sub level. AUX: the high-pass output.
/// </summary>
internal sealed class VirtualAnalogVcfEngine : Engine
{
    private readonly Svf[] svf = [new(), new()];
    private readonly VariableShapeOscillator oscillator = new();
    private readonly VariableShapeOscillator subOscillator = new();
    private float previousCutoff, previousStage2Gain, previousQ, previousGain, previousSubGain;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        oscillator.Init();
        subOscillator.Init();
        svf[0].Init();
        svf[1].Init();
        previousSubGain = previousCutoff = previousStage2Gain = previousQ = previousGain = 0.0f;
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
        float shape = StmDsp.Constrain(((parameters.Morph - 0.25f) * 2.0f) + 0.5f, 0.5f, 1.0f);
        float pw = ((parameters.Morph - 0.5f) * 2.0f) + 0.5f;
        if (parameters.Morph > 0.75f) pw = 2.5f - (parameters.Morph * 2.0f);
        pw = StmDsp.Constrain(pw, 0.5f, 0.98f);
        float subGain = MathF.Max(MathF.Abs(parameters.Morph - 0.5f) - 0.3f, 0.0f) * 5.0f;
        oscillator.Render(f0, pw, shape, output);
        subOscillator.Render(f0 * 0.501f, 0.5f, 1.0f, aux);
        float cutoffTarget = f0 * Units.SemitonesToRatio((parameters.Timbre - 0.2f) * 120.0f);
        float stage2GainTarget = StmDsp.Constrain(1.0f - ((parameters.Harmonics - 0.4f) * 4.0f), 0.0f, 1.0f);
        float resonance = 2.667f * MathF.Max(MathF.Abs(parameters.Harmonics - 0.5f) - 0.125f, 0.0f);
        float resonanceSqr = resonance * resonance;
        float qTarget = resonanceSqr * resonanceSqr * 48.0f;
        float gainTarget = StmDsp.Constrain(parameters.Harmonics - 0.7f + 0.85f, 0.7f - (resonanceSqr * 0.3f), 1.0f);
        ParameterInterpolator subGainModulation = new(ref previousSubGain, subGain, size);
        ParameterInterpolator cutoffModulation = new(ref previousCutoff, cutoffTarget, size);
        ParameterInterpolator stage2GainModulation = new(ref previousStage2Gain, stage2GainTarget, size);
        ParameterInterpolator qModulation = new(ref previousQ, qTarget, size);
        ParameterInterpolator gainModulation = new(ref previousGain, gainTarget, size);
        for (int i = 0; i < size; i++)
        {
            float cutoff = MathF.Min(cutoffModulation.Next(), 0.25f);
            float q = qModulation.Next();
            float stage2Gain = stage2GainModulation.Next();
            svf[0].SetFQ(FrequencyApproximation.Fast, cutoff, 0.5f + q);
            svf[1].SetFQ(FrequencyApproximation.Fast, cutoff, 0.5f + (0.025f * q));
            float gain = gainModulation.Next();
            float input = StmDsp.SoftClip((output[i] + (aux[i] * subGainModulation.Next())) * gain);
            svf[0].Process(FilterMode.LowPass, FilterMode.HighPass, input, out float lp, out float hp);
            lp = StmDsp.SoftClip(lp * gain);
            lp += stage2Gain * (StmDsp.SoftClip(svf[1].Process(FilterMode.LowPass, lp)) - lp);
            output[i] = lp;
            aux[i] = StmDsp.SoftClip(hp * gain);
        }
    }
}

/// <summary>
/// Phase distortion: a sine read through a synced variable-shape phase, at twice the rate. HARMONICS: the modulator ratio, TIMBRE: the
/// amount, MORPH: the pulse width of the distortion. AUX: the same without sync.
/// </summary>
internal sealed class PhaseDistortionEngine : Engine
{
    private readonly VariableShapeOscillator shaper = new();
    private readonly VariableShapeOscillator modulator = new();
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize * 4];

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        modulator.Init();
        shaper.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0 = 0.5f * PlaitsDsp.NoteToFrequency(parameters.Note);
        float modulatorF = MathF.Min(0.25f, f0 * Units.SemitonesToRatio(StmDsp.Interpolate(PlaitsTables.FmFrequencyQuantizer, parameters.Harmonics, 128.0f)));
        float pw = 0.5f + (parameters.Morph * 0.49f);
        float amount = 8.0f * parameters.Timbre * parameters.Timbre * (1.0f - (modulatorF * 3.8f));
        Span<float> synced = tempBuffer.AsSpan(0, 2 * size);
        Span<float> freeRunning = tempBuffer.AsSpan(2 * size, 2 * size);
        shaper.Render(true, true, f0, modulatorF, pw, 0.0f, amount, synced);
        modulator.Render(false, true, f0, modulatorF, pw, 0.0f, amount, freeRunning);
        for (int i = 0; i < size; i++)
        {
            output[i] = 0.5f * PlaitsDsp.Sine(synced[2 * i] + 0.25f);
            output[i] += 0.5f * PlaitsDsp.Sine(synced[(2 * i) + 1] + 0.25f);
            aux[i] = 0.5f * PlaitsDsp.Sine(freeRunning[2 * i] + 0.25f);
            aux[i] += 0.5f * PlaitsDsp.Sine(freeRunning[(2 * i) + 1] + 0.25f);
        }
    }
}
