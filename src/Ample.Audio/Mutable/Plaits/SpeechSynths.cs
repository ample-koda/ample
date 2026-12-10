// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/speech/naive_speech_synth.h, plaits/dsp/speech/naive_speech_synth.cc, plaits/dsp/speech/sam_speech_synth.h,
// plaits/dsp/speech/sam_speech_synth.cc.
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

/// <summary>A naive speech synth made from synthesizer parts: a pulse oscillator and five band-pass filters per vowel.</summary>
internal sealed class NaiveSpeechSynth
{
    private const int NumFormants = 5;
    private const int NumPhonemes = 5;
    private const int NumRegisters = 5;

    // [phoneme][register][formant] = (frequency, amplitude)
    private static readonly byte[,,,] Phonemes =
    {
        {
            { { 74, 255 }, { 83, 114 }, { 97, 90 }, { 98, 90 }, { 100, 25 } },
            { { 75, 255 }, { 84, 128 }, { 100, 114 }, { 101, 101 }, { 103, 20 } },
            { { 76, 255 }, { 85, 128 }, { 100, 18 }, { 102, 16 }, { 104, 3 } },
            { { 79, 255 }, { 85, 161 }, { 101, 25 }, { 104, 4 }, { 110, 0 } },
            { { 79, 255 }, { 85, 128 }, { 101, 6 }, { 106, 25 }, { 110, 0 } },
        },
        {
            { { 67, 255 }, { 91, 64 }, { 98, 90 }, { 101, 64 }, { 102, 32 } },
            { { 67, 255 }, { 92, 51 }, { 99, 64 }, { 103, 51 }, { 105, 25 } },
            { { 69, 255 }, { 93, 51 }, { 100, 32 }, { 102, 25 }, { 103, 25 } },
            { { 67, 255 }, { 91, 16 }, { 100, 8 }, { 103, 4 }, { 110, 0 } },
            { { 65, 255 }, { 95, 25 }, { 101, 45 }, { 105, 2 }, { 110, 0 } },
        },
        {
            { { 59, 255 }, { 92, 8 }, { 99, 40 }, { 102, 20 }, { 104, 10 } },
            { { 61, 255 }, { 94, 45 }, { 101, 32 }, { 103, 25 }, { 105, 8 } },
            { { 60, 255 }, { 93, 16 }, { 101, 16 }, { 104, 4 }, { 105, 4 } },
            { { 65, 255 }, { 92, 25 }, { 100, 8 }, { 105, 4 }, { 110, 0 } },
            { { 60, 255 }, { 96, 64 }, { 101, 12 }, { 106, 12 }, { 110, 1 } },
        },
        {
            { { 67, 255 }, { 78, 72 }, { 98, 22 }, { 99, 25 }, { 101, 2 } },
            { { 67, 255 }, { 79, 80 }, { 99, 64 }, { 101, 64 }, { 102, 12 } },
            { { 68, 255 }, { 79, 80 }, { 100, 12 }, { 102, 20 }, { 103, 5 } },
            { { 69, 255 }, { 79, 90 }, { 101, 40 }, { 104, 10 }, { 110, 0 } },
            { { 69, 255 }, { 79, 72 }, { 101, 20 }, { 106, 20 }, { 110, 0 } },
        },
        {
            { { 65, 255 }, { 74, 25 }, { 98, 6 }, { 100, 10 }, { 101, 4 } },
            { { 65, 255 }, { 74, 25 }, { 100, 36 }, { 101, 51 }, { 103, 12 } },
            { { 66, 255 }, { 75, 25 }, { 100, 18 }, { 102, 8 }, { 104, 5 } },
            { { 63, 255 }, { 77, 64 }, { 99, 8 }, { 104, 2 }, { 110, 0 } },
            { { 63, 255 }, { 77, 40 }, { 100, 4 }, { 106, 2 }, { 110, 0 } },
        },
    };

