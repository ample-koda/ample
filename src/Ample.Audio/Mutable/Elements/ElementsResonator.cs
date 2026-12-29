// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/resonator.h and resonator.cc
// (https://github.com/pichenettes/eurorack).
//
// Copyright 2014 Emilie Gillet.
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

/// <summary>
/// The modal resonator of Elements: up to 64 band-pass modes whose spacing follows the geometry (stiffness), with banded waveguides for the
/// first eight modes that the bow drives, and a pickup position applied as a cosine weighting of the modes (center and a moving side channel).
/// </summary>
internal sealed class ElementsResonator
{
    private const int MaxModes = 64;
    private const int MaxBowedModes = 8;
    private const int MaxDelayLineSize = 1024;

    private readonly Svf[] f = new Svf[MaxModes];
    private readonly Svf[] fBow = new Svf[MaxBowedModes];
    private readonly DelayLine[] dBow = new DelayLine[MaxBowedModes];
    private readonly CosineOscillator amplitudes = new();
    private readonly CosineOscillator auxAmplitudes = new();
    private float frequency;
    private float geometry;
    private float brightness;
    private float position;
    private float previousPosition;
    private float damping;
    private float modulationFrequency;
    private float modulationOffset;
    private float lfoPhase;
    private float bowSignal;
    private int resolution;
    private int clockDivider;

    public ElementsResonator()
    {
        for (int i = 0; i < MaxModes; i++) f[i] = new Svf();
        for (int i = 0; i < MaxBowedModes; i++)
        {
            fBow[i] = new Svf();
            dBow[i] = new DelayLine(MaxDelayLineSize);
        }
    }

    public void Init()
    {
        for (int i = 0; i < MaxModes; i++) f[i].Init();
        for (int i = 0; i < MaxBowedModes; i++)
        {
            fBow[i].Init();
            dBow[i].Init();
        }

        SetFrequency(220.0f / ElementsPart.SampleRate);
        SetGeometry(0.25f);
        SetBrightness(0.5f);
        SetDamping(0.3f);
        SetPosition(0.999f);
        previousPosition = 0.0f;
        SetResolution(MaxModes);
        bowSignal = 0.0f;
        lfoPhase = 0.0f;
        clockDivider = 0;
    }

    // AMPLE addition (BowLoop). A mode of the bowed part goes round with 0.99 over its own delay and with at most 0.245 through the bow table. Its delay is a whole number of samples: with
    // a short one the two can add up to more than 1, which is a tone that never stops. 0.75 + 0.245 cannot.
    private const int ShortPeriod = 9;
    private const float LongLoop = 0.99f, ShortLoop = 0.75f;
    private readonly float[] loopGain = new float[MaxBowedModes];

    /// <summary>Gets or sets a value indicating whether the bowed modes with a short delay go round with less, so that every note dies out.</summary>
    public bool Steady { get; set; }

    public void SetFrequency(float value) => frequency = value;

    public void SetGeometry(float value) => geometry = value;

    public void SetBrightness(float value) => brightness = value;

    public void SetDamping(float value) => damping = value;

    public void SetPosition(float value) => position = value;

    public void SetResolution(int value) => resolution = Math.Min(value, MaxModes);

    public void SetModulationFrequency(float value) => modulationFrequency = value;

    public void SetModulationOffset(float value) => modulationOffset = value;

    private static float BowTable(float x, float velocity)
    {
        x = (0.13f * velocity) - x;
        float bow = x;
        bow *= 6.0f;
        bow = (float)(Math.Abs(bow) + 0.75);
        bow *= bow;
        bow *= bow;
        bow = 0.25f / bow;
        if (bow < 0.0025f) bow = 0.0025f;
        if (bow > 0.245f) bow = 0.245f;
        return x * bow;
    }

