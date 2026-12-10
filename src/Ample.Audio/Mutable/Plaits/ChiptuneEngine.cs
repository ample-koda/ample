// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine2/chiptune_engine.h, plaits/dsp/engine2/chiptune_engine.cc, plaits/dsp/engine2/arpeggiator.h,
// plaits/dsp/oscillator/nes_triangle_oscillator.h, plaits/dsp/oscillator/super_square_oscillator.h.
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
/// Chiptune: square-wave chords, or an arpeggio stepped by each trigger, over a stepped triangle bass. HARMONICS: the chord, TIMBRE: the
/// chord inversion (free) or the arpeggio pattern (triggered), MORPH: the pulse width and sync. AUX: the bass.
/// </summary>
internal sealed class ChiptuneEngine : Engine, IChordSet, IEnvelopeShaped
{
    private readonly SuperSquareOscillator[] voice = [new(), new(), new(), new(), new()];
    private readonly NesTriangleOscillator bass = new();
    private readonly ChordBank chords = new();
    private readonly Arpeggiator arpeggiator = new();
    private readonly HysteresisQuantizer2 arpeggiatorPatternSelector = new();
    private readonly float[] ratios = new float[ChordBank.NumVoices];
    private readonly float[] amplitudes = new float[ChordBank.NumVoices];
    private StmRandom random = null!;
    private float envelopeShape, envelopeState, auxEnvelopeAmount;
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
    public void SetEnvelopeShape(float shape) => envelopeShape = shape;

    /// <inheritdoc/>
    public override void Init(StmRandom r)
    {
        random = r;
        bass.Init();

        // the source initializes the first four of the five voices only
        for (int i = 0; i < ChordBank.NumNotes; i++) voice[i].Init();
        chords.Init(extendedChords);
        arpeggiator.Init();
        arpeggiatorPatternSelector.Init(12, 0.075f, false);
        envelopeShape = IEnvelopeShaped.NoEnvelope;
        envelopeState = 0.0f;
        auxEnvelopeAmount = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset() => chords.Reset();

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float shape = parameters.Morph * 0.995f;
        bool clocked = (parameters.Trigger & TriggerState.Unpatched) == 0;
        float rootTransposition = 1.0f;
        alreadyEnveloped = clocked;
        if (clocked)
        {
            if ((parameters.Trigger & TriggerState.RisingEdge) != 0)
            {
                chords.SetChord(parameters.Harmonics);
                chords.Sort();
                int pattern = arpeggiatorPatternSelector.Process(parameters.Timbre);
                arpeggiator.Mode = (ArpeggiatorMode)(pattern / 3);
                arpeggiator.Range = 1 << (pattern % 3);
                arpeggiator.Clock(chords.NumNotesOfChord, random);
                envelopeState = 1.0f;
            }

            float octave = 1 << arpeggiator.Octave;
            float noteF0 = f0 * chords.SortedRatio(arpeggiator.Note) * octave;
            rootTransposition = octave;
            voice[0].Render(noteF0, shape, output);
        }
        else
        {
            chords.SetChord(parameters.Harmonics);
            chords.ComputeChordInversion(parameters.Timbre, ratios, amplitudes);
            for (int j = 1; j < ChordBank.NumVoices; j += 2) amplitudes[j] = -amplitudes[j];
            output.Clear();
            for (int v = 0; v < ChordBank.NumVoices; v++)
            {
                voice[v].Render(f0 * ratios[v], shape, aux);
                for (int j = 0; j < size; j++) output[j] += aux[j] * amplitudes[v];
            }
        }

        bass.Render(f0 * 0.5f * rootTransposition, aux);
        if (envelopeShape != IEnvelopeShaped.NoEnvelope)
        {
            float s = MathF.Abs(envelopeShape);
            float decay = 1.0f - (2.0f / PlaitsDsp.SampleRate * Units.SemitonesToRatio(60.0f * s) * s);
            float auxAmount = StmDsp.Constrain(envelopeShape * 20.0f, 0.0f, 1.0f);
            for (int i = 0; i < size; i++)
            {
                StmDsp.OnePole(ref auxEnvelopeAmount, auxAmount, 0.01f);
                envelopeState *= decay;
                output[i] *= envelopeState;
                aux[i] *= 1.0f + (auxEnvelopeAmount * (envelopeState - 1.0f));
            }
        }
    }
}

