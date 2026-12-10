// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/voice.h, plaits/dsp/voice.cc.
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

/// <summary>The settings of the panel: the knobs and the attenuverters.</summary>
internal struct Patch
{
    /// <summary>The pitch as a MIDI note.</summary>
    public float Note;

    /// <summary>HARMONICS, 0..1.</summary>
    public float Harmonics;

    /// <summary>TIMBRE, 0..1.</summary>
    public float Timbre;

    /// <summary>MORPH, 0..1.</summary>
    public float Morph;

    /// <summary>The FM attenuverter, -1..1 (the amount of the decay envelope on the pitch when nothing is patched into FM).</summary>
    public float FrequencyModulationAmount;

    /// <summary>The TIMBRE attenuverter, -1..1.</summary>
    public float TimbreModulationAmount;

    /// <summary>The MORPH attenuverter, -1..1.</summary>
    public float MorphModulationAmount;

    /// <summary>The engine, 0..23.</summary>
    public int Engine;

    /// <summary>The decay of the low pass gate and of the internal envelope, 0..1.</summary>
    public float Decay;

    /// <summary>The colour of the low pass gate (0 VCA, 1 filter), 0..1.</summary>
    public float LpgColour;
}

/// <summary>The control voltages of the inputs.</summary>
internal struct Modulations
{
    /// <summary>The engine CV.</summary>
    public float Engine;

    /// <summary>The V/OCT input, in semitones.</summary>
    public float Note;

    /// <summary>The FM input.</summary>
    public float Frequency;

    /// <summary>The HARMONICS input.</summary>
    public float Harmonics;

    /// <summary>The TIMBRE input.</summary>
    public float Timbre;

    /// <summary>The MORPH input.</summary>
    public float Morph;

    /// <summary>The TRIG input (high above 0.3, low below 0.1).</summary>
    public float Trigger;

    /// <summary>The LEVEL input, 0..1.</summary>
    public float Level;

    /// <summary>Gets whether FM is patched.</summary>
    public bool FrequencyPatched;

    /// <summary>Gets whether TIMBRE is patched.</summary>
    public bool TimbrePatched;

    /// <summary>Gets whether MORPH is patched.</summary>
    public bool MorphPatched;

    /// <summary>Gets whether TRIG is patched.</summary>
    public bool TriggerPatched;

    /// <summary>Gets whether LEVEL is patched.</summary>
    public bool LevelPatched;
}

/// <summary>The limiter or gain, and the low pass gate, of one output.</summary>
internal sealed class ChannelPostProcessor
{
    private readonly Limiter limiter = new();
    private readonly LowPassGate lpg = new();

    /// <summary>Clears the state.</summary>
    public void Init()
    {
        lpg.Init();
        Reset();
    }

    /// <summary>Resets the limiter.</summary>
    public void Reset() => limiter.Init();

    /// <summary>Processes a block into 16-bit samples (inverted, as the codec output of the module).</summary>
    public void Process(float gain, bool bypassLpg, float lpgGain, float lpgFrequency, float lpgHfBleed, Span<float> input, Span<short> output)
    {
        if (gain < 0.0f) limiter.Process(-gain, input);
        float postGain = (gain < 0.0f ? 1.0f : gain) * -32767.0f;
        if (!bypassLpg)
        {
            lpg.Process(postGain * lpgGain, lpgFrequency, lpgHfBleed, input, output);
        }
        else
        {
            for (int i = 0; i < input.Length; i++) output[i] = (short)StmDsp.Clip16(1 + (int)(input[i] * postGain));
        }
    }
}

/// <summary>
/// The synthesis voice of Plaits: the engine choice, the trigger (delayed 5 blocks as in the source), the internal decay envelope, the
/// modulation of the parameters and the low pass gate. Engines are made when they are first chosen (the source keeps all of them in one RAM).
/// </summary>
internal sealed class Voice
{
    /// <summary>The number of engines of Plaits 1.2.</summary>
    public const int MaxEngines = 24;

