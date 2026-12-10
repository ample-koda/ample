// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/chord_engine.h, plaits/dsp/engine/chord_engine.cc.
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
/// Chords: four-note chords of divide-down string/organ voices, crossfading into wavetable voices. HARMONICS: the chord, TIMBRE: the
/// inversion and transposition, MORPH: the waveform (organ registrations, then waves). AUX: the root note alone.
/// </summary>
internal sealed class ChordEngine : Engine, IChordSet
{
    private const int NumHarmonics = 3;
    private const int RegistrationTableSize = 8;
    private static readonly float[] FadePoint = [0.55f, 0.47f, 0.49f, 0.51f, 0.53f];

    private static readonly float[,] Registrations =
    {
        { 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f }, { 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, { 0.5f, 0.0f, 0.5f, 0.0f, 0.0f, 0.0f },
        { 0.33f, 0.0f, 0.33f, 0.0f, 0.33f, 0.0f }, { 0.33f, 0.0f, 0.0f, 0.33f, 0.0f, 0.33f }, { 0.5f, 0.0f, 0.0f, 0.0f, 0.0f, 0.5f },
        { 0.0f, 0.5f, 0.0f, 0.0f, 0.0f, 0.5f }, { 0.0f, 0.1f, 0.1f, 0.0f, 0.2f, 0.6f },
    };

    private static readonly (short[] Table, int Offset)[] Wavetable =
    [
        Wave(2, 6, 1), Wave(2, 6, 6), Wave(2, 6, 4), Wave(0, 6, 0), Wave(0, 6, 1), Wave(0, 6, 2), Wave(0, 6, 7), Wave(2, 4, 7),
        Wave(2, 4, 6), Wave(2, 4, 5), Wave(2, 4, 4), Wave(2, 4, 3), Wave(2, 4, 2), Wave(2, 4, 1), Wave(2, 4, 0),
    ];

    private readonly StringSynthOscillator[] divideDownVoice = new StringSynthOscillator[ChordBank.NumVoices];
    private readonly WavetableOscillator[] wavetableVoice = new WavetableOscillator[ChordBank.NumVoices];
    private readonly ChordBank chords = new();
    private readonly float[] harmonics = new float[(NumHarmonics * 2) + 2];
    private readonly float[] noteAmplitudes = new float[ChordBank.NumVoices];
    private readonly float[] ratios = new float[ChordBank.NumVoices];
    private float morphLp, timbreLp;
    private bool extendedChords;

    /// <inheritdoc/>
    public bool ExtendedChords
    {
        get => extendedChords;
        set
        {
            if (value == extendedChords) return;
            extendedChords = value;
            chords.Init(value);
            chords.Reset();
        }
    }

    private static (short[] Table, int Offset) Wave(int bank, int row, int column) =>
        (PlaitsTables.IntegratedWaves, ((bank * 64) + (row * 8) + column) * 132);

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        for (int i = 0; i < ChordBank.NumVoices; i++)
        {
            divideDownVoice[i] = new StringSynthOscillator();
            divideDownVoice[i].Init();
            wavetableVoice[i] = new WavetableOscillator(128, 15);
            wavetableVoice[i].Init();
        }

        chords.Init(extendedChords);
        morphLp = timbreLp = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset() => chords.Reset();

    private static void ComputeRegistration(float registration, Span<float> amplitudes)
    {
        registration *= RegistrationTableSize - 1.001f;
        int ri = (int)registration;
        float rf = registration - ri;
        for (int i = 0; i < NumHarmonics * 2; i++)
        {
            float a = Registrations[ri, i];
            float b = Registrations[ri + 1, i];
            amplitudes[i] = a + ((b - a) * rf);
        }
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        StmDsp.OnePole(ref morphLp, parameters.Morph, 0.1f);
        StmDsp.OnePole(ref timbreLp, parameters.Timbre, 0.1f);
        chords.SetChord(parameters.Harmonics);
        float registration = MathF.Max(1.0f - (morphLp * 2.15f), 0.0f);
        ComputeRegistration(registration, harmonics);
        harmonics[NumHarmonics * 2] = 0.0f;
        int auxNoteMask = chords.ComputeChordInversion(timbreLp, ratios, noteAmplitudes);
        output.Clear();
        aux.Clear();
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note) * 0.998f;
        float waveform = MathF.Max((morphLp - 0.535f) * 2.15f, 0.0f);
        for (int note = 0; note < ChordBank.NumVoices; note++)
        {
            float wavetableAmount = StmDsp.Constrain(50.0f * (morphLp - FadePoint[note]), 0.0f, 1.0f);
            float divideDownAmount = 1.0f - wavetableAmount;
            Span<float> destination = ((1 << note) & auxNoteMask) != 0 ? aux : output;
            float noteF0 = f0 * ratios[note];
            float divideDownGain = StmDsp.Constrain(4.0f - (noteF0 * 32.0f), 0.0f, 1.0f);
            divideDownAmount *= divideDownGain;
            if (wavetableAmount != 0.0f)
            {
                wavetableVoice[note].Render(noteF0 * 1.004f, noteAmplitudes[note] * wavetableAmount, waveform, Wavetable, destination);
            }

            if (divideDownAmount != 0.0f) divideDownVoice[note].Render(noteF0, harmonics, noteAmplitudes[note] * divideDownAmount, destination);
        }

        for (int i = 0; i < output.Length; i++)
        {
            output[i] += aux[i];
            aux[i] *= 3.0f;
        }
    }
}
