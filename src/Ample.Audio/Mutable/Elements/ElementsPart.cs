// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/part.h, part.cc and dsp.h
// (https://github.com/pichenettes/eurorack). Changed for AMPLE: the number of voices is a setting (the module has one), each voice has
// its own gate, note and strength, and a new note can retrigger a voice whose gate is still high.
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

/// <summary>A group of Elements voices with the mixdown, the pre-clipping, the resonator meter (panic) and the reverb of the module.</summary>
internal sealed class ElementsPart
{
    /// <summary>The rate the module runs at; its tables and constants are made for it.</summary>
    public const float SampleRate = 32000.0f;

    /// <summary>The block size of the module: parameters, gates and the envelope move once per block.</summary>
    public const int BlockSize = 16;

    private readonly ElementsVoice[] voices;
    private readonly ElementsOminousVoice[] ominousVoices;
    private readonly float[] silence = new float[BlockSize];
    private readonly ElementsReverb reverb = new();
    private readonly float[] rawBuffer = new float[BlockSize];
    private readonly float[] centerBuffer = new float[BlockSize];
    private readonly float[] sidesBuffer = new float[BlockSize];
    private readonly float[] voicePeak;
    private bool panic;
    private bool easterEgg;
    private float resonatorLevel;

    public ElementsPart(int voiceCount, StmRandom random, bool steadyBow = false)
    {
        voices = new ElementsVoice[voiceCount];
        voicePeak = new float[voiceCount];
        ominousVoices = new ElementsOminousVoice[voiceCount];
        for (int i = 0; i < voiceCount; i++)
        {
            voices[i] = new ElementsVoice(random, steadyBow);
            ominousVoices[i] = new ElementsOminousVoice();
        }
    }

    public ElementsPatch Patch { get; } = new();

    /// <summary>Gets the number of voices.</summary>
    public int Voices => voices.Length;

    public void Init(ResonatorModel model)
    {
        Patch.ExciterEnvelopeShape = 1.0f;
        Patch.ExciterBowLevel = 0.0f;
        Patch.ExciterBowTimbre = 0.5f;
        Patch.ExciterBlowLevel = 0.0f;
        Patch.ExciterBlowMeta = 0.5f;
        Patch.ExciterBlowTimbre = 0.5f;
        Patch.ExciterStrikeLevel = 0.8f;
        Patch.ExciterStrikeMeta = 0.5f;
        Patch.ExciterStrikeTimbre = 0.5f;
        Patch.ExciterSignature = 0.0f;
        Patch.ResonatorGeometry = 0.2f;
        Patch.ResonatorBrightness = 0.5f;
        Patch.ResonatorDamping = 0.25f;
        Patch.ResonatorPosition = 0.3f;
        Patch.ResonatorModulationFrequency = 0.5f / SampleRate;
        Patch.ResonatorModulationOffset = 0.1f;
        Patch.ReverbDiffusion = 0.625f;
        Patch.ReverbLp = 0.7f;
        Patch.Space = 0.5f;
        foreach (ElementsVoice voice in voices)
        {
            voice.Init();
            voice.Model = model == ResonatorModel.Ominous ? ResonatorModel.Modal : model;
        }

        foreach (ElementsOminousVoice voice in ominousVoices) voice.Init();
        easterEgg = model == ResonatorModel.Ominous;

        reverb.Init();
        resonatorLevel = 0.0f;
        panic = false;
    }

    /// <summary>
    /// Scrambles the words of a serial number into the patch values the knobs do not reach (Part::Seed): the speed and depth of the
    /// resonator's modulation, the diffusion and damping of the reverb, and the exciter signature. Each module sounds a little different.
    /// </summary>
    public void Seed(ReadOnlySpan<uint> words)
    {
        uint signature = 0xf0cacc1a;
        foreach (uint word in words)
        {
            signature ^= word;
            signature = unchecked((signature * 1664525u) + 1013904223u);
        }

        float Next()
        {
            float x = (signature & 7) / 8.0f;
            signature >>= 3;
            return x;
        }

        Patch.ResonatorModulationFrequency = (0.4f + (0.8f * Next())) / SampleRate;
        Patch.ResonatorModulationOffset = 0.05f + (0.1f * Next());
        Patch.ReverbDiffusion = 0.55f + (0.15f * Next());
        Patch.ReverbLp = 0.7f + (0.2f * Next());
        Patch.ExciterSignature = Next();
    }

    /// <summary>Gets whether a voice was below -120 dB in the last block (raw exciter, center and side).</summary>
    public bool IsQuiet(int voice) => voicePeak[voice] < 1e-6f;

