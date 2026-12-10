// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/fx/fx_engine.h, diffuser.h and reverb.h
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

/// <summary>
/// The small effects engine of Elements: one circular buffer holding several delay lines (each a base and a length), an accumulator, and two
/// slow cosine LFOs. The memory is 16-bit (the reverb) or float (the diffuser), as in the module.
/// </summary>
internal sealed class ElementsFxEngine
{
    private readonly int mask;
    private readonly ushort[]? buffer16;
    private readonly float[]? buffer32;
    private readonly CosineOscillator lfo0 = new();
    private readonly CosineOscillator lfo1 = new();
    private int writePtr;
    private float accumulator;
    private float previousRead;
    private float lfoValue0;
    private float lfoValue1;

    public ElementsFxEngine(int size, bool sixteenBit)
    {
        mask = size - 1;
        if (sixteenBit) buffer16 = new ushort[size];
        else buffer32 = new float[size];
    }

    /// <summary>A delay line inside the buffer: its first cell and its length (the bases follow from the reserved lengths, one cell apart).</summary>
    public readonly record struct Line(int Base, int Length);

    /// <summary>Lays out delay lines of these lengths one after the other, as the Reserve templates of the C++ engine.</summary>
    public static Line[] Reserve(params int[] lengths)
    {
        Line[] lines = new Line[lengths.Length];
        int start = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            lines[i] = new Line(start, lengths[i]);
            start += lengths[i] + 1;
        }

        return lines;
    }

    public void Init()
    {
        if (buffer16 is not null) Array.Clear(buffer16);
        if (buffer32 is not null) Array.Clear(buffer32);
        writePtr = 0;
    }

    public void SetLfoFrequency(int index, float frequency)
    {
        if (index == 0) lfo0.InitApproximate(frequency * 32.0f);
        else lfo1.InitApproximate(frequency * 32.0f);
        if (index == 0) lfo0.Start();
        else lfo1.Start();
    }

    public void Start()
    {
        --writePtr;
        if (writePtr < 0) writePtr += mask + 1;
        accumulator = 0.0f;
        previousRead = 0.0f;
        if ((writePtr & 31) == 0)
        {
            lfoValue0 = lfo0.Next();
            lfoValue1 = lfo1.Next();
        }
        else
        {
            lfoValue0 = lfo0.Value;
            lfoValue1 = lfo1.Value;
        }
    }

    private float Get(int index) => buffer16 is not null ? (float)(short)buffer16[index] / 32768.0f : buffer32![index];

    private void Put(int index, float value)
    {
        if (buffer16 is not null) buffer16[index] = (ushort)StmDsp.Clip16((int)(value * 32768.0f));
        else buffer32![index] = value;
    }

    public void Load(float value) => accumulator = value;

    public void Read(float value, float scale) => accumulator += value * scale;

    public void Read(float value) => accumulator += value;

    public float Write() => accumulator;

    public float Write(float scale)
    {
        float value = accumulator;
        accumulator *= scale;
        return value;
    }

    /// <summary>Writes the accumulator into a line at an offset (-1: its tail) and scales the accumulator.</summary>
    public void Write(Line d, int offset, float scale)
    {
        int index = offset == -1 ? (writePtr + d.Base + d.Length - 1) & mask : (writePtr + d.Base + offset) & mask;
        Put(index, accumulator);
        accumulator *= scale;
    }

    public void Write(Line d, float scale) => Write(d, 0, scale);

    public void WriteAllPass(Line d, float scale)
    {
        Write(d, 0, scale);
        accumulator += previousRead;
    }

    /// <summary>Reads a line at an offset (-1: its tail) into the accumulator.</summary>
    public void Read(Line d, int offset, float scale)
    {
        int index = offset == -1 ? (writePtr + d.Base + d.Length - 1) & mask : (writePtr + d.Base + offset) & mask;
        float r = Get(index);
        previousRead = r;
        accumulator += r * scale;
    }

    public void ReadTail(Line d, float scale) => Read(d, -1, scale);

    public void Lp(ref float state, float coefficient)
    {
        state += coefficient * (accumulator - state);
        accumulator = state;
    }

    public void Interpolate(Line d, float offset, int lfo, float amplitude, float scale)
    {
        offset += amplitude * (lfo == 0 ? lfoValue0 : lfoValue1);
        int integral = (int)offset;
        float fractional = offset - (float)integral;
        float a = Get((writePtr + integral + d.Base) & mask);
        float b = Get((writePtr + integral + d.Base + 1) & mask);
        float x = a + ((b - a) * fractional);
        previousRead = x;
        accumulator += x * scale;
    }
}

/// <summary>The diffuser of the blow path: four allpasses in a 1024-cell float buffer.</summary>
internal sealed class ElementsDiffuser
{
    private static readonly ElementsFxEngine.Line[] Memory = ElementsFxEngine.Reserve(126, 180, 269, 444);
    private readonly ElementsFxEngine engine = new(1024, sixteenBit: false);

