// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine2/six_op_engine.h, plaits/dsp/engine2/six_op_engine.cc.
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
/// Six-operator FM: a bank of 32 patches in the packed 128-byte format, two voices that alternate on each trigger. HARMONICS: the patch,
/// TIMBRE: the modulator levels (brightness), MORPH: the envelope times; without a trigger, MORPH scrubs through the envelopes.
/// </summary>
internal sealed class SixOpEngine : Engine
{
    private const int NumVoices = 2;
    private const int NumPatchesPerBank = 32;
    private readonly HysteresisQuantizer2 patchIndexQuantizer = new();
    private readonly FmAlgorithms algorithms = new();
    private readonly FmPatch[] patches = new FmPatch[NumPatchesPerBank];
    private readonly SixOpVoice[] voice = [new(), new()];
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize * NumVoices * 3];
    private readonly float[] accBuffer = new float[PlaitsDsp.MaxBlockSize * NumVoices];
    private StmRandom random = null!;
    private int activeVoice, renderedVoice;

    /// <inheritdoc/>
    public override void Init(StmRandom r)
    {
        random = r;
        patchIndexQuantizer.Init(32, 0.005f, false);
        for (int i = 0; i < NumPatchesPerBank; i++) patches[i] = new FmPatch();
        for (int i = 0; i < NumVoices; i++) voice[i].Init(algorithms, PlaitsDsp.CorrectedSampleRate);
        activeVoice = NumVoices - 1;
        renderedVoice = 0;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void LoadUserData(byte[]? userData)
    {
        if (userData is null || userData.Length < NumPatchesPerBank * FmPatch.SyxSize) return;
        for (int i = 0; i < NumPatchesPerBank; i++) patches[i].Unpack(userData.AsSpan(i * FmPatch.SyxSize, FmPatch.SyxSize));
        for (int i = 0; i < NumVoices; i++) voice[i].Patch = null;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        int patchIndex = patchIndexQuantizer.Process(parameters.Harmonics * 1.02f);
        if ((parameters.Trigger & TriggerState.Unpatched) != 0)
        {
            float t = parameters.Morph;
            voice[0].Lfo.Scrub(2.0f * PlaitsDsp.CorrectedSampleRate * t, random);
            for (int i = 0; i < NumVoices; i++)
            {
                voice[i].LoadPatch(patches[patchIndex]);
                FmVoice6.Parameters p = voice[i].Parameters;
                p.Sustain = i == 0;
                p.Gate = false;
                p.Note = parameters.Note;
                p.Velocity = parameters.Accent;
                p.Brightness = parameters.Timbre;
                p.EnvelopeControl = t;
                voice[i].SetModulations(voice[0].Lfo);
            }
        }
        else
        {
            if ((parameters.Trigger & TriggerState.RisingEdge) != 0)
            {
                activeVoice = (activeVoice + 1) % NumVoices;
                voice[activeVoice].LoadPatch(patches[patchIndex]);
                voice[activeVoice].Lfo.Reset();
            }

            FmVoice6.Parameters ap = voice[activeVoice].Parameters;
            ap.Note = parameters.Note;
            ap.Velocity = parameters.Accent;
            ap.EnvelopeControl = parameters.Morph;
            voice[activeVoice].Lfo.Step(size, random);
            for (int i = 0; i < NumVoices; i++)
            {
                FmVoice6.Parameters p = voice[i].Parameters;
                p.Brightness = parameters.Timbre;
                p.Sustain = false;
                p.Gate = (parameters.Trigger & TriggerState.High) != 0 && i == activeVoice;
                if (voice[i].Patch != voice[activeVoice].Patch)
                {
                    voice[i].Lfo.Step(size, random);
                    voice[i].SetModulations(voice[i].Lfo);
                }
                else
                {
                    voice[i].SetModulations(voice[activeVoice].Lfo);
                }
            }
        }

        // each voice renders two blocks at once, in turn; the block ahead is kept for the next call
        Array.Copy(accBuffer, 0, tempBuffer, 0, (NumVoices - 1) * size);
        Array.Clear(tempBuffer, (NumVoices - 1) * size, size);
        renderedVoice = (renderedVoice + 1) % NumVoices;
        voice[renderedVoice].Render(tempBuffer, size * NumVoices);
        for (int i = 0; i < size; i++) aux[i] = output[i] = StmDsp.SoftClip(tempBuffer[i] * 0.25f);
        Array.Copy(tempBuffer, size, accBuffer, 0, (NumVoices - 1) * size);
    }

    private sealed class SixOpVoice
    {
        private readonly FmVoice6 fmVoice = new();

        public FmPatch? Patch { get; set; }

        public FmLfo Lfo { get; } = new();

        public FmVoice6.Parameters Parameters { get; } = new();

        public void Init(FmAlgorithms algorithms, float sampleRate)
        {
            fmVoice.Init(algorithms, sampleRate);
            Lfo.Init(sampleRate);
            Parameters.Sustain = false;
            Parameters.Gate = false;
            Parameters.Note = 48.0f;
            Parameters.Velocity = 0.5f;
            Parameters.Brightness = 0.5f;
            Parameters.EnvelopeControl = 0.5f;
            Parameters.PitchMod = 0.0f;
            Parameters.AmpMod = 0.0f;
            Patch = null;
        }

        public void LoadPatch(FmPatch patch)
        {
            if (patch == Patch) return;
            Patch = patch;
            fmVoice.SetPatch(patch);
            Lfo.Set(patch);
        }

        public void SetModulations(FmLfo lfo)
        {
            Parameters.PitchMod = lfo.PitchMod;
            Parameters.AmpMod = lfo.AmpMod;
        }

        public void Render(float[] buffer, int size)
        {
            if (Patch is null) return;
            fmVoice.Render(Parameters, buffer, size);
        }
    }
}
