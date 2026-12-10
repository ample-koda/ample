// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine2/string_machine_engine.h, plaits/dsp/engine2/string_machine_engine.cc, plaits/dsp/fx/ensemble.h.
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
/// String machine: a divide-down chord organ through two low passes and a stereo ensemble. HARMONICS: the chord, TIMBRE: the filter
/// cutoff and the ensemble amount, MORPH: the registration. OUT and AUX: the left and right channels.
/// </summary>
internal sealed class StringMachineEngine : Engine, IChordSet
{
    private const int RegistrationTableSize = 11;

    // saw, saw + saw, full saw, full saw + square hybrid, saw + high square harmonic, hybrid, saw-square high harmonics,
    // square high harmonics, full square, square + square, square
    private static readonly float[,] Registrations =
    {
        { 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, { 0.5f, 0.0f, 0.5f, 0.0f, 0.0f, 0.0f }, { 0.4f, 0.0f, 0.2f, 0.0f, 0.4f, 0.0f },
        { 0.3f, 0.0f, 0.0f, 0.3f, 0.0f, 0.4f }, { 0.3f, 0.0f, 0.0f, 0.0f, 0.0f, 0.7f }, { 0.2f, 0.0f, 0.0f, 0.2f, 0.0f, 0.6f },
        { 0.0f, 0.2f, 0.1f, 0.0f, 0.2f, 0.5f }, { 0.0f, 0.3f, 0.0f, 0.3f, 0.0f, 0.4f }, { 0.0f, 0.4f, 0.0f, 0.3f, 0.0f, 0.3f },
        { 0.0f, 0.5f, 0.0f, 0.5f, 0.0f, 0.0f }, { 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f },
    };

    private readonly ChordBank chords = new();
    private readonly Ensemble ensemble = new();
    private readonly StringSynthOscillator[] divideDownVoice = new StringSynthOscillator[ChordBank.NumNotes];
    private readonly NaiveSvf[] svf = [new(), new()];
    private readonly float[] harmonics = new float[(3 * 2) + 2];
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

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        for (int i = 0; i < ChordBank.NumNotes; i++)
        {
            divideDownVoice[i] = new StringSynthOscillator();
            divideDownVoice[i].Init();
        }

        chords.Init(extendedChords);
        morphLp = timbreLp = 0.0f;
        svf[0].Init();
        svf[1].Init();
        ensemble.Init();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        chords.Reset();
        ensemble.Reset();
    }

    private static void ComputeRegistration(float registration, Span<float> amplitudes)
    {
        registration *= RegistrationTableSize - 1.001f;
        int ri = (int)registration;
        float rf = registration - ri;
        for (int i = 0; i < 6; i++)
        {
            float a = Registrations[ri, i];
            float b = Registrations[ri + 1, i];
            amplitudes[i] = a + ((b - a) * rf);
        }
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        StmDsp.OnePole(ref morphLp, parameters.Morph, 0.1f);
        StmDsp.OnePole(ref timbreLp, parameters.Timbre, 0.1f);
        chords.SetChord(parameters.Harmonics);
        ComputeRegistration(MathF.Max(morphLp, 0.0f), harmonics);
        harmonics[6] = 0.0f;
        output.Clear();
        aux.Clear();
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note) * 0.998f;
        for (int note = 0; note < ChordBank.NumNotes; note++)
        {
            float noteF0 = f0 * chords.Ratio(note);
            float divideDownGain = StmDsp.Constrain(4.0f - (noteF0 * 32.0f), 0.0f, 1.0f);
            divideDownVoice[note].Render(noteF0, harmonics, 0.25f * divideDownGain, (note & 1) != 0 ? aux : output);
        }

        float cutoff = 2.2f * f0 * Units.SemitonesToRatio(120.0f * parameters.Timbre);
        svf[0].SetFQ(FrequencyApproximation.Dirty, cutoff, 1.0f);
        svf[1].SetFQ(FrequencyApproximation.Dirty, cutoff * 1.5f, 1.0f);
        for (int i = 0; i < size; i++)
        {
            float l = svf[0].Process(FilterMode.LowPass, output[i]);
            float r = svf[1].Process(FilterMode.LowPass, aux[i]);
            output[i] = (0.66f * l) + (0.33f * r);
            aux[i] = (0.66f * r) + (0.33f * l);
        }

        ensemble.Amount = MathF.Abs(parameters.Timbre - 0.5f) * 2.0f;
        ensemble.Depth = 0.35f + (0.65f * parameters.Timbre);
        ensemble.Process(output, aux);
    }
}

/// <summary>A stereo ensemble: three modulated taps per channel over two delay lines, with slow and fast LFOs.</summary>
internal sealed class Ensemble
{
    private static readonly FxEngine.Line[] Lines = FxEngine.Layout(511, 511);
    private readonly FxEngine engine = new(1024, FxFormat.Bits32);
    private uint phase1, phase2;

    /// <summary>The wet amount.</summary>
    public float Amount { get; set; }

    /// <summary>The modulation depth.</summary>
    public float Depth { get; set; }

    /// <summary>Clears the phases.</summary>
    public void Init()
    {
        phase1 = 0;
        phase2 = 0;
    }

    /// <summary>Clears the memory.</summary>
    public void Reset() => engine.Clear();

    /// <summary>Processes the two channels in place.</summary>
    public void Process(Span<float> left, Span<float> right)
    {
        FxEngine.Line lineL = Lines[0], lineR = Lines[1];
        for (int i = 0; i < left.Length; i++)
        {
            engine.Start();
            float dryAmount = 1.0f - (Amount * 0.5f);
            const uint oneThird = 1417339207u;
            const uint twoThird = 2834678415u;
            phase1 += 67289;
            phase2 += 589980;
            float slow0 = PlaitsDsp.SineRaw(phase1);
            float slow120 = PlaitsDsp.SineRaw(phase1 + oneThird);
            float slow240 = PlaitsDsp.SineRaw(phase1 + twoThird);
            float fast0 = PlaitsDsp.SineRaw(phase2);
            float fast120 = PlaitsDsp.SineRaw(phase2 + oneThird);
            float fast240 = PlaitsDsp.SineRaw(phase2 + twoThird);
            float a = Depth * 160.0f;
            float b = Depth * 16.0f;
            float mod1 = (slow0 * a) + (fast0 * b);
            float mod2 = (slow120 * a) + (fast120 * b);
            float mod3 = (slow240 * a) + (fast240 * b);
            engine.Read(left[i], 1.0f);
            engine.Write(lineL, 0.0f);
            engine.Read(right[i], 1.0f);
            engine.Write(lineR, 0.0f);
            engine.Interpolate(lineL, mod1 + 192, 0.33f);
            engine.Interpolate(lineL, mod2 + 192, 0.33f);
            engine.Interpolate(lineR, mod3 + 192, 0.33f);
            engine.Write(out float wet, 0.0f);
            left[i] = (wet * Amount) + (left[i] * dryAmount);
            engine.Interpolate(lineR, mod1 + 192, 0.33f);
            engine.Interpolate(lineR, mod2 + 192, 0.33f);
            engine.Interpolate(lineL, mod3 + 192, 0.33f);
            engine.Write(out wet, 0.0f);
            right[i] = (wet * Amount) + (right[i] * dryAmount);
        }
    }
}
