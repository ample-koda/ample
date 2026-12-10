// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/grain_engine.h, plaits/dsp/engine/grain_engine.cc.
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
/// Granular formant oscillator: two grainlets (formant sines in a windowed carrier). HARMONICS: the ratio between the two formants,
/// TIMBRE: the formant frequency, MORPH: the shape of the window. AUX: Z synthesis (a filtered waveform reset by the carrier).
/// </summary>
internal sealed class GrainEngine : Engine
{
    private readonly GrainletOscillator[] grainlet = [new(), new()];
    private readonly ZOscillator zOscillator = new();
    private readonly OnePole[] dcBlocker = [new(), new()];

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        grainlet[0].Init();
        grainlet[1].Init();
        zOscillator.Init();
        dcBlocker[0].Init();
        dcBlocker[1].Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        float root = parameters.Note;
        float f0 = PlaitsDsp.NoteToFrequency(root);
        float f1 = PlaitsDsp.NoteToFrequency(24.0f + (84.0f * parameters.Timbre));
        float ratio = Units.SemitonesToRatio(-24.0f + (48.0f * parameters.Harmonics));
        float carrierBleed = parameters.Harmonics < 0.5f ? 1.0f - (2.0f * parameters.Harmonics) : 0.0f;
        float carrierBleedFixed = carrierBleed * (2.0f - carrierBleed);
        float carrierShape = 0.33f + ((parameters.Morph - 0.33f) * MathF.Max(1.0f - (f0 * 24.0f), 0.0f));
        grainlet[0].Render(f0, f1, carrierShape, carrierBleedFixed, output);
        grainlet[1].Render(f0, f1 * ratio, carrierShape, carrierBleedFixed, aux);
        dcBlocker[0].SetF(FrequencyApproximation.Dirty, 0.3f * f0);
        for (int i = 0; i < output.Length; i++) output[i] = dcBlocker[0].Process(FilterMode.HighPass, output[i] + aux[i]);
        float cutoff = PlaitsDsp.NoteToFrequency(root + (96.0f * parameters.Timbre));
        zOscillator.Render(f0, cutoff, parameters.Morph, parameters.Harmonics, aux);
        dcBlocker[1].SetF(FrequencyApproximation.Dirty, 0.3f * f0);
        for (int i = 0; i < aux.Length; i++) aux[i] = dcBlocker[1].Process(FilterMode.HighPass, aux[i]);
    }
}