    private readonly Oscillator pulse = new();
    private readonly Svf[] filter = [new(), new(), new(), new(), new()];
    private readonly Svf pulseColoration = new();
    private int clickDuration;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        pulse.Init();
        clickDuration = 0;
        foreach (Svf f in filter) f.Init();
        pulseColoration.Init();
        pulseColoration.SetFQ(FrequencyApproximation.Dirty, 800.0f / PlaitsDsp.SampleRate, 0.5f);
    }

    /// <summary>Renders a block: the excitation and the vowel.</summary>
    public void Render(bool click, float frequency, float phoneme, float vocalRegister, Span<float> excitation, Span<float> output)
    {
        int size = output.Length;
        if (click) clickDuration = (int)(PlaitsDsp.SampleRate * 0.05f);
        clickDuration -= Math.Min(clickDuration, size);
        if (clickDuration != 0) frequency *= 0.5f;

        // the excitation (a glottal pulse)
        pulse.Render(OscillatorShape.ImpulseTrain, frequency, 0.5f, excitation);
        pulseColoration.Process(FilterMode.BandPass, excitation, excitation);
        for (int i = 0; i < size; i++) excitation[i] *= 4.0f;

        float p = phoneme * (NumPhonemes - 1.001f);
        float r = vocalRegister * (NumRegisters - 1.001f);
        int pI = (int)p;
        float pF = p - pI;
        int rI = (int)r;
        float rF = r - rI;
        output.Clear();
        for (int i = 0; i < NumFormants; i++)
        {
            float p0rF = Phonemes[pI, rI, i, 0] + ((Phonemes[pI, rI + 1, i, 0] - Phonemes[pI, rI, i, 0]) * rF);
            float p1rF = Phonemes[pI + 1, rI, i, 0] + ((Phonemes[pI + 1, rI + 1, i, 0] - Phonemes[pI + 1, rI, i, 0]) * rF);
            float f = p0rF + ((p1rF - p0rF) * pF);
            float p0rA = Phonemes[pI, rI, i, 1] + ((Phonemes[pI, rI + 1, i, 1] - Phonemes[pI, rI, i, 1]) * rF);
            float p1rA = Phonemes[pI + 1, rI, i, 1] + ((Phonemes[pI + 1, rI + 1, i, 1] - Phonemes[pI + 1, rI, i, 1]) * rF);
            float a = (p0rA + ((p1rA - p0rA) * pF)) / 256.0f;
            if (f >= 160.0f) f = 160.0f;
            f = PlaitsDsp.A0 * Units.SemitonesToRatio(f - 33.0f);
            if (clickDuration != 0 && i == 0) f *= 0.5f;
            filter[i].SetFQ(FrequencyApproximation.Dirty, f, 20.0f);
            filter[i].ProcessAdd(FilterMode.BandPass, excitation, output, a);
        }
    }
}

/// <summary>A speech synth after SAM (as in Shruthi, Ambika and Braids): three sine formants reset by a pulse.</summary>
internal sealed class SamSpeechSynth
{
    private const int NumFormants = 3;
    private const int NumVowels = 9;
    private const int NumConsonants = 8;

    // (frequency, amplitude) of the three formants, 9 vowels, 8 consonants and a guard
    private static readonly byte[,,] Phonemes =
    {
        { { 60, 15 }, { 90, 13 }, { 200, 1 } }, { { 40, 13 }, { 114, 12 }, { 139, 6 } }, { { 33, 14 }, { 155, 12 }, { 209, 7 } },
        { { 22, 13 }, { 189, 10 }, { 247, 8 } }, { { 51, 15 }, { 99, 12 }, { 195, 1 } }, { { 29, 13 }, { 65, 8 }, { 180, 0 } },
        { { 13, 12 }, { 103, 3 }, { 182, 0 } }, { { 20, 15 }, { 114, 3 }, { 213, 0 } }, { { 13, 7 }, { 164, 3 }, { 222, 14 } },
        { { 13, 9 }, { 121, 9 }, { 254, 0 } }, { { 40, 12 }, { 112, 10 }, { 114, 5 } }, { { 24, 13 }, { 54, 8 }, { 157, 0 } },
        { { 33, 14 }, { 155, 12 }, { 166, 7 } }, { { 36, 14 }, { 83, 8 }, { 249, 1 } }, { { 40, 14 }, { 114, 12 }, { 139, 6 } },
        { { 13, 5 }, { 58, 5 }, { 182, 5 } }, { { 13, 7 }, { 164, 10 }, { 222, 14 } }, { { 13, 7 }, { 164, 10 }, { 222, 14 } },
    };

