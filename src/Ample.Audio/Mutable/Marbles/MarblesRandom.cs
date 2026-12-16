// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// marbles/random/random_generator.h, random_stream.h, random_sequence.h, distributions.h.
// A modification; not endorsed by the author.
//
// Copyright 2015 Emilie Gillet.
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

namespace Ample.Audio.Mutable.Marbles;

/// <summary>
/// RandomGenerator and RandomStream of marbles/random: the linear congruential generator the module falls back on when its hardware random buffer is empty.
/// AMPLE never fills that buffer (a song must sound the same everywhere), so every word comes from the generator, seeded from the block's seed.
/// </summary>
internal sealed class MarblesRandomStream(uint seed)
{
    private uint state = seed;

    /// <summary>The next 32-bit word: state * 1664525 + 1013904223.</summary>
    public uint GetWord()
    {
        state = unchecked((state * 1664525u) + 1013904223u);
        return state;
    }

    /// <summary>The next word as a float in [0, 1): the word rounded to float, divided by 2^32.</summary>
    public float GetFloat() => (float)GetWord() / 4294967296.0f;
}

/// <summary>
/// RandomSequence of marbles/random/random_sequence.h: a stream of random values with the deja-vu loop (a buffer of 16 values that is replayed, mutated
/// or jumped through). Only the paths the marbles block uses are ported (no register mode, no replay of another channel's history).
/// </summary>
internal sealed class MarblesSequence
{
    /// <summary>The size of the deja-vu loop buffer.</summary>
    public const int DejaVuBufferSize = 16;

    private const int HistoryBufferSize = 16;
    private const float MaxUint32 = 4294967296.0f;

    private readonly MarblesRandomStream stream;
    private readonly float[] loop = new float[DejaVuBufferSize];
    private readonly float[] history = new float[HistoryBufferSize];
    private int loopWriteHead;
    private int length;
    private int step;
    private int recordHead;
    private float dejaVu;

    /// <summary>RandomSequence::Init: fills the loop with 16 values of the stream.</summary>
    public MarblesSequence(MarblesRandomStream stream)
    {
        this.stream = stream;
        for (int i = 0; i < DejaVuBufferSize; ++i)
        {
            loop[i] = stream.GetFloat();
        }

        loopWriteHead = 0;
        length = 8;
        step = 0;
        recordHead = 0;
        dejaVu = 0.0f;
    }

    /// <summary>Gets the amount of deja vu (0: new values, 0.5: the loop, 1: random jumps through the loop).</summary>
    public float DejaVu => dejaVu;

    /// <summary>Gets the length of the loop.</summary>
    public int Length => length;

    /// <summary>set_deja_vu.</summary>
    public void SetDejaVu(float value) => dejaVu = value;

    /// <summary>set_length: 1 to 16, anything else is ignored.</summary>
    public void SetLength(int value)
    {
        if (value < 1 || value > DejaVuBufferSize)
        {
            return;
        }

        length = value;
        step %= value;
    }

    /// <summary>Reset: the next value is the first of the loop.</summary>
    public void Reset() => step = length - 1;

    /// <summary>NextValue(false, 0): a new value, or one of the loop.</summary>
    public float NextValue()
    {
        float pSqrt = (2.0f * dejaVu) - 1.0f;
        float p = pSqrt * pSqrt;
        bool mutate = stream.GetFloat() < p;
        if (mutate && dejaVu <= 0.5f)
        {
            // a new value at the end of the loop
            loop[loopWriteHead] = stream.GetFloat();
            loopWriteHead = (loopWriteHead + 1) % DejaVuBufferSize;
            step = length - 1;
        }
        else if (mutate)
        {
            // deja vu above 0.5: a random jump through the loop
            step = (int)(stream.GetFloat() * (float)length);
        }
        else
        {
            step = step + 1;
            if (step >= length)
            {
                step = 0;
            }
        }

        int i = loopWriteHead + DejaVuBufferSize - length + step;
        float result = loop[i % DejaVuBufferSize];
        if (result >= 1.0f)
        {
            result -= 1.0f;
        }

        history[recordHead] = result;
        recordHead = (recordHead + 1) % HistoryBufferSize;
        return result;
    }

    /// <summary>NextVector: one value of the sequence, spread into <paramref name="destination"/> by the same generator as the stream.</summary>
    public void NextVector(Span<float> destination)
    {
        float seed = NextValue();
        uint word = (uint)(seed * MaxUint32);
        for (int i = 0; i < destination.Length; i++)
        {
            destination[i] = (float)word / MaxUint32;
            word = unchecked((word * 1664525u) + 1013904223u);
        }
    }
}

/// <summary>distributions.h of marbles/random: samples of a beta distribution from a uniform value, read from the inverse CDF tables.</summary>
internal static class MarblesDistributions
{
    private const int NumBiasValues = 5;
    private const int NumRangeValues = 9;
    private const float IcdfTableSize = 128.0f;
    private const int TableLength = 387;

    /// <summary>BetaDistributionSample: spread 0 is a narrow peak at the bias, spread 1 a wide spread; bias moves the peak.</summary>
    public static float BetaDistributionSample(float uniform, float spread, float bias)
    {
        // the tables are made for bias up to 0.5; above that the result is mirrored
        bool flipResult = bias > 0.5f;
        if (flipResult)
        {
            uniform = 1.0f - uniform;
            bias = 1.0f - bias;
        }

        bias *= ((float)NumBiasValues - 1.0f) * 2.0f;
        spread *= (float)NumRangeValues - 1.0f;
        int biasIntegral = (int)bias;
        float biasFractional = bias - (float)biasIntegral;
        int spreadIntegral = (int)spread;
        float spreadFractional = spread - (float)spreadIntegral;
        int cell = (biasIntegral * (NumRangeValues + 1)) + spreadIntegral;

        // the lowest and highest 5 % have tables of their own with more resolution
        int offset = 0;
        if (uniform <= 0.05f)
        {
            offset = (int)IcdfTableSize + 1;
            uniform *= 20.0f;
        }
        else if (uniform >= 0.95f)
        {
            offset = 2 * ((int)IcdfTableSize + 1);
            uniform = (uniform - 0.95f) * 20.0f;
        }

        float x1y1 = Read(cell, offset, uniform);
        float x2y1 = Read(cell + 1, offset, uniform);
        float x1y2 = Read(cell + NumRangeValues + 1, offset, uniform);
        float x2y2 = Read(cell + NumRangeValues + 2, offset, uniform);
        float y1 = x1y1 + ((x2y1 - x1y1) * spreadFractional);
        float y2 = x1y2 + ((x2y2 - x1y2) * spreadFractional);
        float y = y1 + ((y2 - y1) * biasFractional);
        if (flipResult)
        {
            y = 1.0f - y;
        }

        return y;
    }

    /// <summary>FastBetaDistributionSample: the beta(3, 3)-like table with a fatter tail (the jitter of the t section).</summary>
    public static float FastBetaDistributionSample(float uniform) =>
        StmDsp.Interpolate(MarblesTables.Icdf, MarblesTables.FastBetaTable * TableLength, uniform, IcdfTableSize);

    private static float Read(int cell, int offset, float uniform) =>
        StmDsp.Interpolate(MarblesTables.Icdf, (MarblesTables.Cells[cell] * TableLength) + offset, uniform, IcdfTableSize);
}
