// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/chords/chord_bank.h, plaits/dsp/chords/chord_bank.cc, plaits/dsp/oscillator/string_synth_oscillator.h,
// plaits/dsp/oscillator/wavetable_oscillator.h.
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

/// <summary>An engine that plays chords from the chord bank: the set of chords can be chosen.</summary>
internal interface IChordSet
{
    /// <summary>Gets or sets whether the 17 chords of the source's JON_CHORDS build are used instead of the 11 of the module.</summary>
    bool ExtendedChords { get; set; }
}

/// <summary>The chords of the chord and string machine engines, and their inversions over five voices.</summary>
internal sealed class ChordBank
{
    /// <summary>The notes of a chord.</summary>
    public const int NumNotes = 4;

    /// <summary>The voices a chord is spread over (one note doubled by the inversion).</summary>
    public const int NumVoices = NumNotes + 1;

    // the module (11 chords)
    private static readonly float[,] Chords =
    {
        { 0.00f, 0.01f, 11.99f, 12.00f }, { 0.00f, 7.00f, 7.01f, 12.00f }, { 0.00f, 5.00f, 7.00f, 12.00f }, { 0.00f, 3.00f, 7.00f, 12.00f },
        { 0.00f, 3.00f, 7.00f, 10.00f }, { 0.00f, 3.00f, 10.00f, 14.00f }, { 0.00f, 3.00f, 10.00f, 17.00f }, { 0.00f, 2.00f, 9.00f, 16.00f },
        { 0.00f, 4.00f, 11.00f, 14.00f }, { 0.00f, 4.00f, 7.00f, 11.00f }, { 0.00f, 4.00f, 7.00f, 12.00f },
    };

    // JON_CHORDS (17 chords), a build option of the source
    private static readonly float[,] ExtendedSet =
    {
        { 0.00f, 0.01f, 11.99f, 12.00f }, { 0.00f, 7.00f, 7.01f, 12.00f }, { 0.00f, 3.00f, 7.00f, 12.00f }, { 0.00f, 3.00f, 7.00f, 10.00f },
        { 0.00f, 3.00f, 10.00f, 14.00f }, { 0.00f, 3.00f, 10.00f, 17.00f }, { 0.00f, 4.00f, 7.00f, 12.00f }, { 0.00f, 4.00f, 7.00f, 11.00f },
        { 0.00f, 4.00f, 11.00f, 14.00f }, { 0.00f, 5.00f, 7.00f, 12.00f }, { 0.00f, 2.00f, 9.00f, 16.00f }, { 0.00f, 4.00f, 7.00f, 9.00f },
        { 0.00f, 7.00f, 16.00f, 23.00f }, { 0.00f, 4.00f, 7.00f, 10.00f }, { 0.00f, 7.00f, 10.00f, 13.00f }, { 0.00f, 3.00f, 6.00f, 10.00f },
        { 0.00f, 3.00f, 6.00f, 9.00f },
    };

    private readonly HysteresisQuantizer2 chordIndexQuantizer = new();
    private readonly float[] sortedRatios = new float[NumNotes];
    private float[,] chords = Chords;
    private float[] ratios = [];
    private int[] noteCount = [];

    /// <summary>Gets the number of chords.</summary>
    public int NumChords => chords.GetLength(0);

    /// <summary>Starts with a set of chords.</summary>
    public void Init(bool extended)
    {
        chords = extended ? ExtendedSet : Chords;
        ratios = new float[NumChords * NumNotes];
        noteCount = new int[NumChords];
        chordIndexQuantizer.Init(NumChords, 0.075f, false);
    }

    /// <summary>Works out the ratios and note counts of the chords.</summary>
    public void Reset()
    {
        for (int i = 0; i < NumChords; i++)
        {
            int count = 0;
            for (int j = 0; j < NumNotes; j++)
            {
                ratios[(i * NumNotes) + j] = Units.SemitonesToRatio(chords[i, j]);
                float c = chords[i, j];
                if (c != 0.01f && c != 7.01f && c != 11.99f && c != 12.00f) ++count;
            }

            noteCount[i] = count;
        }

        Sort();
    }

    /// <summary>Gets the chord chosen by <see cref="SetChord"/>.</summary>
    public int ChordIndex => chordIndexQuantizer.QuantizedValue;