    /// <summary>How many blocks the trigger is delayed (1.25 ms at 48 kHz in blocks of 12).</summary>
    public const int TriggerDelay = 5;

    /// <summary>
    /// How many blocks after it goes in the trigger reaches the engine: the delay line is read after its write, so a read at
    /// <see cref="TriggerDelay"/> gives the value of <see cref="TriggerDelay"/> - 1 blocks ago (the same in the source).
    /// </summary>
    public const int HeardTriggerDelay = TriggerDelay - 1;

    private const int MaxTriggerDelay = 8;

    // already enveloped, OUT gain, AUX gain, per engine (Voice::Init of the source)
    private static readonly (bool Enveloped, float Out, float Aux)[] Settings =
    [
        (false, 1.0f, 1.0f), (false, 0.7f, 0.7f), (true, 1.0f, 1.0f), (true, 1.0f, 1.0f), (true, 1.0f, 1.0f), (false, 0.7f, 0.7f),
        (false, 0.8f, 0.8f), (false, 0.5f, 0.5f), (false, 0.8f, 0.8f), (false, 0.7f, 0.6f), (false, 0.6f, 0.6f), (false, 0.7f, 0.6f),
        (false, 0.8f, 0.8f), (false, 0.6f, 0.6f), (false, 0.8f, 0.8f), (false, -0.7f, 0.8f), (false, -3.0f, 1.0f), (false, -1.0f, -1.0f),
        (false, -2.0f, 1.0f), (true, -1.0f, 0.8f), (true, -1.0f, 0.8f), (true, 0.8f, 0.8f), (true, 0.8f, 0.8f), (true, 0.8f, 0.8f),
    ];

    private readonly Engine?[] engines = new Engine?[MaxEngines];
    private readonly StmRandom random;
    private readonly HysteresisQuantizer2 engineQuantizer = new();
    private readonly DecayEnvelope decayEnvelope = new();
    private readonly LpgEnvelope lpgEnvelope = new();
    private readonly DelayLine triggerDelay = new(MaxTriggerDelay);
    private readonly ChannelPostProcessor outPostProcessor = new();
    private readonly ChannelPostProcessor auxPostProcessor = new();
    private readonly float[] outBuffer = new float[PlaitsDsp.MaxBlockSize];
    private readonly float[] auxBuffer = new float[PlaitsDsp.MaxBlockSize];
    private int previousEngineIndex;
    private float engineCv;
    private float previousNote;
    private bool triggerState;

    /// <summary>Makes a voice with its own random generator.</summary>
    public Voice(StmRandom random)
    {
        this.random = random;
        engineQuantizer.Init(MaxEngines, 0.05f, true);
        previousEngineIndex = -1;
        engineCv = 0.0f;
        outPostProcessor.Init();
        auxPostProcessor.Init();
        decayEnvelope.Init();
        lpgEnvelope.Init();
        triggerState = false;
        previousNote = 0.0f;
        triggerDelay.Init();
    }

    /// <summary>Gets or sets whether the chord engines use the 17 chords of the source's JON_CHORDS build (set before the first render).</summary>
    public bool ExtendedChords { get; set; }

    /// <summary>Gets or sets the user data per engine (the module's flash slot: custom waves, six-op banks), or null for the built-in data.</summary>
    public Func<int, byte[]?>? UserData { get; set; }

    /// <summary>Gets the engine used for the last block.</summary>
    public int ActiveEngine => previousEngineIndex;

    /// <summary>Gets whether an engine index has a port.</summary>
    public static bool IsPorted(int index) => index is >= 0 and < MaxEngines && Create(index) is not null;

    /// <summary>Makes the engine of an index, or null when it is not ported.</summary>
    internal static Engine? Create(int index) => index switch
    {
        8 => new VirtualAnalogEngine(),
        10 => new FmEngine(),
        15 => new SpeechEngine(),
        19 => new StringEngine(),
        _ => PlaitsEngines.CreateMore(index),
    };

