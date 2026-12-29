// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/voice.h, voice.cc and patch.h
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

/// <summary>The resonator models of an Elements voice: the modal resonator, one string, or five strings tuned to a chord.</summary>
internal enum ResonatorModel
{
    Modal,
    String,
    Strings,

    /// <summary>The Ominous voice (the module's easter egg): two FM oscillators with filters and spatializers instead of exciters and a resonator.</summary>
    Ominous,
}

/// <summary>The patch of Elements: every knob of the module, 0..1 (space 0..2).</summary>
internal sealed class ElementsPatch
{
    public float ExciterEnvelopeShape { get; set; }
    public float ExciterBowLevel { get; set; }
    public float ExciterBowTimbre { get; set; }
    public float ExciterBlowLevel { get; set; }
    public float ExciterBlowMeta { get; set; }
    public float ExciterBlowTimbre { get; set; }
    public float ExciterStrikeLevel { get; set; }
    public float ExciterStrikeMeta { get; set; }
    public float ExciterStrikeTimbre { get; set; }
    public float ExciterSignature { get; set; }
    public float ResonatorGeometry { get; set; }
    public float ResonatorBrightness { get; set; }
    public float ResonatorDamping { get; set; }
    public float ResonatorPosition { get; set; }
    public float ResonatorModulationFrequency { get; set; }
    public float ResonatorModulationOffset { get; set; }
    public float ReverbDiffusion { get; set; }
    public float ReverbLp { get; set; }
    public float Space { get; set; }

    /// <summary>Gets or sets the bow speak (AMPLE addition, not in the module): 0..1, a burst of bow noise at the start of a note.</summary>
    public float BowSpeak { get; set; }
}

/// <summary>One voice of Elements: an envelope, the bow, blow and strike exciters, the tube, the diffuser and a resonator (modal or strings).</summary>
internal sealed class ElementsVoice
{
    private const int Strings = 5;
    private const int MaxBlock = ElementsPart.BlockSize;

    private static readonly float[][] Chords =
    [
        [0.0f, -12.0f, 0.0f, 0.01f, 12.0f],
        [0.0f, -12.0f, 3.0f, 7.0f, 10.0f],
        [0.0f, -12.0f, 3.0f, 7.0f, 12.0f],
        [0.0f, -12.0f, 3.0f, 7.0f, 14.0f],
        [0.0f, -12.0f, 3.0f, 7.0f, 17.0f],
        [0.0f, -12.0f, 7.0f, 12.0f, 19.0f],
        [0.0f, -12.0f, 4.0f, 7.0f, 17.0f],
        [0.0f, -12.0f, 4.0f, 7.0f, 14.0f],
        [0.0f, -12.0f, 4.0f, 7.0f, 12.0f],
        [0.0f, -12.0f, 4.0f, 7.0f, 11.0f],
        [0.0f, -12.0f, 5.0f, 7.0f, 12.0f],
    ];

    private readonly ElementsEnvelope envelope = new();
    private readonly ElementsTube tube = new();
    private readonly ElementsExciter bow;
    private readonly ElementsExciter blow;
    private readonly ElementsExciter strike;
    private readonly ElementsDiffuser diffuser = new();
    private readonly ElementsResonator resonator = new();
    private readonly ElementsString[] strings = new ElementsString[Strings];
    private readonly DcBlocker dcBlocker = new();
    private readonly float[] bowBuffer = new float[MaxBlock];
    private readonly float[] bowStrengthBuffer = new float[MaxBlock];
    private readonly float[] blowBuffer = new float[MaxBlock];
    private readonly float[] strikeBuffer = new float[MaxBlock];
    private float strength;
    private float speak;
    private float envelopeValue;
    private float exciterLevel;
    private bool previousGate;
    private ResonatorModel model;
    private float chordIndex;

    public ElementsVoice(StmRandom random, bool steadyBow = false)
    {
        resonator.Steady = steadyBow;
        bow = new ElementsExciter(random);
        blow = new ElementsExciter(random);
        strike = new ElementsExciter(random);
        for (int i = 0; i < Strings; i++) strings[i] = new ElementsString(random);
    }

    /// <summary>Gets the level meter of the exciter (as the module's LED).</summary>
    public float ExciterLevel => exciterLevel;

    public ResonatorModel Model { get => model; set => model = value; }

    // the bow speak of AMPLE: up to 16 times the bow noise at the start of a note, falling with a time constant of 60 ms
    private const float SpeakGain = 15.0f;
    private static readonly float SpeakDecay = (float)Ample.Speech.DeterministicMath.Exp(-1.0 / (0.06 * ElementsPart.SampleRate));