    public void Init() => engine.Init();

    public void Process(Span<float> inOut)
    {
        const float kap = 0.625f;
        ElementsFxEngine.Line ap1 = Memory[0], ap2 = Memory[1], ap3 = Memory[2], ap4 = Memory[3];
        for (int i = 0; i < inOut.Length; i++)
        {
            engine.Start();
            engine.Read(inOut[i]);
            engine.ReadTail(ap1, kap);
            engine.WriteAllPass(ap1, -kap);
            engine.ReadTail(ap2, kap);
            engine.WriteAllPass(ap2, -kap);
            engine.ReadTail(ap3, kap);
            engine.WriteAllPass(ap3, -kap);
            engine.ReadTail(ap4, kap);
            engine.WriteAllPass(ap4, -kap);
            inOut[i] = engine.Write(0.0f);
        }
    }
}

/// <summary>
/// The reverb of Elements: the Griesinger topology of the Dattorro paper (4 allpass diffusers on the input, then a loop of 2 x 2 allpasses and a delay)
/// in a 32768-cell 16-bit buffer, with LFO smearing in the first allpass and a slow chorus on the long delay.
/// </summary>
internal sealed class ElementsReverb
{
    private static readonly ElementsFxEngine.Line[] Memory = ElementsFxEngine.Reserve(150, 214, 319, 527, 2182, 2690, 4501, 2525, 2197, 6312);
    private readonly ElementsFxEngine engine = new(32768, sixteenBit: true);
    private float amount;
    private float inputGain;
    private float reverbTime;
    private float diffusion;
    private float lp;
    private float lpDecay1;
    private float lpDecay2;

    public void Init()
    {
        engine.Init();
        engine.SetLfoFrequency(0, 0.5f / 32000.0f);
        engine.SetLfoFrequency(1, 0.3f / 32000.0f);
        lp = 0.7f;
        diffusion = 0.625f;
        lpDecay1 = 0.0f;
        lpDecay2 = 0.0f;
    }

    public void SetAmount(float value) => amount = value;

    public void SetInputGain(float value) => inputGain = value;

    public void SetTime(float value) => reverbTime = value;

    public void SetDiffusion(float value) => diffusion = value;

    public void SetLp(float value) => lp = value;

    public void Process(Span<float> left, Span<float> right)
    {
        ElementsFxEngine.Line ap1 = Memory[0], ap2 = Memory[1], ap3 = Memory[2], ap4 = Memory[3];
        ElementsFxEngine.Line dap1a = Memory[4], dap1b = Memory[5], del1 = Memory[6];
        ElementsFxEngine.Line dap2a = Memory[7], dap2b = Memory[8], del2 = Memory[9];
        float kap = diffusion;
        float klp = lp;
        float krt = reverbTime;
        float lp1 = lpDecay1;
        float lp2 = lpDecay2;
        ElementsFxEngine c = engine;
        for (int i = 0; i < left.Length; i++)
        {
            c.Start();

            // Smear AP1 inside the loop.
            c.Interpolate(ap1, 10.0f, 0, 80.0f, 1.0f);
            c.Write(ap1, 100, 0.0f);
            c.Read(left[i] + right[i], inputGain);

            // Diffuse through 4 allpasses.
            c.ReadTail(ap1, kap);
            c.WriteAllPass(ap1, -kap);
            c.ReadTail(ap2, kap);
            c.WriteAllPass(ap2, -kap);
            c.ReadTail(ap3, kap);
            c.WriteAllPass(ap3, -kap);
            c.ReadTail(ap4, kap);
            c.WriteAllPass(ap4, -kap);
            float apout = c.Write();

            // Main reverb loop.
            c.Load(apout);
            c.Interpolate(del2, 6211.0f, 1, 100.0f, krt);
            c.Lp(ref lp1, klp);
            c.ReadTail(dap1a, -kap);
            c.WriteAllPass(dap1a, kap);
            c.ReadTail(dap1b, kap);
            c.WriteAllPass(dap1b, -kap);
            c.Write(del1, 2.0f);
            float wet = c.Write(0.0f);
            left[i] += (wet - left[i]) * amount;

            c.Load(apout);
            c.ReadTail(del1, krt);
            c.Lp(ref lp2, klp);
            c.ReadTail(dap2a, kap);
            c.WriteAllPass(dap2a, -kap);
            c.ReadTail(dap2b, -kap);
            c.WriteAllPass(dap2b, kap);
            c.Write(del2, 2.0f);
            wet = c.Write(0.0f);
            right[i] += (wet - right[i]) * amount;
        }

        lpDecay1 = lp1;
        lpDecay2 = lp2;
    }
}