    /// <summary>Gets the number of distinct notes of the chosen chord.</summary>
    public int NumNotesOfChord => noteCount[ChordIndex];

    /// <summary>Gets the ratio of a note of the chosen chord.</summary>
    public float Ratio(int note) => ratios[(ChordIndex * NumNotes) + note];

    /// <summary>Gets a ratio of the chosen chord, folded into an octave and sorted.</summary>
    public float SortedRatio(int note) => sortedRatios[note];

    /// <summary>Chooses a chord from a parameter 0..1.</summary>
    public void SetChord(float parameter) => chordIndexQuantizer.Process(parameter * 1.02f);

    /// <summary>Folds the ratios of the chosen chord into an octave and sorts them.</summary>
    public void Sort()
    {
        for (int i = 0; i < NumNotes; i++)
        {
            float r = Ratio(i);
            while (r > 2.0f) r *= 0.5f;
            sortedRatios[i] = r;
        }

        Array.Sort(sortedRatios);
    }

    /// <summary>Spreads the chord over the voices for an inversion 0..1; returns the mask of the voices that carry the root (for AUX).</summary>
    public int ComputeChordInversion(float inversion, Span<float> ratiosOut, Span<float> amplitudes)
    {
        int baseIndex = ChordIndex * NumNotes;
        inversion *= NumNotes * NumVoices;
        int inversionIntegral = (int)inversion;
        float inversionFractional = inversion - inversionIntegral;
        int numRotations = inversionIntegral / NumNotes;
        int rotatedNote = inversionIntegral % NumNotes;
        const float baseGain = 0.25f;
        int mask = 0;
        for (int i = 0; i < NumNotes; i++)
        {
            float transposition = 0.25f * (1 << ((NumNotes - 1 + inversionIntegral - i) / NumNotes));
            int targetVoice = (i - numRotations + NumVoices) % NumVoices;
            int previousVoice = (targetVoice - 1 + NumVoices) % NumVoices;
            if (i == rotatedNote)
            {
                ratiosOut[targetVoice] = ratios[baseIndex + i] * transposition;
                ratiosOut[previousVoice] = ratiosOut[targetVoice] * 2.0f;
                amplitudes[previousVoice] = baseGain * inversionFractional;
                amplitudes[targetVoice] = baseGain * (1.0f - inversionFractional);
            }
            else if (i < rotatedNote)
            {
                ratiosOut[previousVoice] = ratios[baseIndex + i] * transposition;
                amplitudes[previousVoice] = baseGain;
            }
            else
            {
                ratiosOut[targetVoice] = ratios[baseIndex + i] * transposition;
                amplitudes[targetVoice] = baseGain;
            }

            if (i == 0)
            {
                if (i >= rotatedNote) mask |= 1 << targetVoice;
                if (i <= rotatedNote) mask |= 1 << previousVoice;
            }
        }

        return mask;
    }
}

