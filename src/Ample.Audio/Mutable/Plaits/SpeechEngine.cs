// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/speech_engine.h, plaits/dsp/engine/speech_engine.cc.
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
/// Speech: HARMONICS goes from a naive formant synth through a SAM-like synth to LPC vowels, then through the five LPC word banks. MORPH picks
/// the phoneme or word, TIMBRE shifts the formants. The FM attenuverter sets the prosody and the MORPH attenuverter the speed of the words.
/// </summary>
internal sealed class SpeechEngine : Engine
{
    private const int NumWordBanks = 5;
    private readonly HysteresisQuantizer2 wordBankQuantizer = new();
    private readonly NaiveSpeechSynth naive = new();
    private readonly SamSpeechSynth sam = new();
    private readonly LpcSpeechSynthWordBank wordBank = new();
    private readonly float[] temp0 = new float[PlaitsDsp.MaxBlockSize];
    private readonly float[] temp1 = new float[PlaitsDsp.MaxBlockSize];
    private LpcSpeechSynthController? lpc;

    /// <summary>Gets or sets the prosody amount (set by the voice).</summary>
    public float ProsodyAmount { get; set; }

    /// <summary>Gets or sets the speed (set by the voice).</summary>
    public float Speed { get; set; }

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        sam.Init();
        naive.Init();
        wordBank.Reset();
        lpc = new LpcSpeechSynthController(wordBank, random);
        lpc.Init();
        wordBankQuantizer.Init(NumWordBanks + 1, 0.1f, false);
        ProsodyAmount = 0.0f;
        Speed = 0.0f;
    }

    /// <inheritdoc/>
    public override void Reset() => wordBank.Reset();

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        LpcSpeechSynthController controller = lpc!;
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float group = parameters.Harmonics * 6.0f;
        bool unpatched = (parameters.Trigger & TriggerState.Unpatched) != 0;
        bool rising = (parameters.Trigger & TriggerState.RisingEdge) != 0;

        // the three models, naive, SAM and LPC, blended
        if (group <= 2.0f)
        {
            alreadyEnveloped = false;
            float blend = group;
            Span<float> t0 = temp0.AsSpan(0, size);
            Span<float> t1 = temp1.AsSpan(0, size);
            if (group <= 1.0f)
            {
                naive.Render(parameters.Trigger == TriggerState.RisingEdge, f0, parameters.Morph, parameters.Timbre, aux, output);
            }
            else
            {
                controller.Render(unpatched, rising, -1, f0, 0.0f, 0.0f, parameters.Morph, parameters.Timbre, 1.0f, aux, output);
                blend = 2.0f - blend;
            }

            sam.Render(parameters.Trigger == TriggerState.RisingEdge, f0, parameters.Morph, parameters.Timbre, t0, t1);
            blend *= blend * (3.0f - (2.0f * blend));
            blend *= blend * (3.0f - (2.0f * blend));
            for (int i = 0; i < size; i++)
            {
                aux[i] += (t0[i] - aux[i]) * blend;
                output[i] += (t1[i] - output[i]) * blend;
            }
        }
        else
        {
            // words of the LPC banks
            int bank = wordBankQuantizer.Process((group - 2.0f) * 0.275f) - 1;
            bool replayProsody = bank >= 0 && !unpatched;
            alreadyEnveloped = replayProsody;
            controller.Render(
                unpatched, rising, bank, f0, ProsodyAmount, Speed, parameters.Morph, parameters.Timbre, replayProsody ? parameters.Accent : 1.0f, aux, output);
        }
    }
}
