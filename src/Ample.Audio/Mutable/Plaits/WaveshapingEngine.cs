// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/waveshaping_engine.h, plaits/dsp/engine/waveshaping_engine.cc.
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
/// Waveshaping: a slope oscillator through a waveshaper and a wavefolder. HARMONICS: the waveshaper, TIMBRE: the fold amount, MORPH: the
/// asymmetry of the slope. AUX: a sine folded into overtones.
/// </summary>
internal sealed class WaveshapingEngine : Engine
{
    private readonly Oscillator slope = new();
    private readonly Oscillator triangle = new();
    private float previousShape, previousWavefolderGain, previousOvertoneGain;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        slope.Init();
        triangle.Init();
        previousShape = previousWavefolderGain = previousOvertoneGain = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    private static float Tame(float f0, float harmonics, float order)
    {
        f0 *= harmonics;
        float maxF = 0.5f / order;
        float maxAmount = StmDsp.Constrain(1.0f - ((f0 - maxF) / (0.5f - maxF)), 0.0f, 1.0f);
        return maxAmount * maxAmount * maxAmount;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float pw = (parameters.Morph * 0.45f) + 0.5f;
        slope.Render(OscillatorShape.Slope, f0, pw, output);
        triangle.Render(OscillatorShape.Slope, f0, 0.5f, aux);
        float slopeAmount = 3.0f + (MathF.Abs(parameters.Morph - 0.5f) * 5.0f);
        float shapeAmount = MathF.Abs(parameters.Harmonics - 0.5f) * 2.0f;
        float shapeAmountAttenuation = Tame(f0, slopeAmount, 16.0f);
        float wavefolderGain = parameters.Timbre;
        float wavefolderGainAttenuation = Tame(f0, slopeAmount * (3.0f + (shapeAmount * shapeAmountAttenuation * 5.0f)), 12.0f);
        ParameterInterpolator shapeModulation = new(ref previousShape, 0.5f + ((parameters.Harmonics - 0.5f) * shapeAmountAttenuation), size);
        ParameterInterpolator wfGainModulation = new(ref previousWavefolderGain, 0.03f + (0.46f * wavefolderGain * wavefolderGainAttenuation), size);
        float overtoneGain = parameters.Timbre * (2.0f - parameters.Timbre);
        ParameterInterpolator overtoneGainModulation = new(ref previousOvertoneGain, overtoneGain * (2.0f - overtoneGain), size);
        for (int i = 0; i < size; i++)
        {
            float shape = shapeModulation.Next() * 3.9999f;
            int shapeIntegral = (int)shape;
            float shapeFractional = shape - shapeIntegral;
            short[] shape1 = PlaitsTables.Waveshapers[shapeIntegral];
            short[] shape2 = PlaitsTables.Waveshapers[shapeIntegral + 1];
            float wsIndex = (127.0f * output[i]) + 128.0f;
            int wsIndexIntegral = (int)wsIndex;
            float wsIndexFractional = wsIndex - wsIndexIntegral;
            wsIndexIntegral &= 255;
            float x0 = shape1[wsIndexIntegral] / 32768.0f;
            float x1 = shape1[wsIndexIntegral + 1] / 32768.0f;
            float x = x0 + ((x1 - x0) * wsIndexFractional);
            float y0 = shape2[wsIndexIntegral] / 32768.0f;
            float y1 = shape2[wsIndexIntegral + 1] / 32768.0f;
            float y = y0 + ((y1 - y0) * wsIndexFractional);
            float mix = x + ((y - x) * shapeFractional);
            float index = (mix * wfGainModulation.Next()) + 0.5f;
            float f = StmDsp.InterpolateHermite(PlaitsTables.Fold, 1, index, 512.0f);
            float f2 = -StmDsp.InterpolateHermite(PlaitsTables.Fold2, 1, index, 512.0f);
            float sine = PlaitsDsp.Sine((aux[i] * 0.25f) + 0.5f);
            output[i] = f;
            aux[i] = sine + ((f2 - sine) * overtoneGainModulation.Next());
        }
    }
}