    public void Init()
    {
        speak = 0.0f;
        envelope.Init();
        bow.Init();
        blow.Init();
        strike.Init();
        diffuser.Init();
        tube.Init();
        ResetResonator();
        bow.SetModel(ExciterModel.Flow);
        bow.SetParameter(0.7f);
        bow.SetTimbre(0.5f);
        blow.SetModel(ExciterModel.GranularSamplePlayer);
        envelope.SetAdsr(0.5f, 0.5f, 0.5f, 0.5f);
        previousGate = false;
        strength = 0.0f;
        exciterLevel = 0.0f;
        envelopeValue = 0.0f;
        chordIndex = 0.0f;
        model = ResonatorModel.Modal;
    }

    public void Panic() => ResetResonator();

    private void ResetResonator()
    {
        resonator.Init();
        for (int i = 0; i < Strings; i++) strings[i].Init(true);
        dcBlocker.Init(1.0f - (10.0f / ElementsPart.SampleRate));
        resonator.SetResolution(52);   // Runs with 56 extremely tightly.
    }

    /// <summary>The gate flags of this block; <paramref name="retrigger"/> makes a rising edge although the gate was already high (a new note).</summary>
    private GateFlags GetGateFlags(bool gateIn, bool retrigger)
    {
        GateFlags flags = GateFlags.None;
        if (gateIn)
        {
            if (!previousGate || retrigger) flags |= GateFlags.RisingEdge;
            flags |= GateFlags.Gate;
        }
        else if (previousGate)
        {
            flags = GateFlags.FallingEdge;
        }

        previousGate = gateIn;
        return flags;
    }

