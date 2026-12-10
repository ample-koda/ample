// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/ominous_voice.h and ominous_voice.cc
// (https://github.com/pichenettes/eurorack): the hidden "easter egg" voice of the module, two FM oscillators with feedback, oversampled 8
// times, through two multimode filters and two rotating spatializers. AMPLE adds a retrigger flag (a new note while the gate is high).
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

/// <summary>The FIR decimator of the Ominous voice: 101 taps, one output for every <c>ratio</c> inputs.</summary>
internal sealed class ElementsFirDownsampler
{
    private const int FilterSize = 101;
    private const int BufferSize = 128;
    private const int Ratio = 8;

    // scipy.signal.remez(101, [0, 0.3 / 8, 0.495 / 8, 0.5], [1, 0]);
    private static readonly float[] Coefficients =
    [
        -0.001859272945f, 0.001184937535f, 0.001212413444f, 0.001369688661f, 0.001555406705f, 0.001685761819f, 0.001692922383f,
        0.001526182555f, 0.001157229282f, 0.000582212588f, -0.000172916131f, -0.001054896973f, -0.001981709311f, -0.002852566234f,
        -0.003555372122f, -0.003977161477f, -0.004020648315f, -0.003616652394f, -0.002735861951f, -0.001399720214f, 0.000314317050f,
        0.002272758644f, 0.004295073578f, 0.006166173855f, 0.007654982354f, 0.008534833653f, 0.008614353501f, 0.007761247708f,
        0.005919024408f, 0.003133736224f, -0.000445934810f, -0.004563290490f, -0.008867277113f, -0.012932060625f, -0.016287075604f,
        -0.018456326393f, -0.018994127671f, -0.017542469537f, -0.013838153737f, -0.007789574712f, 0.000541523640f, 0.010920252821f,
        0.022936167260f, 0.036030557729f, 0.049530599001f, 0.062696232995f, 0.074769247024f, 0.085030908865f, 0.092854033134f,
        0.097753623479f, 0.099422113893f, 0.097753623479f, 0.092854033134f, 0.085030908865f, 0.074769247024f, 0.062696232995f,
        0.049530599001f, 0.036030557729f, 0.022936167260f, 0.010920252821f, 0.000541523640f, -0.007789574712f, -0.013838153737f,
        -0.017542469537f, -0.018994127671f, -0.018456326393f, -0.016287075604f, -0.012932060625f, -0.008867277113f, -0.004563290490f,
        -0.000445934810f, 0.003133736224f, 0.005919024408f, 0.007761247708f, 0.008614353501f, 0.008534833653f, 0.007654982354f,
        0.006166173855f, 0.004295073578f, 0.002272758644f, 0.000314317050f, -0.001399720214f, -0.002735861951f, -0.003616652394f,
        -0.004020648315f, -0.003977161477f, -0.003555372122f, -0.002852566234f, -0.001981709311f, -0.001054896973f, -0.000172916131f,
        0.000582212588f, 0.001157229282f, 0.001526182555f, 0.001692922383f, 0.001685761819f, 0.001555406705f, 0.001369688661f,
        0.001212413444f, 0.001184937535f, -0.001859272945f,
    ];

    private readonly float[] buffer = new float[BufferSize * 2];
    private int ptr;

    public void Init()
    {
        Array.Clear(buffer);
        ptr = 0;
    }

    /// <summary>Decimates <paramref name="input"/> (a multiple of 8 samples) into <paramref name="output"/>.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        int n = 0, o = 0;
        while (n < input.Length)
        {
            for (int i = 0; i < Ratio; i++)
            {
                buffer[ptr + BufferSize] = buffer[ptr] = input[n++];
                ptr = (ptr + (BufferSize - 1)) & (BufferSize - 1);
            }

            float s = 0.0f;
            for (int i = 0; i < FilterSize; i++) s += buffer[ptr + i + 1] * Coefficients[i];
            output[o++] = s;
        }
    }
}

/// <summary>Places a source in the stereo field: a rotation around the listener, a distance, and a low-passed copy for what is behind.</summary>
internal sealed class ElementsSpatializer
{
    private readonly float[] behind = new float[ElementsPart.BlockSize];
    private readonly NaiveSvf behindFilter = new();
    private float left;
    private float right;
    private float angle;
    private float distance;
    private float fixedPosition;