    private int ComputeFilters()
    {
        ++clockDivider;
        float stiffness = StmDsp.Interpolate(ElementsTables.Stiffness, geometry, 256.0f);
        float harmonic = frequency;
        float stretchFactor = 1.0f;
        float q = 500.0f * StmDsp.Interpolate(ElementsTables.FourDecades, damping * 0.8f, 256.0f);
        float brightnessAttenuation = 1.0f - geometry;
        // Reduces the range of brightness when geometry is very low, to prevent clipping.
        brightnessAttenuation *= brightnessAttenuation;
        brightnessAttenuation *= brightnessAttenuation;
        brightnessAttenuation *= brightnessAttenuation;
        float b = brightness * (1.0f - (0.2f * brightnessAttenuation));
        float qLoss = (b * (2.0f - b) * 0.85f) + 0.15f;
        float qLossDampingRate = geometry * (2.0f - geometry) * 0.1f;
        int modes = 0;
        int count = Math.Min(MaxModes, resolution);
        for (int i = 0; i < count; i++)
        {
            // Update the first 24 modes every time (2kHz). The higher modes are refreshed at a slower rate.
            bool update = i <= 24 || (i & 1) == (clockDivider & 1);
            float partialFrequency = harmonic * stretchFactor;
            if (partialFrequency >= 0.49f) partialFrequency = 0.49f;
            else modes = i + 1;
            if (update)
            {
                f[i].SetFQ(FrequencyApproximation.Fast, partialFrequency, 1.0f + (partialFrequency * q));
                if (i < MaxBowedModes)
                {
                    int period = (int)(1.0f / partialFrequency);
                    while (period >= MaxDelayLineSize) period >>= 1;
                    dBow[i].SetDelay(period);
                    loopGain[i] = Steady && period < ShortPeriod ? ShortLoop : LongLoop;
                    fBow[i].SetGQ(f[i].G, 1.0f + (partialFrequency * 1500.0f));
                }
            }

            stretchFactor += stiffness;
            // Keeps the partials from folding back into negative frequencies; above zero it adds a few partials in the highest frequencies.
            stiffness *= stiffness < 0.0f ? 0.93f : 0.98f;
            // This prevents the highest partials from decaying too fast.
            qLoss += qLossDampingRate * (1.0f - qLoss);
            harmonic += frequency;
            q *= qLoss;
        }

        return modes;
    }

    public void Process(ReadOnlySpan<float> bowStrength, ReadOnlySpan<float> input, Span<float> center, Span<float> sides)
    {
        int modes = ComputeFilters();
        int bandedWaveguides = Math.Min(MaxBowedModes, modes);
        // Linearly interpolate position. This parameter is extremely sensitive to zipper noise.
        float positionIncrement = (position - previousPosition) / input.Length;
        for (int n = 0; n < input.Length; n++)
        {
            // 0.5 Hz LFO used to modulate the position of the stereo side channel.
            lfoPhase += modulationFrequency;
            if (lfoPhase >= 1.0f) lfoPhase -= 1.0f;
            previousPosition += positionIncrement;
            float lfo = lfoPhase > 0.5f ? 1.0f - lfoPhase : lfoPhase;
            amplitudes.InitApproximate(previousPosition);
            auxAmplitudes.InitApproximate(modulationOffset + lfo);

            // Render normal modes. The pickup is a comb filter applied in the frequency domain, as amplitudes of the modes.
            float x = input[n] * 0.125f;
            float sumCenter = 0.0f;
            float sumSide = 0.0f;
            amplitudes.Start();
            auxAmplitudes.Start();
            for (int i = 0; i < modes; i++)
            {
                float s = f[i].Process(FilterMode.BandPass, x);
                sumCenter += s * amplitudes.Next();
                sumSide += s * auxAmplitudes.Next();
            }

            sides[n] = sumSide - sumCenter;

            // Render bowed modes.
            float bow = 0.0f;
            x += bowSignal;
            amplitudes.Start();
            for (int i = 0; i < bandedWaveguides; i++)
            {
                float s = loopGain[i] * dBow[i].Read();
                bow += s;
                s = fBow[i].Process(FilterMode.BandPassNormalized, x + s);
                dBow[i].Write(s);
                sumCenter += s * amplitudes.Next() * 8.0f;
            }

            bowSignal = BowTable(bow, bowStrength[n]);
            center[n] = sumCenter;
        }
    }
}