    /// <summary>The frequency of a MIDI note in cycles per sample at 32 kHz, from the module's two tables (1/256 semitone steps).</summary>
    public static float Frequency(float midiPitch)
    {
        int pitch = (int)((midiPitch + 48.0f) * 256.0f);
        pitch = Math.Clamp(pitch, 0, 65535);
        return ElementsTables.MidiToFHigh[pitch >> 8] * ElementsTables.MidiToFLow[pitch & 0xff];
    }

    /// <summary>
    /// Renders one block into <paramref name="main"/> (the module's right output) and <paramref name="aux"/> (its left output, which carries the
    /// raw exciter when space is low). Per voice: its gate, MIDI pitch, strength (0..1), whether a new note starts in this block and whether
    /// it sleeps (not computed: AMPLE lets a voice sleep after a long silence; the module computes all voices all the time). <paramref name="modulation"/>
    /// (semitones, the FM input) moves every voice; the external inputs <paramref name="blowIn"/> and <paramref name="strikeIn"/> go to the active voice only.
    /// </summary>
    public void Process(ReadOnlySpan<bool> gates, ReadOnlySpan<float> notes, ReadOnlySpan<float> strengths, ReadOnlySpan<bool> retriggers,
        ReadOnlySpan<bool> asleep, float modulation, int activeVoice, ReadOnlySpan<float> blowIn, ReadOnlySpan<float> strikeIn, Span<float> main,
        Span<float> aux)
    {
        int size = main.Length;
        if (panic)
        {
            // If the resonator is blowing up, reset the state of the filters so they do not stay at NaN; the block passes the (silent) inputs.
            foreach (ElementsVoice voice in voices) voice.Panic();
            resonatorLevel = 0.0f;
            panic = false;
            blowIn.CopyTo(aux);
            strikeIn.CopyTo(main);
            return;
        }

        main.Clear();
        aux.Clear();

        // The raw signal gain, the stereo spread and the reverb from the "space" macro.
        float space = Patch.Space >= 1.0f ? 1.0f : Patch.Space;
        float rawGain = space <= 0.05f ? 1.0f : (space <= 0.1f ? 2.0f - (space * 20.0f) : 0.0f);
        space = space >= 0.1f ? space - 0.1f : 0.0f;
        float spread = space <= 0.7f ? space : 0.7f;
        float reverbAmount = space >= 0.5f ? 1.0f * (space - 0.5f) : 0.0f;
        float reverbTime = 0.35f + (1.2f * reverbAmount);

        Span<float> raw = rawBuffer.AsSpan(0, size);
        Span<float> center = centerBuffer.AsSpan(0, size);
        Span<float> sides = sidesBuffer.AsSpan(0, size);
        for (int v = 0; v < voices.Length; v++)
        {
            voicePeak[v] = 0.0f;
            if (asleep[v]) continue;
            ReadOnlySpan<float> blow = v == activeVoice ? blowIn : silence.AsSpan(0, size);
            ReadOnlySpan<float> strike = v == activeVoice ? strikeIn : silence.AsSpan(0, size);
            float midiPitch = notes[v] + modulation;
            if (easterEgg) ominousVoices[v].Process(Patch, midiPitch, strengths[v], gates[v], retriggers[v], blow, strike, raw, center, sides);
            else voices[v].Process(Patch, Frequency(midiPitch), strengths[v], gates[v], retriggers[v], blow, strike, raw, center, sides);

            // Mixdown.
            for (int j = 0; j < size; j++)
            {
                float side = sides[j] * spread;
                float r = center[j] - side;
                float l = center[j] + side;
                main[j] += r;
                aux[j] += l + ((raw[j] - l) * rawGain);
                voicePeak[v] = Math.Max(voicePeak[v], Math.Max(Math.Abs(raw[j]), Math.Max(Math.Abs(center[j]), Math.Abs(sides[j]))));
            }
        }

        // Pre-clipping (not for the Ominous voice).
        for (int i = 0; i < size && !easterEgg; i++)
        {
            main[i] = StmDsp.SoftLimit(main[i]);
            aux[i] = StmDsp.SoftLimit(aux[i]);
        }

        // Metering: a resonator that blows up resets on the next block.
        float level = resonatorLevel;
        for (int i = 0; i < size; i++)
        {
            float error = (main[i] * main[i]) - level;
            level += error * (error > 0.0f ? 0.05f : 0.0005f);
        }

        resonatorLevel = level;
        if (level >= 200.0f) panic = true;

        // Apply reverb.
        reverb.SetAmount(reverbAmount);
        reverb.SetDiffusion(Patch.ReverbDiffusion);
        bool freeze = Patch.Space >= 1.75f;
        if (freeze)
        {
            reverb.SetTime(1.0f);
            reverb.SetInputGain(0.0f);
            reverb.SetLp(1.0f);
        }
        else
        {
            reverb.SetTime(reverbTime);
            reverb.SetInputGain(0.2f);
            reverb.SetLp(Patch.ReverbLp);
        }

        reverb.Process(main, aux);
    }
}