/// <summary>A divide-down organ/string oscillator: four octaves of saws (and squares from saw pairs) from one phase counter.</summary>
internal sealed class StringSynthOscillator
{
    private readonly float[] registration = new float[7];
    private float phase, nextSample, frequency, saw8Gain, saw4Gain, saw2Gain, saw1Gain;
    private int segment;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        nextSample = 0.0f;
        segment = 0;
        frequency = 0.001f;
        saw8Gain = saw4Gain = saw2Gain = saw1Gain = 0.0f;
    }

    /// <summary>Adds a block to <paramref name="output"/>; the registration holds 7 harmonic amplitudes.</summary>
    public void Render(float f, ReadOnlySpan<float> unshiftedRegistration, float gain, Span<float> output)
    {
        int size = output.Length;
        f *= 8.0f;
        int shift = 0;
        while (f > 0.5f)
        {
            shift += 2;
            f *= 0.5f;
        }

        if (shift >= 8) return;
        Array.Clear(registration, 0, shift);
        unshiftedRegistration[..(7 - shift)].CopyTo(registration.AsSpan(shift));
        ParameterInterpolator fm = new(ref frequency, f, size);
        ParameterInterpolator saw8 = new(ref saw8Gain, (registration[0] + (2.0f * registration[1])) * gain, size);
        ParameterInterpolator saw4 = new(ref saw4Gain, (registration[2] - registration[1] + (2.0f * registration[3])) * gain, size);
        ParameterInterpolator saw2 = new(ref saw2Gain, (registration[4] - registration[3] + (2.0f * registration[5])) * gain, size);
        ParameterInterpolator saw1 = new(ref saw1Gain, (registration[6] - registration[5]) * gain, size);
        float p = phase;
        float next = nextSample;
        int seg = segment;
        for (int n = 0; n < size; n++)
        {
            float thisSample = next;
            next = 0.0f;
            float fr = fm.Next();
            float g8 = saw8.Next(), g4 = saw4.Next(), g2 = saw2.Next(), g1 = saw1.Next();
            p += fr;
            int nextSegment = (int)p;
            if (nextSegment != seg)
            {
                float discontinuity = 0.0f;
                if (nextSegment == 8)
                {
                    p -= 8.0f;
                    nextSegment -= 8;
                    discontinuity -= g8;
                }

                if ((nextSegment & 3) == 0) discontinuity -= g4;
                if ((nextSegment & 1) == 0) discontinuity -= g2;
                discontinuity -= g1;
                if (discontinuity != 0.0f)
                {
                    float fraction = p - nextSegment;
                    float t = fraction / fr;
                    thisSample += Polyblep.ThisBlepSample(t) * discontinuity;
                    next += Polyblep.NextBlepSample(t) * discontinuity;
                }
            }

            seg = nextSegment;
            next += (p - 4.0f) * g8 * 0.125f;
            next += (p - (seg & 4) - 2.0f) * g4 * 0.25f;
            next += (p - (seg & 6) - 1.0f) * g2 * 0.5f;
            next += (p - (seg & 7) - 0.5f) * g1;
            output[n] += 2.0f * thisSample;
        }

        nextSample = next;
        phase = p;
        segment = seg;
    }
}

/// <summary>A morphing oscillator over a list of integrated waves (differentiated after reading), as used by the chord engine.</summary>
internal sealed class WavetableOscillator(int wavetableSize, int numWaves, bool approximateScale = true, bool attenuateHighFrequencies = true)
{
    private float phase, frequency, amplitude, waveform, lp, diffLp, diffPrevious;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = frequency = amplitude = waveform = lp = 0.0f;
        diffLp = diffPrevious = 0.0f;
    }

    /// <summary>Adds a block to <paramref name="output"/>; each wave is (table, offset) of 16-bit samples.</summary>
    public void Render(float f, float amp, float wave, (short[] Table, int Offset)[] wavetable, Span<float> output)
    {
        int size = output.Length;
        f = StmDsp.Constrain(f, 0.0000001f, PlaitsDsp.MaxFrequency);
        if (attenuateHighFrequencies) amp *= 1.0f - (2.0f * f);
        if (approximateScale) amp *= 1.0f / (f * 131072.0f);
        ParameterInterpolator frequencyModulation = new(ref frequency, f, size);
        ParameterInterpolator amplitudeModulation = new(ref amplitude, amp, size);
        ParameterInterpolator waveformModulation = new(ref waveform, wave * (numWaves - 1.0001f), size);
        float l = lp;
        float ph = phase;
        for (int n = 0; n < size; n++)
        {
            float f0 = frequencyModulation.Next();
            float cutoff = MathF.Min(wavetableSize * f0, 1.0f);
            float scale = approximateScale ? 1.0f : 1.0f / (f0 * 131072.0f);
            ph += f0;
            if (ph >= 1.0f) ph -= 1.0f;
            float w = waveformModulation.Next();
            int wi = (int)w;
            float wf = w - wi;
            float pp = ph * wavetableSize;
            int pi = (int)pp;
            float pf = pp - pi;
            float x0 = Read(wavetable[wi], pi, pf);
            float x1 = Read(wavetable[wi + 1], pi, pf);
            float s = (x0 + ((x1 - x0) * wf)) * scale;
            StmDsp.OnePole(ref diffLp, s - diffPrevious, cutoff);
            diffPrevious = s;
            StmDsp.OnePole(ref l, diffLp, cutoff);
            output[n] += amplitudeModulation.Next() * l;
        }

        lp = l;
        phase = ph;
    }

    private static float Read((short[] Table, int Offset) wave, int i, float t)
    {
        float a = wave.Table[wave.Offset + i];
        float b = wave.Table[wave.Offset + i + 1];
        return a + ((b - a) * t);
    }
}
