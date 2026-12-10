// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/fx/fx_engine.h, plaits/dsp/fx/diffuser.h.
// A modification; not endorsed by the author.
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

namespace Ample.Audio.Mutable.Plaits;

/// <summary>The sample format of the delay memory of an <see cref="FxEngine"/>.</summary>
internal enum FxFormat
{
    /// <summary>16-bit words holding 12-bit-scaled samples (x 4096).</summary>
    Bits12,

    /// <summary>16-bit samples (x 32768).</summary>
    Bits16,

    /// <summary>Floats.</summary>
    Bits32,
}

/// <summary>
/// The tiny delay-line language of the Mutable effects: one circular memory holding several delay lines, read and written through an
/// accumulator, with two slow cosine LFOs. One instance runs one context at a time (the C++ Context is folded into the engine).
/// </summary>
internal sealed class FxEngine
{
    private readonly int mask;
    private readonly FxFormat format;
    private readonly ushort[]? words;
    private readonly float[]? floats;
    private readonly CosineOscillator[] lfo = [new(), new()];
    private readonly float[] lfoValue = new float[2];
    private int writePtr;
    private float accumulator, previousRead;

    /// <summary>Makes an engine of <paramref name="size"/> samples (a power of 2).</summary>
    public FxEngine(int size, FxFormat format)
    {
        mask = size - 1;
        this.format = format;
        if (format == FxFormat.Bits32) floats = new float[size];
        else words = new ushort[size];
    }

    /// <summary>A delay line in the memory: its first index and its length.</summary>
    internal readonly record struct Line(int Base, int Length);

    /// <summary>Lays out delay lines of the given lengths one after the other (one spare sample between them, as the C++ templates do).</summary>
    public static Line[] Layout(params int[] lengths)
    {
        Line[] lines = new Line[lengths.Length];
        int b = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            lines[i] = new Line(b, lengths[i]);
            b += lengths[i] + 1;
        }

