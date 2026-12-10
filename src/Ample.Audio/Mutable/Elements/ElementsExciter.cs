// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/exciter.h and exciter.cc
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

using System.Reflection;
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Elements;

/// <summary>The exciter models of Elements, in the order of its function table.</summary>
internal enum ExciterModel
{
    GranularSamplePlayer,
    SamplePlayer,
    Mallet,
    Plectrum,
    Particles,
    Flow,
    Noise,
}

/// <summary>The gate flags an exciter and the envelope get once per block.</summary>
[Flags]
internal enum GateFlags : byte
{
    None = 0,
    RisingEdge = 1,
    FallingEdge = 2,
    Gate = 4,
}

/// <summary>The two sample tables of elements/resources.cc (smp_sample_data and smp_noise_sample), read from ModalSamples.bin.</summary>
internal static class ElementsSamples
{
    private static readonly Lazy<(short[] Data, short[] Noise)> Tables = new(() =>
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ModalSamples.bin")!;
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        short[] all = new short[bytes.Length / 2];
        for (int i = 0; i < all.Length; i++) all[i] = (short)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8));
        return (all[..128013], all[128013..]);
    });

    /// <summary>Gets smp_sample_data: the nine strike samples one after the other (bounds in <see cref="ElementsTables.SampleBoundaries"/>).</summary>
    public static short[] Data => Tables.Value.Data;

    /// <summary>Gets smp_noise_sample: the breath noise of the blow exciter.</summary>
    public static short[] Noise => Tables.Value.Noise;
}

/// <summary>One exciter of an Elements voice (bow, blow or strike): a model, a parameter, a timbre and a low-pass filter.</summary>
internal sealed class ElementsExciter(StmRandom random)
{
    private const float SampleRate = ElementsPart.SampleRate;

    private readonly Svf lp = new();
    private ExciterModel model;
    private float parameter;
    private float timbre;
    private float dampState;
    private float particleState;
    private float particleRange;
    private float damping;
    private float signature;
    private uint phase;
    private uint delay;
    private uint plectrumDelay;

    /// <summary>Gets the damping this exciter asks of the resonator (a palm mute on release).</summary>
    public float Damping => damping;

    public void Init()
    {
        SetModel(ExciterModel.Mallet);
        SetParameter(0.0f);
        SetTimbre(0.99f);
        lp.Init();
        dampState = 0.0f;
        delay = 0;
        plectrumDelay = 0;
        particleState = 0.5f;
        particleRange = 0.0f;
        damping = 0.0f;
        signature = 0.0f;
        phase = 0;
    }

    public void SetSignature(float value) => signature = value;

    public void SetModel(ExciterModel value) => model = value;

    public void SetParameter(float value) => parameter = value;

    public void SetTimbre(float value) => timbre = value;

    public void SetMeta(float meta, ExciterModel first, ExciterModel last)
    {
        meta *= (float)(last - first + 1);
        int integral = (int)meta;
        float fractional = meta - (float)integral;
        model = (ExciterModel)((int)first + integral);
        parameter = fractional;
        if (model > ExciterModel.Noise) model = ExciterModel.Noise;
    }

    public void Process(GateFlags flags, Span<float> output)
    {
        damping = 0.0f;
        switch (model)
        {
            case ExciterModel.GranularSamplePlayer: ProcessGranularSamplePlayer(output); break;
            case ExciterModel.SamplePlayer: ProcessSamplePlayer(flags, output); break;
            case ExciterModel.Mallet: ProcessMallet(flags, output); break;
            case ExciterModel.Plectrum: ProcessPlectrum(flags, output); break;
            case ExciterModel.Particles: ProcessParticles(flags, output); break;
            case ExciterModel.Flow: ProcessFlow(flags, output); break;
            default: ProcessNoise(output); break;
        }

        // Apply filters.
        if (model != ExciterModel.GranularSamplePlayer && model != ExciterModel.SamplePlayer)
        {
            uint cutoffIndex = (uint)(timbre * 256.0f);
            if (model == ExciterModel.Noise)
            {
                uint resonanceIndex = (uint)(parameter * 256.0f);
                lp.SetGR(ElementsTables.ApproxSvfG[cutoffIndex], ElementsTables.ApproxSvfR[resonanceIndex]);
            }
            else
            {
                lp.SetGRH(ElementsTables.ApproxSvfG[cutoffIndex], 2.0f, ElementsTables.ApproxSvfH[cutoffIndex]);
            }

            lp.Process(FilterMode.LowPass, output, output);
        }
    }

    private static float PulseAmplitude(float cutoff) => ElementsTables.ApproxSvfGain[(uint)(cutoff * 256.0f)];

    private float RandomSample() => (float)random.GetWord() / 4294967296.0f;

    private void ProcessGranularSamplePlayer(Span<float> output)
    {
        const uint restartProbability = (uint)(0.01f * 4294967296.0f);
        uint restartPoint = (uint)(parameter * 32767.0f) << 17;
        uint phaseIncrement = (uint)(131072.0f * Units.SemitonesToRatio((72.0f * timbre) - 60.0f));
        short[] noise = ElementsSamples.Noise;
        int baseIndex = (int)(signature * 8192.0f);
        uint p = phase;
        for (int i = 0; i < output.Length; i++)
        {
            uint integral = p >> 17;
            float fractional = (float)(p & 0x1ffff) / 131072.0f;
            float a = noise[baseIndex + (int)integral];
            float b = noise[baseIndex + (int)integral + 1];
            output[i] = (a + ((b - a) * fractional)) / 32768.0f;
            p += phaseIncrement;
            if (random.GetWord() < restartProbability) p = restartPoint;
        }

        phase = p;
        damping = 0.0f;
    }