    private Engine GetEngine(int index)
    {
        // the three six-op banks are one engine instance in the source, so its voices carry over a bank change
        if (index is 3 or 4) index = 2;
        if (engines[index] is { } existing) return existing;
        Engine engine = Create(index) ?? throw new InvalidOperationException($"Plaits engine {index} is not ported");
        engine.PostProcessing = new PostProcessingSettings
        {
            AlreadyEnveloped = Settings[index].Enveloped,
            OutGain = Settings[index].Out,
            AuxGain = Settings[index].Aux,
        };
        engine.Init(random);
        if (engine is IChordSet chordSet) chordSet.ExtendedChords = ExtendedChords;
        engines[index] = engine;
        return engine;
    }

    /// <summary>Renders a block of up to <see cref="PlaitsDsp.MaxBlockSize"/> samples into OUT and AUX.</summary>
    public void Render(in Patch patch, in Modulations modulations, Span<short> output, Span<short> aux)
    {
        int size = output.Length;

        // trigger, LPG, internal envelope; the trigger is delayed by 1 ms against sequencers whose CV lags the gate
        triggerDelay.Write(modulations.Trigger);
        float triggerValue = triggerDelay.Read(TriggerDelay);
        bool previousTriggerState = triggerState;
        if (!previousTriggerState)
        {
            if (triggerValue > 0.3f)
            {
                triggerState = true;
                if (!modulations.LevelPatched) lpgEnvelope.Trigger();
                decayEnvelope.Trigger();
                engineCv = modulations.Engine;
            }
        }
        else if (triggerValue < 0.1f)
        {
            triggerState = false;
        }

        if (!modulations.TriggerPatched) engineCv = modulations.Engine;

        // engine selection
        int engineIndex = engineQuantizer.Process(patch.Engine, engineCv);
        Engine e = GetEngine(engineIndex);
        if (engineIndex != previousEngineIndex)
        {
            byte[]? data = UserData?.Invoke(engineIndex) ?? (engineIndex is >= 2 and <= 4 ? PlaitsTables.FmPatches[engineIndex - 2] : null);
            e.LoadUserData(data);
            e.Reset();
            outPostProcessor.Reset();
            previousEngineIndex = engineIndex;
        }

        EngineParameters p = default;
        bool risingEdge = triggerState && !previousTriggerState;
        float note = (modulations.Note + previousNote) * 0.5f;
        previousNote = modulations.Note;
        PostProcessingSettings ppS = e.PostProcessing;
        p.Trigger = modulations.TriggerPatched
            ? (risingEdge ? TriggerState.RisingEdge : TriggerState.Low) | (triggerState ? TriggerState.High : TriggerState.Low)
            : TriggerState.Unpatched;

        float shortDecay = 200.0f * PlaitsDsp.BlockSize / PlaitsDsp.SampleRate * Units.SemitonesToRatio(-96.0f * patch.Decay);
        decayEnvelope.Process(shortDecay * 2.0f);
        float compressedLevel = 1.3f * modulations.Level / (0.3f + MathF.Abs(modulations.Level));
        compressedLevel = StmDsp.Constrain(compressedLevel, 0.0f, 1.0f);
        p.Accent = modulations.LevelPatched ? compressedLevel : 0.8f;
        bool useInternalEnvelope = modulations.TriggerPatched;

        // the synthesis parameters
        p.Harmonics = StmDsp.Constrain(patch.Harmonics + modulations.Harmonics, 0.0f, 1.0f);
        float internalEnvelopeAmplitude = 1.0f;
        float internalEnvelopeAmplitudeTimbre = 1.0f;
        if (engineIndex == 15 && e is SpeechEngine speech)
        {
            internalEnvelopeAmplitude = StmDsp.Constrain(2.0f - (p.Harmonics * 6.0f), 0.0f, 1.0f);
            speech.ProsodyAmount = !modulations.TriggerPatched || modulations.FrequencyPatched ? 0.0f : patch.FrequencyModulationAmount;
            speech.Speed = !modulations.TriggerPatched || modulations.MorphPatched ? 0.0f : patch.MorphModulationAmount;
        }
        else if (engineIndex == 7 && e is IEnvelopeShaped chiptune)
        {
            if (modulations.TriggerPatched && !modulations.TimbrePatched)
            {
                // the envelope on TIMBRE is off, and the envelope generator built into the chiptune engine is on
                internalEnvelopeAmplitudeTimbre = 0.0f;
                chiptune.SetEnvelopeShape(patch.TimbreModulationAmount);
            }
            else
            {
                chiptune.SetEnvelopeShape(IEnvelopeShaped.NoEnvelope);
            }
        }

        float envelope = decayEnvelope.Value;
        p.Note = ApplyModulations(
            patch.Note + note, patch.FrequencyModulationAmount, modulations.FrequencyPatched, modulations.Frequency, useInternalEnvelope,
            internalEnvelopeAmplitude * envelope * envelope * 48.0f, 1.0f, -119.0f, 120.0f);
        p.Timbre = ApplyModulations(
            patch.Timbre, patch.TimbreModulationAmount, modulations.TimbrePatched, modulations.Timbre, useInternalEnvelope,
            internalEnvelopeAmplitudeTimbre * envelope, 0.0f, 0.0f, 1.0f);
        p.Morph = ApplyModulations(
            patch.Morph, patch.MorphModulationAmount, modulations.MorphPatched, modulations.Morph, useInternalEnvelope,
            internalEnvelopeAmplitude * envelope, 0.0f, 0.0f, 1.0f);

        bool alreadyEnveloped = ppS.AlreadyEnveloped;
        Span<float> outBlock = outBuffer.AsSpan(0, size);
        Span<float> auxBlock = auxBuffer.AsSpan(0, size);
        e.Render(p, outBlock, auxBlock, ref alreadyEnveloped);
        bool lpgBypass = alreadyEnveloped || (!modulations.LevelPatched && !modulations.TriggerPatched);

        // the LPG parameters
        if (!lpgBypass)
        {
            float hf = patch.LpgColour;
            float decayTail = (20.0f * PlaitsDsp.BlockSize / PlaitsDsp.SampleRate * Units.SemitonesToRatio((-72.0f * patch.Decay) + (12.0f * hf)))
                - shortDecay;
            if (modulations.LevelPatched)
            {
                lpgEnvelope.ProcessLp(compressedLevel, shortDecay, decayTail, hf);
            }
            else
            {
                float attack = PlaitsDsp.NoteToFrequency(p.Note) * PlaitsDsp.BlockSize * 2.0f;
                lpgEnvelope.ProcessPing(attack, shortDecay, decayTail, hf);
            }
        }
        else
        {
            lpgEnvelope.Init();
        }

        outPostProcessor.Process(ppS.OutGain, lpgBypass, lpgEnvelope.Gain, lpgEnvelope.Frequency, lpgEnvelope.HfBleed, outBlock, output);
        auxPostProcessor.Process(ppS.AuxGain, lpgBypass, lpgEnvelope.Gain, lpgEnvelope.Frequency, lpgEnvelope.HfBleed, auxBlock, aux);
    }

    private static float ApplyModulations(
        float baseValue, float modulationAmount, bool useExternalModulation, float externalModulation, bool useInternalEnvelope, float envelope,
        float defaultInternalModulation, float minimumValue, float maximumValue)
    {
        float value = baseValue;
        modulationAmount *= MathF.Max(MathF.Abs(modulationAmount) - 0.05f, 0.05f);
        modulationAmount *= 1.05f;
        float modulation = useExternalModulation ? externalModulation : useInternalEnvelope ? envelope : defaultInternalModulation;
        value += modulationAmount * modulation;
        return StmDsp.Constrain(value, minimumValue, maximumValue);
    }
}

/// <summary>An engine with a built-in envelope generator that the voice drives from the TIMBRE attenuverter (the chiptune engine).</summary>
internal interface IEnvelopeShaped
{
    /// <summary>The value that turns the built-in envelope off.</summary>
    const float NoEnvelope = 2.0f;

    /// <summary>Sets the envelope shape (-1..1) or <see cref="NoEnvelope"/>.</summary>
    void SetEnvelopeShape(float shape);
}
