// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/delay_line.h.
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

namespace Ample.Audio.Mutable.Stmlib;

/// <summary>A float delay line of a fixed maximum length, written backwards as in the source (the write pointer goes down).</summary>
internal sealed class DelayLine
{
    private readonly float[] line;
    private readonly int maxDelay;
    private int writePtr;
    private int delay;

    /// <summary>Makes a line of <paramref name="maxDelay"/> samples.</summary>
    public DelayLine(int maxDelay)
    {
        this.maxDelay = maxDelay;
        line = new float[maxDelay];
        Reset();
    }

    /// <summary>Clears the line.</summary>
    public void Init() => Reset();

    /// <summary>Clears the line, sets the delay to 1 sample.</summary>
    public void Reset()
    {
        Array.Clear(line);
        delay = 1;
        writePtr = 0;
    }

    /// <summary>Sets the delay used by <see cref="Read()"/>.</summary>
    public void SetDelay(int newDelay) => delay = newDelay;

    /// <summary>Writes one sample.</summary>
    public void Write(float sample)
    {
        line[writePtr] = sample;
        writePtr = (writePtr - 1 + maxDelay) % maxDelay;
    }

    /// <summary>An allpass section over this line.</summary>
    public float Allpass(float sample, int allpassDelay, float coefficient)
    {
        float read = line[(writePtr + allpassDelay) % maxDelay];
        float write = sample + (coefficient * read);
        Write(write);
        return (-write * coefficient) + read;
    }

    /// <summary>Writes a sample and reads at a fractional delay.</summary>
    public float WriteRead(float sample, float readDelay)
    {
        Write(sample);
        return Read(readDelay);
    }

    /// <summary>Reads at the set delay.</summary>
    public float Read() => line[(writePtr + delay) % maxDelay];

    /// <summary>Reads at a whole delay.</summary>
    public float Read(int readDelay) => line[(writePtr + readDelay) % maxDelay];

    /// <summary>Reads at a fractional delay, linearly interpolated.</summary>
    public float Read(float readDelay)
    {
        int integral = (int)readDelay;
        float fractional = readDelay - integral;
        float a = line[(writePtr + integral) % maxDelay];
        float b = line[(writePtr + integral + 1) % maxDelay];
        return a + ((b - a) * fractional);
    }

    /// <summary>Reads at a fractional delay, Hermite interpolated.</summary>
    public float ReadHermite(float readDelay)
    {
        int integral = (int)readDelay;
        float f = readDelay - integral;
        int t = writePtr + integral + maxDelay;
        float xm1 = line[(t - 1) % maxDelay];
        float x0 = line[t % maxDelay];
        float x1 = line[(t + 1) % maxDelay];
        float x2 = line[(t + 2) % maxDelay];
        float c = (x1 - xm1) * 0.5f;
        float v = x0 - x1;
        float w = c + v;
        float a = w + v + ((x2 - x0) * 0.5f);
        float bNeg = w + a;
        return ((((a * f) - bNeg) * f) + c) * f + x0;
    }
}