    private void ProcessSamplePlayer(GateFlags flags, Span<float> output)
    {
        float index = (1.0f - parameter) * 8.0f;
        int indexIntegral = (int)index;
        float indexFractional = index - (float)indexIntegral;
        if (indexIntegral == 8)
        {
            indexIntegral = 7;
            indexFractional = 1.0f;
        }

        int[] bounds = ElementsTables.SampleBoundaries;
        short[] data = ElementsSamples.Data;
        uint offset1 = (uint)bounds[indexIntegral];
        uint offset2 = (uint)bounds[indexIntegral + 1];
        uint length1 = offset2 - offset1 - 1;
        uint length2 = (uint)bounds[indexIntegral + 2] - offset2 - 1;
        uint phaseIncrement = (uint)(65536.0f * Units.SemitonesToRatio((72.0f * timbre) - 36.0f + 7.0f));

        float damp = dampState;
        uint p = phase;
        if ((flags & GateFlags.RisingEdge) != 0)
        {
            damp = 0.0f;
            p = 0;
        }

        if ((flags & GateFlags.Gate) == 0) damp = 1.0f - (0.95f * (1.0f - damp));

        for (int i = 0; i < output.Length; i++)
        {
            uint integral = p >> 16;
            float fractional = (float)(p & 0xffff) / 65536.0f;
            float sample1 = 0.0f;
            float sample2 = 0.0f;
            bool step = false;
            if (integral < length1)
            {
                float a = data[offset1 + integral];
                float b = data[offset1 + integral + 1];
                sample1 = a + ((b - a) * fractional);
                step = true;
            }

            if (integral < length2)
            {
                float a = data[offset2 + integral];
                float b = data[offset2 + integral + 1];
                sample2 = a + ((b - a) * fractional);
                step = true;
            }

            if (step) p += phaseIncrement;
            output[i] = (sample1 + ((sample2 - sample1) * indexFractional)) / 65536.0f;
        }

        phase = p;
        damping = damp * (parameter >= 0.8f ? (parameter * 5.0f) - 4.0f : 0.0f);
        dampState = damp;
    }

    private void ProcessMallet(GateFlags flags, Span<float> output)
    {
        output.Clear();
        if ((flags & GateFlags.RisingEdge) != 0)
        {
            dampState = 0.0f;
            output[0] = PulseAmplitude(timbre);
        }

        if ((flags & GateFlags.Gate) == 0) dampState = 1.0f - (0.95f * (1.0f - dampState));
        damping = dampState * (1.0f - parameter);
    }

    private void ProcessPlectrum(GateFlags flags, Span<float> output)
    {
        float amplitude = PulseAmplitude(timbre);
        float damp = dampState;
        float impulse = 0.0f;
        if ((flags & GateFlags.RisingEdge) != 0)
        {
            impulse = -amplitude * (0.05f + (signature * 0.2f));
            plectrumDelay = (uint)(4096.0f * parameter * parameter) + 64;
        }

        for (int i = 0; i < output.Length; i++)
        {
            if (plectrumDelay != 0)
            {
                --plectrumDelay;
                if (plectrumDelay == 0) impulse = amplitude;
                damp = 1.0f - (0.997f * (1.0f - damp));
            }
            else
            {
                damp = 0.9f * damp;
            }

            output[i] = impulse;
            impulse = 0.0f;
        }

        damping = damp * 0.5f;
        dampState = damp;
    }

    private void ProcessParticles(GateFlags flags, Span<float> output)
    {
        if ((flags & GateFlags.RisingEdge) != 0)
        {
            particleState = RandomSample();
            particleState = 1.0f - (0.6f * particleState * particleState);
            delay = 0;
            particleRange = 1.0f;
        }

        output.Clear();
        if ((flags & GateFlags.Gate) == 0) return;
        const uint upProbability = (uint)(0.7f * 4294967296.0f);
        const uint downProbability = (uint)(0.3f * 4294967296.0f);
        float amplitude = PulseAmplitude(timbre);
        for (int i = 0; i < output.Length; i++)
        {
            if (delay == 0)
            {
                float amount = RandomSample();
                amount = 1.05f + (0.5f * amount * amount);
                if (random.GetWord() > upProbability)
                {
                    particleState *= amount;
                    if (particleState >= particleRange + 0.25f) particleState = particleRange + 0.25f;
                }
                else if (random.GetWord() < downProbability)
                {
                    particleState /= amount;
                    if (particleState <= 0.02f) particleState = 0.02f;
                }

                delay = (uint)(particleState * 0.15f * SampleRate);
                float gain = 1.0f - particleRange;
                gain *= gain;
                output[i] = particleState * amplitude * (1.0f - gain);
                float decayFactor = 1.0f - parameter;
                particleRange *= 1.0f - (decayFactor * decayFactor * 0.5f);
            }
            else
            {
                --delay;
            }
        }
    }

    private void ProcessFlow(GateFlags flags, Span<float> output)
    {
        float scale = parameter * parameter * parameter * parameter;
        float threshold = 0.0001f + (scale * 0.125f);
        if ((flags & GateFlags.RisingEdge) != 0) particleState = 0.5f;
        for (int i = 0; i < output.Length; i++)
        {
            float sample = RandomSample();
            if (sample < threshold) particleState = -particleState;
            output[i] = particleState + ((sample - 0.5f - particleState) * scale);
        }
    }

    private void ProcessNoise(Span<float> output)
    {
        for (int i = 0; i < output.Length; i++) output[i] = RandomSample() - 0.5f;
    }
}