/// <summary>The arpeggiator patterns.</summary>
internal enum ArpeggiatorMode
{
    /// <summary>Up.</summary>
    Up,

    /// <summary>Down.</summary>
    Down,

    /// <summary>Up and down.</summary>
    UpDown,

    /// <summary>Random.</summary>
    Random,
}

/// <summary>Steps through the notes of a chord over one, two or four octaves.</summary>
internal sealed class Arpeggiator
{
    private int direction;

    /// <summary>The pattern.</summary>
    public ArpeggiatorMode Mode { get; set; }

    /// <summary>The number of octaves.</summary>
    public int Range { get; set; }

    /// <summary>The current note index.</summary>
    public int Note { get; private set; }

    /// <summary>The current octave.</summary>
    public int Octave { get; private set; }

    /// <summary>Sets the pattern to up and resets.</summary>
    public void Init()
    {
        Mode = ArpeggiatorMode.Up;
        Reset();
    }

    /// <summary>Goes back to the first note.</summary>
    public void Reset()
    {
        Note = 0;
        Octave = 0;
        direction = 1;
    }

    /// <summary>Steps to the next note.</summary>
    public void Clock(int numNotes, StmRandom random)
    {
        if (numNotes == 1 && Range == 1)
        {
            Note = Octave = 0;
            return;
        }

        if (Mode == ArpeggiatorMode.Random)
        {
            while (true)
            {
                uint w = random.GetWord();
                int octave = (int)((w >> 4) % (uint)Range);
                int note = (int)((w >> 20) % (uint)numNotes);
                if (octave != Octave || note != Note)
                {
                    Octave = octave;
                    Note = note;
                    break;
                }
            }

            return;
        }

        if (Mode == ArpeggiatorMode.Up) direction = 1;
        if (Mode == ArpeggiatorMode.Down) direction = -1;
        Note += direction;
        bool done = false;
        while (!done)
        {
            done = true;
            if (Note >= numNotes || Note < 0)
            {
                Octave += direction;
                Note = direction > 0 ? 0 : numNotes - 1;
            }

            if (Octave >= Range || Octave < 0)
            {
                Octave = direction > 0 ? 0 : Range - 1;
                if (Mode == ArpeggiatorMode.UpDown)
                {
                    direction = -direction;
                    Note = direction > 0 ? 1 : numNotes - 2;
                    Octave = direction > 0 ? 0 : Range - 1;
                    done = false;
                }
            }
        }
    }
}

/// <summary>The stepped 32-level triangle of the NES, fading to a clean triangle at high pitches.</summary>
internal sealed class NesTriangleOscillator
{
    private const int NumBits = 5;
    private float phase, nextSample, frequency;
    private int step;
    private bool ascending;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        phase = 0.0f;
        step = 0;
        ascending = true;
        nextSample = 0.0f;
        frequency = 0.001f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float f, Span<float> output)
    {
        const int numSteps = 1 << NumBits;
        const int half = numSteps / 2;
        const int top = numSteps - 1;
        const float numStepsF = numSteps;
        const float scale = 4.0f / (top - 1);
        f = MathF.Min(f, 0.25f);
        ParameterInterpolator fm = new(ref frequency, f, output.Length);
        float next = nextSample;
        for (int n = 0; n < output.Length; n++)
        {
            float fr = fm.Next();
            phase += fr;
            float fadeToTri = StmDsp.Constrain((fr - (0.5f / numStepsF)) * 2.0f * numStepsF, 0.0f, 1.0f);
            float nesGain = 1.0f - fadeToTri;
            float triGain = fadeToTri * 2.0f / scale;
            float thisSample = next;
            next = 0.0f;
            if (ascending && phase >= 0.5f)
            {
                float discontinuity = 4.0f * fr * triGain;
                if (discontinuity != 0.0f)
                {
                    float t = (phase - 0.5f) / fr;
                    thisSample -= Polyblep.ThisIntegratedBlepSample(t) * discontinuity;
                    next -= Polyblep.NextIntegratedBlepSample(t) * discontinuity;
                }

                ascending = false;
            }

            int nextStep = (int)(phase * numStepsF);
            if (nextStep != step)
            {
                bool wrap = false;
                if (nextStep >= numSteps)
                {
                    phase -= 1.0f;
                    nextStep -= numSteps;
                    wrap = true;
                }

                float discontinuity = nextStep < half ? 1.0f : -1.0f;
                if (nextStep == 0 || nextStep == half) discontinuity = 0.0f; // the 1-bit (2 step) case of the source flips the sign instead
                discontinuity *= nesGain;
                if (discontinuity != 0.0f)
                {
                    float frac = (phase * numStepsF) - nextStep;
                    float t = frac / (fr * numStepsF);
                    thisSample += Polyblep.ThisBlepSample(t) * discontinuity;
                    next += Polyblep.NextBlepSample(t) * discontinuity;
                }

                if (wrap)
                {
                    float d = 4.0f * fr * triGain;
                    if (d != 0.0f)
                    {
                        float t = phase / fr;
                        thisSample += Polyblep.ThisIntegratedBlepSample(t) * d;
                        next += Polyblep.NextIntegratedBlepSample(t) * d;
                    }

                    ascending = true;
                }
            }

            step = nextStep;
            next += nesGain * (step < half ? step : top - step);
            next += triGain * (phase < 0.5f ? 2.0f * phase : 2.0f - (2.0f * phase));
            output[n] = (thisSample * scale) - 1.0f;
        }

        nextSample = next;
    }
}

