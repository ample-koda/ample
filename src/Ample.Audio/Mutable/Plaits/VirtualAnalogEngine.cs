// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/virtual_analog_engine.h, plaits/dsp/engine/virtual_analog_engine.cc.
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
/// Virtual analog: two variable-shape oscillators with sync and crossfading (VA_VARIANT 2 of the source, the one the firmware builds).
/// OUT: a variable square (TIMBRE) plus a variable saw (MORPH), the saw detuned by HARMONICS. AUX: a dual variable waveshape with self sync.
/// </summary>
internal sealed class VirtualAnalogEngine : Engine
{
    private static readonly float[] Intervals = [0.0f, 7.01f, 12.01f, 19.01f, 24.01f];

    private readonly VariableShapeOscillator primary = new();
    private readonly VariableShapeOscillator auxiliary = new();
    private readonly VariableShapeOscillator sync = new();
    private readonly VariableSawOscillator variableSaw = new();
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize];
    private float auxiliaryAmount;
    private float xmodAmount;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        primary.Init();
        auxiliary.Init();
        auxiliary.SetMasterPhase(0.25f);
        sync.Init();
        variableSaw.Init();
        auxiliaryAmount = 0.0f;
        xmodAmount = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    private static float Squash(float x) => x * x * (3.0f - (2.0f * x));

    /// <summary>The detune of the second oscillator by HARMONICS: unison, fifth, octave, octave and a fifth, two octaves, either way.</summary>
    internal static float ComputeDetuning(float detune)
    {
        detune = (2.05f * detune) - 1.025f;
        detune = StmDsp.Constrain(detune, -1.0f, 1.0f);
        float sign = detune < 0.0f ? -1.0f : 1.0f;
        detune = detune * sign * 3.9999f;
        int integral = (int)detune;
        float fractional = detune - integral;
        float a = Intervals[integral];
        float b = Intervals[integral + 1];
        return (a + ((b - a) * Squash(Squash(fractional)))) * sign;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        Span<float> temp = tempBuffer.AsSpan(0, size);
        float syncAmount = parameters.Timbre * parameters.Timbre;
        float auxiliaryDetune = ComputeDetuning(parameters.Harmonics);
        float primaryF = PlaitsDsp.NoteToFrequency(parameters.Note);
        float auxiliaryF = PlaitsDsp.NoteToFrequency(parameters.Note + auxiliaryDetune);
        float primarySyncF = PlaitsDsp.NoteToFrequency(parameters.Note + (syncAmount * 48.0f));
        float auxiliarySyncF = PlaitsDsp.NoteToFrequency(parameters.Note + auxiliaryDetune + (syncAmount * 48.0f));

        float shape = StmDsp.Constrain(parameters.Morph * 1.5f, 0.0f, 1.0f);
        float pw = StmDsp.Constrain(0.5f + ((parameters.Morph - 0.66f) * 1.46f), 0.5f, 0.995f);

        // the monster sync to AUX
        primary.Render(primaryF, primarySyncF, pw, shape, output);
        auxiliary.Render(auxiliaryF, auxiliarySyncF, pw, shape, aux);
        for (int i = 0; i < size; i++) aux[i] = (aux[i] - output[i]) * 0.5f;

        // the double varishape to OUT
        float squarePw = StmDsp.Constrain((1.3f * parameters.Timbre) - 0.15f, 0.005f, 0.5f);
        float squareSyncRatio = parameters.Timbre < 0.5f ? 0.0f : (parameters.Timbre - 0.5f) * (parameters.Timbre - 0.5f) * 4.0f * 48.0f;
        float squareGain = MathF.Min(parameters.Timbre * 8.0f, 1.0f);
        float sawPw = parameters.Morph < 0.5f ? parameters.Morph + 0.5f : 1.0f - ((parameters.Morph - 0.5f) * 2.0f);
        sawPw *= 1.1f;
        sawPw = StmDsp.Constrain(sawPw, 0.005f, 1.0f);
        float sawShape = StmDsp.Constrain(10.0f - (21.0f * parameters.Morph), 0.0f, 1.0f);
        float sawGain = StmDsp.Constrain(8.0f * (1.0f - parameters.Morph), 0.02f, 1.0f);
        float squareSyncF = PlaitsDsp.NoteToFrequency(parameters.Note + squareSyncRatio);
        sync.Render(primaryF, squareSyncF, squarePw, 1.0f, temp);
        variableSaw.Render(auxiliaryF, sawPw, sawShape, output);
        float norm = 1.0f / MathF.Max(squareGain, sawGain);
        ParameterInterpolator squareGainModulation = new(ref auxiliaryAmount, squareGain * 0.3f * norm, size);
        ParameterInterpolator sawGainModulation = new(ref xmodAmount, sawGain * 0.5f * norm, size);
        for (int i = 0; i < size; i++) output[i] = (output[i] * sawGainModulation.Next()) + (squareGainModulation.Next() * temp[i]);
    }
}