    /// <summary>Renders one block (at most 16 samples): the raw exciter signal, the resonator's center and its side channel.</summary>
    public void Process(ElementsPatch patch, float frequency, float strengthIn, bool gateIn, bool retrigger, ReadOnlySpan<float> blowIn,
        ReadOnlySpan<float> strikeIn, Span<float> raw, Span<float> center, Span<float> sides)
    {
        int size = raw.Length;
        GateFlags flags = GetGateFlags(gateIn, retrigger);
        if ((flags & GateFlags.RisingEdge) != 0) speak = 1.0f;

        // Compute the envelope.
        float envelopeGain = 1.0f;
        float shape = patch.ExciterEnvelopeShape;
        if (shape < 0.4f)
        {
            float a = (shape * 0.75f) + 0.15f;
            float dr = a * 1.8f;
            envelope.SetAdsr(a, dr, 0.0f, dr);
            envelopeGain = 5.0f - (shape * 10.0f);
        }
        else if (shape < 0.6f)
        {
            float s = (shape - 0.4f) * 5.0f;
            envelope.SetAdsr(0.45f, 0.81f, s, 0.81f);
        }
        else
        {
            float a = ((1.0f - shape) * 0.75f) + 0.15f;
            float dr = a * 1.8f;
            envelope.SetAdsr(a, dr, 1.0f, dr);
        }

        float newEnvelopeValue = envelope.Process(flags) * envelopeGain;
        float envelopeIncrement = (newEnvelopeValue - envelopeValue) / size;

        // Configure and evaluate exciters.
        float brightnessFactor = 0.4f + (0.6f * patch.ResonatorBrightness);
        bow.SetTimbre(patch.ExciterBowTimbre * brightnessFactor);
        blow.SetParameter(patch.ExciterBlowMeta);
        blow.SetTimbre(patch.ExciterBlowTimbre);
        blow.SetSignature(patch.ExciterSignature);
        float strikeMeta = patch.ExciterStrikeMeta;
        strike.SetMeta(strikeMeta <= 0.4f ? strikeMeta * 0.625f : (strikeMeta * 1.25f) - 0.25f, ExciterModel.SamplePlayer, ExciterModel.Particles);
        strike.SetTimbre(patch.ExciterStrikeTimbre);
        strike.SetSignature(patch.ExciterSignature);

        Span<float> bowOut = bowBuffer.AsSpan(0, size);
        Span<float> bowStrength = bowStrengthBuffer.AsSpan(0, size);
        Span<float> blowOut = blowBuffer.AsSpan(0, size);
        Span<float> strikeOut = strikeBuffer.AsSpan(0, size);
        bow.Process(flags, bowOut);

        float blowLevel = patch.ExciterBlowLevel * 1.5f;
        float tubeLevel = blowLevel > 1.0f ? (blowLevel - 1.0f) * 2.0f : 0.0f;
        blowLevel = blowLevel < 1.0f ? blowLevel * 0.4f : 0.4f;
        blow.Process(flags, blowOut);
        tube.Process(frequency, newEnvelopeValue, patch.ResonatorDamping, tubeLevel, blowOut, tubeLevel * 0.5f);
        for (int i = 0; i < size; i++) blowOut[i] = (blowOut[i] * blowLevel) + blowIn[i];
        diffuser.Process(blowOut);
        strike.Process(flags, strikeOut);

        // Raising the strike level beyond a point does not change the exciter amplitude but mixes the raw exciter into the output.
        float strikeLevel = patch.ExciterStrikeLevel * 1.25f;
        float strikeBleed = strikeLevel > 1.0f ? (strikeLevel - 1.0f) * 2.0f : 0.0f;
        strikeLevel = strikeLevel < 1.0f ? strikeLevel : 1.0f;
        strikeLevel *= 1.5f;

        // The strength parameter is very sensitive to zipper noise.
        strengthIn *= 256.0f;
        float strengthIncrement = (strengthIn - strength) / size;

        // Sum all sources of excitation.
        for (int i = 0; i < size; i++)
        {
            strength += strengthIncrement;
            envelopeValue += envelopeIncrement;
            float inputSample = 0.0f;
            float e = envelopeValue;
            float strengthLut = strength;
            int strengthIntegral = (int)strengthLut;
            float strengthFractional = strengthLut - (float)strengthIntegral;
            float accent = ElementsTables.AccentGainCoarse[strengthIntegral] * ElementsTables.AccentGainFine[(int)(256.0f * strengthFractional)];
            bowStrength[i] = e * patch.ExciterBowLevel;
            strikeOut[i] *= accent;
            e *= accent;
            inputSample += bowOut[i] * bowStrength[i] * 0.125f * accent * (1.0f + (SpeakGain * patch.BowSpeak * speak));
            speak *= SpeakDecay;
            inputSample += blowOut[i] * e;
            inputSample += strikeOut[i] * strikeLevel;
            inputSample += strikeIn[i];
            raw[i] = inputSample * 0.5f;
        }

        // Update meter for exciter.
        for (int i = 0; i < size; i++)
        {
            float error = (raw[i] * raw[i]) - exciterLevel;
            exciterLevel += error * (error > 0.0f ? 0.5f : 0.001f);
        }

        // Some exciters can cause palm mutes on release.
        float damping = patch.ResonatorDamping;
        damping -= strike.Damping * strikeLevel * 0.125f;
        damping -= (1.0f - bowStrength[0]) * patch.ExciterBowLevel * 0.0625f;
        if (damping <= 0.0f) damping = 0.0f;

        if (model == ResonatorModel.Modal)
        {
            resonator.SetFrequency(frequency);
            resonator.SetGeometry(patch.ResonatorGeometry);
            resonator.SetBrightness(patch.ResonatorBrightness);
            resonator.SetPosition(patch.ResonatorPosition);
            resonator.SetDamping(damping);
            resonator.SetModulationFrequency(patch.ResonatorModulationFrequency);
            resonator.SetModulationOffset(patch.ResonatorModulationOffset);
            resonator.Process(bowStrength, raw, center, sides);
        }
        else
        {
            int notes = model == ResonatorModel.String ? 1 : Strings;
            float normalization = 1.0f / (float)notes;
            dcBlocker.Process(raw);
            for (int i = 0; i < size; i++) raw[i] *= normalization;
            float chord = patch.ResonatorGeometry * 10.0f;
            float hysteresis = chord > chordIndex ? -0.1f : 0.1f;
            int index = Math.Clamp((int)(chord + hysteresis + 0.5f), 0, 10);
            chordIndex = (float)index;
            center.Clear();
            sides.Clear();
            for (int i = 0; i < notes; i++)
            {
                float transpose = Chords[index][i];
                strings[i].SetFrequency(frequency * Units.SemitonesToRatio(transpose));
                strings[i].SetBrightness(patch.ResonatorBrightness);
                strings[i].SetPosition(patch.ResonatorPosition);
                strings[i].SetDamping(damping);
                if (notes == 1)
                {
                    strings[i].SetDispersion(patch.ResonatorGeometry);
                }
                else
                {
                    float b = patch.ResonatorBrightness;
                    strings[i].SetDispersion(b < 0.5f ? 0.0f : (b - 0.5f) * -0.4f);
                }

                strings[i].Process(raw, center, sides);
            }

            for (int i = 0; i < size; i++)
            {
                float left = center[i];
                float right = sides[i];
                center[i] = left - right;
                sides[i] = left + right;
            }
        }

        // This is where the raw mallet signal bleeds through the exciter output.
        for (int i = 0; i < size; i++) center[i] += strikeBleed * strikeOut[i];
    }
}