    public void Init(float position)
    {
        angle = 0.0f;
        fixedPosition = position;
        left = 0.0f;
        right = 0.0f;
        distance = 0.0f;
        behindFilter.Init();
        behindFilter.SetFQ(FrequencyApproximation.Exact, 0.05f, 1.0f);
    }

    public void Rotate(float rotationSpeed)
    {
        angle += rotationSpeed;
        if (angle >= 1.0f) angle -= 1.0f;
        if (angle < 0.0f) angle += 1.0f;
    }

    public void SetDistance(float value) => distance = value;

    /// <summary>Adds the placed source to <paramref name="center"/> and <paramref name="sides"/>.</summary>
    public void Process(ReadOnlySpan<float> source, Span<float> center, Span<float> sides)
    {
        int size = source.Length;
        Span<float> back = behind.AsSpan(0, size);
        behindFilter.Process(FilterMode.LowPass, source, back, 1);
        float x = distance * StmDsp.InterpolateWrap(ElementsTables.Sine, angle, 4096.0f);
        float y = distance * StmDsp.InterpolateWrap(ElementsTables.Sine, angle + 0.25f, 4096.0f);
        float backFront = (1.0f + y) * 0.5f * distance;
        x += fixedPosition * (1.0f - distance);
        float targetLeft = StmDsp.InterpolateWrap(ElementsTables.Sine, (1.0f + x) * 0.125f, 4096.0f);
        float targetRight = StmDsp.InterpolateWrap(ElementsTables.Sine, (3.0f + x) * 0.125f, 4096.0f);

        // Prevent zipper noise during rendering.
        float step = 1.0f / (float)size;
        float leftIncrement = (targetLeft - left) * step;
        float rightIncrement = (targetRight - right) * step;
        for (int i = 0; i < size; i++)
        {
            left += leftIncrement;
            right += rightIncrement;
            float s = source[i] + (backFront * (back[i] - source[i]));
            float l = left * s;
            float r = right * s;
            center[i] += (l + r) * 0.5f;
            sides[i] += (l - r) * 0.5f / 0.7f;
        }
    }
}

/// <summary>A sine oscillator phase-modulated by a second sine (with feedback) and by an external signal.</summary>
internal sealed class ElementsFmOscillator
{
    private float fmAmount;
    private float previousSample;
    private uint phaseCarrier;
    private uint phaseMod;

    public void Init()
    {
        fmAmount = 0.0f;
        previousSample = 0.0f;
        phaseCarrier = 0;
        phaseMod = 0;
    }

    private static float MidiToIncrement(float midiPitch)
    {
        int pitch = (int)(midiPitch * 256.0f);
        pitch = 32768 + StmDsp.Clip16(pitch - 20480);
        return ElementsTables.MidiToIncrementHigh[pitch >> 8] * ElementsTables.MidiToFLow[pitch & 0xff];
    }

    private static float SineFm(uint phase, float fm)
    {
        // a negative modulation wraps the phase backwards (the C++ converts the float to uint32_t, which wraps on the host build)
        phase += unchecked((uint)(long)(fm * 2147483648.0f));
        uint integral = phase >> 20;
        float fractional = (float)(phase << 12) / 4294967296.0f;
        float a = ElementsTables.Sine[integral];
        float b = ElementsTables.Sine[integral + 1];
        return a + ((b - a) * fractional);
    }

    public void Process(float frequency, float ratio, float feedbackAmount, float targetFmAmount, ReadOnlySpan<float> externalFm,
        Span<float> destination)
    {
        int size = destination.Length;
        ratio = StmDsp.Interpolate(ElementsTables.FmFrequencyQuantizer, ratio, 128.0f);
        uint incCarrier = (uint)MidiToIncrement(frequency);
        uint incMod = (uint)MidiToIncrement(frequency + ratio);
        uint carrier = phaseCarrier;
        uint mod = phaseMod;

        // Linear interpolation on FM amount parameter.
        float step = 1.0f / (float)size;
        float amount = fmAmount;
        float amountIncrement = (targetFmAmount - amount) * step;
        float previous = previousSample;

        // To prevent aliasing, reduce FM amount when frequency or feedback are too high.
        float brightness = frequency + (ratio * 0.75f) - 60.0f + (feedbackAmount * 24.0f);
        float amountAttenuation = brightness <= 0.0f ? 1.0f : 1.0f - (brightness * brightness * 0.0015f);
        if (amountAttenuation < 0.0f) amountAttenuation = 0.0f;
        for (int i = 0; i < size; i++)
        {
            amount += amountIncrement;
            carrier += incCarrier;
            mod += incMod;
            float m = SineFm(mod, feedbackAmount * previous);
            destination[i] = previous = SineFm(carrier, amountAttenuation * ((m * amount) + externalFm[i]));
        }

        phaseCarrier = carrier;
        phaseMod = mod;
        fmAmount = amount;
        previousSample = previous;
    }
}

