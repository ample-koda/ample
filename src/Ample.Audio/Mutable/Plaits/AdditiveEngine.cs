// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/additive_engine.h, plaits/dsp/engine/additive_engine.cc, plaits/dsp/oscillator/harmonic_oscillator.h.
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
/// Harmonic oscillator: 24 sine harmonics (AUX: the 8 harmonics of a drawbar organ). HARMONICS: the number of bumps in the spectrum,
/// TIMBRE: the most prominent harmonic, MORPH: the width of the spectral peak.
/// </summary>
internal sealed class AdditiveEngine : Engine
{
    private const int HarmonicBatchSize = 12;
    private const int NumHarmonics = 36;
    private static readonly int[] IntegerHarmonics = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23];
    private static readonly int[] OrganHarmonics = [0, 1, 2, 3, 5, 7, 9, 11];

    private readonly HarmonicOscillator[] harmonicOscillator = [new(HarmonicBatchSize), new(HarmonicBatchSize), new(HarmonicBatchSize)];
    private readonly float[] amplitudes = new float[NumHarmonics];

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        foreach (HarmonicOscillator h in harmonicOscillator) h.Init();
    }

    /// <inheritdoc/>
    public override void Reset() => Array.Clear(amplitudes);

    private static void UpdateAmplitudes(float centroid, float slope, float bumps, Span<float> amplitudes, int[] harmonicIndices)
    {
        int numHarmonics = harmonicIndices.Length;
        float n = numHarmonics - 1.0f;
        float margin = ((1.0f / slope) - 1.0f) / (1.0f + bumps);
        float center = (centroid * (n + margin)) - (0.5f * margin);
        float sum = 0.001f;
        for (int i = 0; i < numHarmonics; i++)
        {
            float order = MathF.Abs(i - center) * slope;
            float gain = 1.0f - order;
            gain += MathF.Abs(gain);
            gain *= gain;
            float b = 0.25f + (order * bumps);
            float bumpFactor = 1.0f + PlaitsDsp.Sine(b);
            gain *= bumpFactor;
            gain *= gain;
            gain *= gain;
            int j = harmonicIndices[i];
            StmDsp.OnePole(ref amplitudes[j], gain, 0.001f);
            sum += amplitudes[j];
        }

        sum = 1.0f / sum;
        for (int i = 0; i < numHarmonics; i++) amplitudes[harmonicIndices[i]] *= sum;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float centroid = parameters.Timbre;
        float rawBumps = parameters.Harmonics;
        float rawSlope = (1.0f - (0.6f * rawBumps)) * parameters.Morph;
        float slope = 0.01f + (1.99f * rawSlope * rawSlope * rawSlope);
        float bumps = 16.0f * rawBumps * rawBumps;
        UpdateAmplitudes(centroid, slope, bumps, amplitudes, IntegerHarmonics);
        harmonicOscillator[0].Render(1, f0, amplitudes.AsSpan(0), output);
        harmonicOscillator[1].Render(13, f0, amplitudes.AsSpan(12), output);
        UpdateAmplitudes(centroid, slope, bumps, amplitudes.AsSpan(24), OrganHarmonics);
        harmonicOscillator[2].Render(1, f0, amplitudes.AsSpan(24), aux);
    }
}

/// <summary>A batch of sine harmonics from one phase, by the Chebyshev recurrence.</summary>
internal sealed class HarmonicOscillator(int numHarmonics)
{
    private readonly float[] amplitude = new float[numHarmonics];
    private readonly float[] increment = new float[numHarmonics];
    private float phase, frequency;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        frequency = 0.0f;
        Array.Clear(amplitude);
    }

    /// <summary>Renders the harmonics from <paramref name="firstHarmonicIndex"/> on; the first batch writes, the others add.</summary>
    public void Render(int firstHarmonicIndex, float f, ReadOnlySpan<float> amplitudes, Span<float> output)
    {
        int size = output.Length;
        if (f >= 0.5f) f = 0.5f;
        ParameterInterpolator fm = new(ref frequency, f, size);
        for (int i = 0; i < numHarmonics; i++)
        {
            float hf = f * (firstHarmonicIndex + i);
            if (hf >= 0.5f) hf = 0.5f;
            increment[i] = ((amplitudes[i] * (1.0f - (hf * 2.0f))) - amplitude[i]) / size;
        }

        for (int n = 0; n < size; n++)
        {
            phase += fm.Next();
            if (phase >= 1.0f) phase -= 1.0f;
            float twoX = 2.0f * PlaitsDsp.SineNoWrap(phase);
            float previous, current;
            if (firstHarmonicIndex == 1)
            {
                previous = 1.0f;
                current = twoX * 0.5f;
            }
            else
            {
                float k = firstHarmonicIndex;
                previous = PlaitsDsp.Sine((phase * (k - 1.0f)) + 0.25f);
                current = PlaitsDsp.Sine(phase * k);
            }

            float sum = 0.0f;
            for (int i = 0; i < numHarmonics; i++)
            {
                amplitude[i] += increment[i];
                sum += amplitude[i] * current;
                float temp = current;
                current = (twoX * current) - previous;
                previous = temp;
            }

            if (firstHarmonicIndex == 1) output[n] = sum;
            else output[n] += sum;
        }
    }
}
