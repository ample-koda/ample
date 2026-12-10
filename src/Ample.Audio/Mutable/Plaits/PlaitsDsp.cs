// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/dsp.h, plaits/dsp/engine/engine.h, plaits/dsp/oscillator/sine_oscillator.h, plaits/dsp/noise/dust.h,
// plaits/dsp/downsampler/4x_downsampler.h.
// A modification; not endorsed by the author.
//
// Copyright 2016-2021 Emilie Gillet.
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

/// <summary>The constants and small helpers of Plaits: the rate, the block size, note to frequency, the sine table lookups and dust.</summary>
internal static class PlaitsDsp
{
    /// <summary>The rate Plaits runs at.</summary>
    public const float SampleRate = 48000.0f;

    /// <summary>
    /// The rate the source tunes to: the codec of the module runs at 47872.34 Hz, so the firmware corrects for it. AMPLE runs the engine at exactly
    /// 48 kHz, so the corrected rate is 48 kHz too and a note plays at its own pitch.
    /// </summary>
    public const float CorrectedSampleRate = 48000.0f;

    /// <summary>The frequency of A0 (440 / 8 = 55 Hz) over the rate.</summary>
    public const float A0 = 440.0f / 8.0f / CorrectedSampleRate;

    /// <summary>The largest block.</summary>
    public const int MaxBlockSize = 24;

    /// <summary>The block the voice renders at a time.</summary>
    public const int BlockSize = 12;

    /// <summary>The highest oscillator frequency over the rate.</summary>
    public const float MaxFrequency = 0.25f;

    /// <summary>The lowest oscillator frequency over the rate.</summary>
    public const float MinFrequency = 0.000001f;

    /// <summary>The size of a sine period in the sine table.</summary>
    public const float SineLutSize = 512.0f;

    private const int SineLutBits = 9;

    /// <summary>A MIDI note to a frequency over the rate.</summary>
    public static float NoteToFrequency(float midiNote)
    {
        midiNote -= 9.0f;
        midiNote = StmDsp.Constrain(midiNote, -128.0f, 127.0f);
        return A0 * 0.25f * Units.SemitonesToRatio(midiNote);
    }

    /// <summary>The sine of a phase (in periods, 0 and up), wrapped.</summary>
    public static float Sine(float phase) => StmDsp.InterpolateWrap(PlaitsTables.Sine, phase, SineLutSize);

    /// <summary>The sine of a phase below 1.25, not wrapped.</summary>
    public static float SineNoWrap(float phase) => StmDsp.Interpolate(PlaitsTables.Sine, phase, SineLutSize);

    /// <summary>The sine of a 32-bit phase with a phase modulation of index up to 32 either way.</summary>
    public static float SinePM(uint phase, float pm)
    {
        const float maxUint32 = 4294967296.0f;
        const int maxIndex = 32;
        const float offset = maxIndex;
        const float scale = maxUint32 / (maxIndex * 2);
        phase = unchecked(phase + ((uint)((pm + offset) * scale) * (uint)(maxIndex * 2)));
        uint integral = phase >> (32 - SineLutBits);
        float fractional = unchecked(phase << SineLutBits) / maxUint32;
        float a = PlaitsTables.Sine[integral];
        float b = PlaitsTables.Sine[integral + 1];
        return a + ((b - a) * fractional);
    }

    /// <summary>The sine table at a 32-bit phase, no interpolation.</summary>
    public static float SineRaw(uint phase) => PlaitsTables.Sine[phase >> (32 - SineLutBits)];

    /// <summary>Randomly clocked samples: a value in 0..1 with probability <paramref name="frequency"/>, else 0.</summary>
    public static float Dust(StmRandom random, float frequency)
    {
        float invFrequency = 1.0f / frequency;
        float u = random.GetFloat();
        return u < frequency ? u * invFrequency : 0.0f;
    }

    /// <summary>A float to uint32 as the vcvt instruction of the module: saturated to 0..2^32-1 (the .NET 9 conversion does the same).</summary>
    public static uint ToUInt32(float x) => (uint)x;
}

/// <summary>
/// The 4x FIR downsampler. The head lives in the caller's state (the C++ destructor writes it back there) and the tail in a caller's local, so
/// the struct can be used with <c>using var</c> without losing anything to a copy.
/// </summary>
internal readonly ref struct Downsampler
{
    /// <summary>The oversampling factor.</summary>
    public const int Oversampling = 4;

    private readonly ref float head;
    private readonly ref float tail;

    /// <summary>Starts from a state (the head) and a cleared tail.</summary>
    public Downsampler(ref float state, ref float tail)
    {
        head = ref state;
        this.tail = ref tail;
        tail = 0.0f;
    }

    /// <summary>Adds the <paramref name="i"/>-th of four oversampled samples.</summary>
    public void Accumulate(int i, float sample)
    {
        head += sample * PlaitsTables.Downsampler4xFir[3 - (i & 3)];
        tail += sample * PlaitsTables.Downsampler4xFir[i & 3];
    }

    /// <summary>The output sample after four inputs.</summary>
    public float Read()
    {
        float value = head;
        head = tail;
        tail = 0.0f;
        return value;
    }
}