/// <summary>The Ominous voice of Elements: the module's knobs drive two FM oscillators, their filters and their place in the stereo field.</summary>
internal sealed class ElementsOminousVoice
{
    private const float OversamplingDownMidi = -36.0f;
    private const int OversamplingUp = 8;
    private const int Oscillators = 2;
    private static readonly float[] RotationSpeed = [1.0f, 1.123456f];

    private readonly float[] externalFmOversampled = new float[OversamplingUp * ElementsPart.BlockSize];
    private readonly float[] oscOversampled = new float[OversamplingUp * ElementsPart.BlockSize];
    private readonly float[] osc = new float[ElementsPart.BlockSize];
    private readonly ElementsEnvelope envelope = new();
    private readonly float[] oscLevel = new float[Oscillators];
    private readonly float[] externalFmState = new float[Oscillators];
    private readonly ElementsFmOscillator[] oscillator = [new(), new()];
    private readonly NaiveSvf[] iirDownsampler = [new(), new()];
    private readonly ElementsFirDownsampler[] firDownsampler = [new(), new()];
    private readonly Svf[] filter = [new(), new()];
    private readonly ElementsSpatializer[] spatializer = [new(), new()];
    private bool previousGate;
    private float levelState;
    private float damping;
    private float feedback;

    public void Init()
    {
        envelope.Init();
        envelope.SetAdsr(0.5f, 0.5f, 0.5f, 0.5f);
        previousGate = false;
        levelState = 0.0f;
        damping = 0.0f;
        feedback = 0.0f;
        for (int i = 0; i < Oscillators; i++)
        {
            externalFmState[i] = 0.0f;
            oscillator[i].Init();

            // Downsampling is done mostly by the FIR, but since its stopband attenuation peaks at -48 dB, the IIR adds a few dB for the
            // highest frequencies.
            firDownsampler[i].Init();
            iirDownsampler[i].Init();
            iirDownsampler[i].SetFQ(FrequencyApproximation.Exact, 1.0f / OversamplingUp * 0.8f, 0.5f);
            oscLevel[i] = 0.0f;
            filter[i].Init();
            spatializer[i].Init(i == 0 ? -0.7f : 0.7f);
        }
    }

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

    private static float MidiToFrequency(float midiPitch)
    {
        if (midiPitch < -12.0f) midiPitch = -12.0f;
        int pitch = (int)(midiPitch * 256.0f);
        pitch = 32768 + StmDsp.Clip16(pitch - 20480);
        return ElementsTables.MidiToFHigh[pitch >> 8] * ElementsTables.MidiToFLow[pitch & 0xff];
    }

    private void ConfigureEnvelope(ElementsPatch patch)
    {
        float shape = patch.ExciterEnvelopeShape;
        if (shape < 0.4f)
        {
            float dr = ((shape * 0.625f) + 0.2f) * 1.8f;
            envelope.SetAdsr(0.0f, dr, 0.0f, dr);
        }
        else if (shape < 0.6f)
        {
            float s = (shape - 0.4f) * 5.0f;
            envelope.SetAdsr(0.0f, 0.80f, s, 0.80f);
        }
        else
        {
            float dr = (((1.0f - shape) * 0.75f) + 0.15f) * 1.8f;
            envelope.SetAdsr(0.0f, dr, 1.0f, dr);
        }
    }

    private static void Upsample(ref float state, ReadOnlySpan<float> source, Span<float> destination)
    {
        const float down = 1.0f / OversamplingUp;
        float s = state;
        int d = 0;
        for (int i = 0; i < source.Length; i++)
        {
            float increment = (source[i] - s) * down;
            for (int j = 0; j < OversamplingUp; j++)
            {
                destination[d++] = s;
                s += increment;
            }
        }

        state = s;
    }