        return lines;
    }

    /// <summary>Clears the memory and the write position.</summary>
    public void Clear()
    {
        if (words is not null) Array.Clear(words);
        if (floats is not null) Array.Clear(floats);
        writePtr = 0;
    }

    /// <summary>Sets the frequency of an LFO (over the sample rate).</summary>
    public void SetLfoFrequency(int index, float frequency) => lfo[index].Init(false, frequency * 32.0f);

    /// <summary>Moves to the next sample: clears the accumulator and steps the LFOs every 32 samples.</summary>
    public void Start()
    {
        --writePtr;
        if (writePtr < 0) writePtr += mask + 1;
        accumulator = 0.0f;
        previousRead = 0.0f;
        if ((writePtr & 31) == 0)
        {
            lfoValue[0] = lfo[0].Next();
            lfoValue[1] = lfo[1].Next();
        }
        else
        {
            lfoValue[0] = lfo[0].Value;
            lfoValue[1] = lfo[1].Value;
        }
    }

    private float Get(int i) => format switch
    {
        FxFormat.Bits12 => (short)words![i] / 4096.0f,
        FxFormat.Bits16 => (short)words![i] / 32768.0f,
        _ => floats![i],
    };

    private void Set(int i, float value)
    {
        switch (format)
        {
            case FxFormat.Bits12: words![i] = (ushort)StmDsp.Clip16((int)(value * 4096.0f)); break;
            case FxFormat.Bits16: words![i] = (ushort)StmDsp.Clip16((int)(value * 32768.0f)); break;
            default: floats![i] = value; break;
        }
    }

    /// <summary>Sets the accumulator.</summary>
    public void Load(float value) => accumulator = value;

    /// <summary>Adds a value.</summary>
    public void Read(float value) => accumulator += value;

    /// <summary>Adds a scaled value.</summary>
    public void Read(float value, float scale) => accumulator += value * scale;

    /// <summary>Stores the accumulator in a variable.</summary>
    public void Write(out float value) => value = accumulator;

    /// <summary>Stores the accumulator in a variable, then scales it.</summary>
    public void Write(out float value, float scale)
    {
        value = accumulator;
        accumulator *= scale;
    }

    /// <summary>Writes the accumulator into a line at an offset (-1: the tail), then scales it.</summary>
    public void Write(Line d, int offset, float scale)
    {
        int i = offset == -1 ? (writePtr + d.Base + d.Length - 1) & mask : (writePtr + d.Base + offset) & mask;
        Set(i, accumulator);
        accumulator *= scale;
    }

    /// <summary>Writes the accumulator at the start of a line, then scales it.</summary>
    public void Write(Line d, float scale) => Write(d, 0, scale);

    /// <summary>Writes, scales and adds the last value read (the all-pass step).</summary>
    public void WriteAllPass(Line d, int offset, float scale)
    {
        Write(d, offset, scale);
        accumulator += previousRead;
    }

    /// <summary>Writes at the start of a line, scales and adds the last value read.</summary>
    public void WriteAllPass(Line d, float scale) => WriteAllPass(d, 0, scale);

    /// <summary>Adds a scaled sample of a line at an offset (-1: the tail).</summary>
    public void Read(Line d, int offset, float scale)
    {
        int i = offset == -1 ? (writePtr + d.Base + d.Length - 1) & mask : (writePtr + d.Base + offset) & mask;
        float r = Get(i);
        previousRead = r;
        accumulator += r * scale;
    }

    /// <summary>Adds a scaled sample from the start of a line.</summary>
    public void Read(Line d, float scale) => Read(d, 0, scale);

    /// <summary>Adds a scaled sample from the tail of a line.</summary>
    public void ReadTail(Line d, float scale) => Read(d, -1, scale);

    /// <summary>A one-pole low pass on the accumulator.</summary>
    public void Lp(ref float state, float coefficient)
    {
        state += coefficient * (accumulator - state);
        accumulator = state;
    }

    /// <summary>A one-pole high pass on the accumulator.</summary>
    public void Hp(ref float state, float coefficient)
    {
        state += coefficient * (accumulator - state);
        accumulator -= state;
    }

    /// <summary>Adds a scaled sample of a line read at a fractional offset.</summary>
    public void Interpolate(Line d, float offset, float scale)
    {
        int oi = (int)offset;
        float of = offset - oi;
        float a = Get((writePtr + oi + d.Base) & mask);
        float b = Get((writePtr + oi + d.Base + 1) & mask);
        float x = a + ((b - a) * of);
        previousRead = x;
        accumulator += x * scale;
    }

    /// <summary>Adds a scaled sample of a line read at a fractional offset moved by an LFO.</summary>
    public void Interpolate(Line d, float offset, int lfoIndex, float amplitude, float scale) =>
        Interpolate(d, offset + (amplitude * lfoValue[lfoIndex]), scale);
}

/// <summary>A diffuser: four all-passes and a modulated feedback delay, as used by the particle engine.</summary>
internal sealed class Diffuser
{
    private static readonly FxEngine.Line[] Lines = FxEngine.Layout(126, 180, 269, 444, 1653, 2010, 3411);
    private readonly FxEngine engine = new(8192, FxFormat.Bits12);
    private float lpDecay;

    /// <summary>Sets the LFO.</summary>
    public void Init()
    {
        engine.SetLfoFrequency(0, 0.3f / 48000.0f);
        lpDecay = 0.0f;
    }

    /// <summary>Clears the memory.</summary>
    public void Reset() => engine.Clear();

    /// <summary>Diffuses a buffer in place: <paramref name="amount"/> of wet, <paramref name="rt"/> the feedback.</summary>
    public void Process(float amount, float rt, Span<float> inOut)
    {
        FxEngine.Line ap1 = Lines[0], ap2 = Lines[1], ap3 = Lines[2], ap4 = Lines[3], dapa = Lines[4], dapb = Lines[5], del = Lines[6];
        const float kap = 0.625f;
        const float klp = 0.75f;
        float lp = lpDecay;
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
            engine.Interpolate(ap4, 400.0f, 0, 43.0f, kap);
            engine.WriteAllPass(ap4, -kap);
            engine.Interpolate(del, 3070.0f, 0, 340.0f, rt);
            engine.Lp(ref lp, klp);
            engine.ReadTail(dapa, -kap);
            engine.WriteAllPass(dapa, kap);
            engine.ReadTail(dapb, kap);
            engine.WriteAllPass(dapb, -kap);
            engine.Write(del, 2.0f);
            engine.Write(out float wet, 0.0f);
            inOut[i] += amount * (wet - inOut[i]);
        }

        lpDecay = lp;
    }
}
