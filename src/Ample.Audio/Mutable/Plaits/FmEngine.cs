// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/fm_engine.h, plaits/dsp/engine/fm_engine.cc.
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
/// Classic 2-operator FM (as in Braids, Rings and Elements), 4x oversampled. HARMONICS: the frequency ratio (quantized), TIMBRE: the
/// modulation index, MORPH: feedback (modulator feedback above the middle, phase feedback below). AUX: a sub-oscillator.
/// </summary>
internal sealed class FmEngine : Engine
{
    private uint carrierPhase, modulatorPhase, subPhase;
    private float previousCarrierFrequency, previousModulatorFrequency, previousAmount, previousFeedback, previousSample, subFir, carrierFir;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        carrierPhase = 0;
        modulatorPhase = 0;
        subPhase = 0;
        previousCarrierFrequency = PlaitsDsp.A0;
        previousModulatorFrequency = PlaitsDsp.A0;
        previousAmount = 0.0f;
        previousFeedback = 0.0f;
        previousSample = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float note = parameters.Note - 24.0f;
        float ratio = StmDsp.Interpolate(PlaitsTables.FmFrequencyQuantizer, parameters.Harmonics, 128.0f);
        float modulatorNote = note + ratio;
        float targetModulatorFrequency = StmDsp.Constrain(PlaitsDsp.NoteToFrequency(modulatorNote), 0.0f, 0.5f);

        // a lower maximum FM index for high notes, against aliasing
        float hfTaming = StmDsp.Constrain(1.0f - ((modulatorNote - 72.0f) * 0.025f), 0.0f, 1.0f);
        hfTaming *= hfTaming;
        ParameterInterpolator carrierFrequency = new(ref previousCarrierFrequency, PlaitsDsp.NoteToFrequency(note), size);
        ParameterInterpolator modulatorFrequency = new(ref previousModulatorFrequency, targetModulatorFrequency, size);
        ParameterInterpolator amountModulation = new(ref previousAmount, 2.0f * parameters.Timbre * parameters.Timbre * hfTaming, size);
        ParameterInterpolator feedbackModulation = new(ref previousFeedback, (2.0f * parameters.Morph) - 1.0f, size);
        float carrierTail = 0.0f, subTail = 0.0f;
        Downsampler carrierDownsampler = new(ref carrierFir, ref carrierTail);
        Downsampler subDownsampler = new(ref subFir, ref subTail);
        const float maxUint32 = 4294967296.0f;
        for (int n = 0; n < size; n++)
        {
            float amount = amountModulation.Next();
            float feedback = feedbackModulation.Next();
            float phaseFeedback = feedback < 0.0f ? 0.5f * feedback * feedback : 0.0f;
            uint carrierIncrement = PlaitsDsp.ToUInt32(maxUint32 * carrierFrequency.Next());
            float modulatorF = modulatorFrequency.Next();
            for (int j = 0; j < Downsampler.Oversampling; j++)
            {
                modulatorPhase = unchecked(modulatorPhase + PlaitsDsp.ToUInt32(maxUint32 * modulatorF * (1.0f + (previousSample * phaseFeedback))));
                carrierPhase = unchecked(carrierPhase + carrierIncrement);
                subPhase = unchecked(subPhase + (carrierIncrement >> 1));
                float modulatorFb = feedback > 0.0f ? 0.25f * feedback * feedback : 0.0f;
                float modulator = PlaitsDsp.SinePM(modulatorPhase, modulatorFb * previousSample);
                float carrier = PlaitsDsp.SinePM(carrierPhase, amount * modulator);
                float sub = PlaitsDsp.SinePM(subPhase, amount * carrier * 0.25f);
                StmDsp.OnePole(ref previousSample, carrier, 0.05f);
                carrierDownsampler.Accumulate(j, carrier);
                subDownsampler.Accumulate(j, sub);
            }

            output[n] = carrierDownsampler.Read();
            aux[n] = subDownsampler.Read();
        }
    }
}