/// <summary>A hard-synced square: below the middle of the shape a detuned pulse, above it a sync sweep.</summary>
internal sealed class SuperSquareOscillator
{
    private float masterPhase, slavePhase, nextSample, masterFrequency, slaveFrequency;
    private bool high;

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        masterPhase = 0.0f;
        slavePhase = 0.0f;
        nextSample = 0.0f;
        high = false;
        masterFrequency = 0.0f;
        slaveFrequency = 0.01f;
    }

    /// <summary>Renders a block.</summary>
    public void Render(float frequency, float shape, Span<float> output)
    {
        int size = output.Length;
        float masterF = frequency;
        frequency *= shape < 0.5f ? 0.51f + (0.98f * shape) : 1.0f + (16.0f * (shape - 0.5f) * (shape - 0.5f));
        if (masterF >= PlaitsDsp.MaxFrequency) masterF = PlaitsDsp.MaxFrequency;
        if (frequency >= PlaitsDsp.MaxFrequency) frequency = PlaitsDsp.MaxFrequency;
        ParameterInterpolator masterFm = new(ref masterFrequency, masterF, size);
        ParameterInterpolator fm = new(ref slaveFrequency, frequency, size);
        float next = nextSample;
        for (int n = 0; n < size; n++)
        {
            bool reset = false;
            bool transitionDuringReset = false;
            float resetTime = 0.0f;
            float thisSample = next;
            next = 0.0f;
            float mf = masterFm.Next();
            float sf = fm.Next();
            masterPhase += mf;
            if (masterPhase >= 1.0f)
            {
                masterPhase -= 1.0f;
                resetTime = masterPhase / mf;
                float slavePhaseAtReset = slavePhase + ((1.0f - resetTime) * sf);
                reset = true;
                if (slavePhaseAtReset >= 1.0f)
                {
                    slavePhaseAtReset -= 1.0f;
                    transitionDuringReset = true;
                }

                if (!high && slavePhaseAtReset >= 0.5f) transitionDuringReset = true;
                float value = slavePhaseAtReset < 0.5f ? 0.0f : 1.0f;
                thisSample -= value * Polyblep.ThisBlepSample(resetTime);
                next -= value * Polyblep.NextBlepSample(resetTime);
            }

            slavePhase += sf;
            while (transitionDuringReset || !reset)
            {
                if (!high)
                {
                    if (slavePhase < 0.5f) break;
                    float t = (slavePhase - 0.5f) / sf;
                    thisSample += Polyblep.ThisBlepSample(t);
                    next += Polyblep.NextBlepSample(t);
                    high = true;
                }

                if (high)
                {
                    if (slavePhase < 1.0f) break;
                    slavePhase -= 1.0f;
                    float t = slavePhase / sf;
                    thisSample -= Polyblep.ThisBlepSample(t);
                    next -= Polyblep.NextBlepSample(t);
                    high = false;
                }
            }

            if (reset)
            {
                slavePhase = resetTime * sf;
                high = false;
            }

            next += slavePhase < 0.5f ? 0.0f : 1.0f;
            output[n] = (2.0f * thisSample) - 1.0f;
        }

        nextSample = next;
    }
}