    private static readonly float[] FormantAmplitudeLut =
    [
        0.03125000f, 0.03756299f, 0.04515131f, 0.05427259f, 0.06523652f, 0.07841532f, 0.09425646f, 0.11329776f,
        0.13618570f, 0.16369736f, 0.19676682f, 0.23651683f, 0.28429697f, 0.34172946f, 0.41076422f, 0.49374509f,
    ];

    private readonly uint[] formantPhase = new uint[3];
    private float phase, frequencyState, pulseNextSample, pulseLp, consonantIndex;
    private int consonantSamples;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        frequencyState = 0.0f;
        pulseNextSample = 0.0f;
        pulseLp = 0.0f;
        Array.Clear(formantPhase);
        consonantSamples = 0;
        consonantIndex = 0.0f;
    }

    private static void InterpolatePhonemeData(float phoneme, float formantShift, Span<uint> formantFrequency, Span<float> formantAmplitude)
    {
        int pI = (int)phoneme;
        float pF = phoneme - pI;
        formantShift = 1.0f + (formantShift * 2.5f);
        for (int i = 0; i < NumFormants; i++)
        {
            float f1 = Phonemes[pI, i, 0];
            float f2 = Phonemes[pI + 1, i, 0];
            float f = f1 + ((f2 - f1) * pF);
            f *= 8.0f * formantShift * 4294967296.0f / PlaitsDsp.SampleRate;
            formantFrequency[i] = PlaitsDsp.ToUInt32(f);
            float a1 = FormantAmplitudeLut[Phonemes[pI, i, 1]];
            float a2 = FormantAmplitudeLut[Phonemes[pI + 1, i, 1]];
            formantAmplitude[i] = a1 + ((a2 - a1) * pF);
        }
    }

    /// <summary>Renders a block: the excitation and the vowel (or a consonant for 50 ms after a trigger).</summary>
    public void Render(bool consonant, float frequency, float vowel, float formantShift, Span<float> excitation, Span<float> output)
    {
        int size = output.Length;
        if (frequency >= 0.0625f) frequency = 0.0625f;
        if (consonant)
        {
            consonantSamples = (int)(PlaitsDsp.SampleRate * 0.05f);
            int r = (int)((vowel + (3.0f * frequency) + (7.0f * formantShift)) * 8.0f);
            consonantIndex = r % NumConsonants;
        }

        consonantSamples -= Math.Min(consonantSamples, size);
        float phoneme = consonantSamples != 0 ? consonantIndex + NumVowels : vowel * (NumVowels - 1.0001f);
        Span<uint> formantFrequency = stackalloc uint[NumFormants];
        Span<float> formantAmplitude = stackalloc float[NumFormants];
        InterpolatePhonemeData(phoneme, formantShift, formantFrequency, formantAmplitude);
        ParameterInterpolator fm = new(ref frequencyState, frequency, size);
        float pulseNext = pulseNextSample;
        for (int n = 0; n < size; n++)
        {
            float pulseThis = pulseNext;
            pulseNext = 0.0f;
            float f = fm.Next();
            phase += f;
            if (phase >= 1.0f)
            {
                phase -= 1.0f;
                float t = phase / f;
                formantPhase[0] = PlaitsDsp.ToUInt32(t * formantFrequency[0]);
                formantPhase[1] = PlaitsDsp.ToUInt32(t * formantFrequency[1]);
                formantPhase[2] = PlaitsDsp.ToUInt32(t * formantFrequency[2]);
                pulseThis -= Polyblep.ThisBlepSample(t);
                pulseNext -= Polyblep.NextBlepSample(t);
            }
            else
            {
                formantPhase[0] = unchecked(formantPhase[0] + formantFrequency[0]);
                formantPhase[1] = unchecked(formantPhase[1] + formantFrequency[1]);
                formantPhase[2] = unchecked(formantPhase[2] + formantFrequency[2]);
            }

            pulseNext += phase;
            float d = pulseThis - 0.5f - pulseLp;
            pulseLp += MathF.Min(16.0f * f, 1.0f) * d;
            excitation[n] = d;
            float s = 0;
            s += PlaitsDsp.SineRaw(formantPhase[0]) * formantAmplitude[0];
            s += PlaitsDsp.SineRaw(formantPhase[1]) * formantAmplitude[1];
            s += PlaitsDsp.SineRaw(formantPhase[2]) * formantAmplitude[2];
            s *= 1.0f - phase;
            output[n] = s;
        }

        pulseNextSample = pulseNext;
    }
}