    /// <summary>Renders one block: <paramref name="frequency"/> is the MIDI pitch here (not a frequency, as in the module).</summary>
    public void Process(ElementsPatch patch, float frequency, float strength, bool gateIn, bool retrigger, ReadOnlySpan<float> blowIn,
        ReadOnlySpan<float> strikeIn, Span<float> raw, Span<float> center, Span<float> sides)
    {
        int size = raw.Length;
        GateFlags flags = GetGateFlags(gateIn, retrigger);

        // Compute the envelope.
        ConfigureEnvelope(patch);
        float level = envelope.Process(flags);
        level += strength >= 0.5f ? (2.0f * strength) - 1.0f : 0.0f;
        float levelIncrement = (level - levelState) / size;
        damping += 0.1f * (patch.ResonatorDamping - damping);
        float filterEnvAmount = damping <= 0.9f ? 1.1f * damping : 0.99f;
        float vcaEnvAmount = 1.0f + (damping * damping * damping * damping * 0.5f);

        // Configure the filter.
        float cutoffMidi = 12.0f;
        cutoffMidi += patch.ResonatorBrightness * 140.0f;
        cutoffMidi += filterEnvAmount * level * 120.0f;
        cutoffMidi += 0.5f * (frequency - 64.0f);
        float cutoff = MidiToFrequency(cutoffMidi);
        float qBump = patch.ResonatorGeometry - 0.6f;
        float q = 1.72f - (qBump * qBump * 2.0f);
        float cutoff2 = cutoff * (1.0f + patch.ResonatorModulationOffset);
        filter[0].SetFQ(FrequencyApproximation.Fast, cutoff, q);
        filter[1].SetFQ(FrequencyApproximation.Fast, cutoff2, q * 1.25f);

        // Process each oscillator.
        center.Clear();
        sides.Clear();
        raw.Clear();
        feedback += 0.01f * (patch.ExciterBowTimbre - feedback);
        frequency += OversamplingDownMidi;
        Span<float> fm = externalFmOversampled.AsSpan(0, size * OversamplingUp);
        Span<float> over = oscOversampled.AsSpan(0, size * OversamplingUp);
        Span<float> o = osc.AsSpan(0, size);
        for (int i = 0; i < Oscillators; i++)
        {
            Upsample(ref externalFmState[i], i == 0 ? blowIn : strikeIn, fm);
            float detune, ratio, amount, oscillatorLevel;
            if (i == 0)
            {
                detune = 0.0f;
                ratio = patch.ExciterBlowMeta;
                amount = patch.ExciterBlowTimbre;
                oscillatorLevel = patch.ExciterBlowLevel;
            }
            else
            {
                detune = StmDsp.Interpolate(ElementsTables.DetuneQuantizer, patch.ExciterBowLevel, 64.0f);
                ratio = patch.ExciterStrikeMeta;
                amount = patch.ExciterStrikeTimbre;
                oscillatorLevel = patch.ExciterStrikeLevel;
            }

            oscillator[i].Process(frequency + detune, ratio, feedback * (0.25f + (0.15f * patch.ExciterSignature)),
                (2.0f - (patch.ExciterSignature * feedback)) * amount, fm, over);
            iirDownsampler[i].Process(FilterMode.LowPass, over, over, 1);
            firDownsampler[i].Process(over, o);

            // Copy to raw buffer.
            float state = oscLevel[i];
            for (int j = 0; j < size; j++)
            {
                state += 0.01f * (oscillatorLevel - state);
                o[j] *= state;
                raw[j] += o[j];
            }

            oscLevel[i] = state;

            // Apply filter.
            filter[i].ProcessMultimode(o, o, patch.ResonatorGeometry);

            // Apply VCA.
            float l = levelState;
            for (int j = 0; j < size; j++)
            {
                float gain = l * vcaEnvAmount;
                if (gain >= 1.0f) gain = 1.0f;
                o[j] *= gain;
                l += levelIncrement;
            }

            // Spatialize.
            float f = patch.ResonatorPosition * patch.ResonatorPosition * 0.001f;
            float distance = patch.ResonatorPosition;
            spatializer[i].Rotate(f * RotationSpeed[i]);
            spatializer[i].SetDistance(distance * (2.0f - distance));
            spatializer[i].Process(o, center, sides);
        }

        levelState = level;
    }
}
