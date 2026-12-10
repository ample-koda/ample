// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/dsp.h, stmlib/utils/dsp.h, stmlib/stmlib.h.
// A modification; not endorsed by the author.
//
// Copyright 2012 Emilie Gillet.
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

/// <summary>
/// The DSP helpers of stmlib (dsp/dsp.h, utils/dsp.h, stmlib.h): table interpolation, the one-pole and slew macros, soft limiting and the 16-bit
/// fixed-point interpolations. Float arithmetic is single precision as in the source; a C++ cast of a float to int32 truncates toward zero, as the C# cast does.
/// </summary>
internal static class StmDsp
{
    /// <summary>Linear interpolation in a table; <paramref name="index"/> in 0..1 is scaled by <paramref name="size"/>.</summary>
    public static float Interpolate(ReadOnlySpan<float> table, float index, float size)
    {
        index *= size;
        int integral = (int)index;
        float fractional = index - integral;
        float a = table[integral];
        float b = table[integral + 1];
        return a + ((b - a) * fractional);
    }

    /// <summary>Linear interpolation in a table at an offset (the C++ pointer arithmetic <c>table + offset</c>).</summary>
    public static float Interpolate(ReadOnlySpan<float> table, int offset, float index, float size) => Interpolate(table[offset..], index, size);

    /// <summary>Hermite (4-point, 3rd order) interpolation in a table.</summary>
    public static float InterpolateHermite(ReadOnlySpan<float> table, float index, float size) => InterpolateHermite(table, 0, index, size);

    /// <summary>Hermite interpolation in a table that starts at <paramref name="offset"/> (the C++ <c>table + offset</c>; the point before it
    /// is read too).</summary>
    public static float InterpolateHermite(ReadOnlySpan<float> table, int offset, float index, float size)
    {
        index *= size;
        int i = (int)index + offset;
        float f = index - (i - offset);
        float xm1 = table[i - 1];
        float x0 = table[i];
        float x1 = table[i + 1];
        float x2 = table[i + 2];
        float c = (x1 - xm1) * 0.5f;
        float v = x0 - x1;
        float w = c + v;
        float a = w + v + ((x2 - x0) * 0.5f);
        float bNeg = w + a;
        return ((((a * f) - bNeg) * f) + c) * f + x0;
    }

    /// <summary>Linear interpolation in a table with the index wrapped to 0..1 first.</summary>
    public static float InterpolateWrap(ReadOnlySpan<float> table, float index, float size)
    {
        index -= (int)index;
        index *= size;
        int integral = (int)index;
        float fractional = index - integral;
        float a = table[integral];
        float b = table[integral + 1];
        return a + ((b - a) * fractional);
    }

    /// <summary>The smooth step 3x² - 2x³.</summary>
    public static float SmoothStep(float value) => value * value * (3.0f - (2.0f * value));

    /// <summary>The ONE_POLE macro: <c>out += coefficient * (in - out)</c>.</summary>
    public static void OnePole(ref float output, float input, float coefficient) => output += coefficient * (input - output);

    /// <summary>The SLOPE macro: a one-pole with one coefficient going up and another going down.</summary>
    public static void Slope(ref float output, float input, float positive, float negative)
    {
        float error = input - output;
        output += (error > 0 ? positive : negative) * error;
    }

    /// <summary>The SLEW macro: moves toward the input by at most <paramref name="delta"/>.</summary>
    public static void Slew(ref float output, float input, float delta)
    {
        float error = input - output;
        if (error > delta) error = delta;
        else if (error < -delta) error = -delta;
        output += error;
    }

    /// <summary>Linear crossfade from <paramref name="a"/> (fade 0) to <paramref name="b"/> (fade 1).</summary>
    public static float Crossfade(float a, float b, float fade) => a + ((b - a) * fade);

    /// <summary>The rational soft limiter x (27 + x²) / (27 + 9 x²).</summary>
    public static float SoftLimit(float x) => x * (27.0f + (x * x)) / (27.0f + (9.0f * x * x));

    /// <summary>The soft limiter, clipped to -1..1 outside -3..3.</summary>
    public static float SoftClip(float x) => x < -3.0f ? -1.0f : x > 3.0f ? 1.0f : SoftLimit(x);

    /// <summary>Saturates to a signed 16-bit value.</summary>
    public static int Clip16(int x) => x < -32768 ? -32768 : x > 32767 ? 32767 : x;

    /// <summary>Saturates to an unsigned 16-bit value.</summary>
    public static int ClipU16(int x) => x < 0 ? 0 : x > 65535 ? 65535 : x;

    /// <summary>The square root (IEEE, correctly rounded, as the vsqrt instruction).</summary>
    public static float Sqrt(float x) => MathF.Sqrt(x);

    /// <summary>A float to a 16-bit sample through the soft limiter.</summary>
    public static short SoftConvert(float x) => (short)Clip16((int)(SoftLimit(x * 0.5f) * 32768.0f));

    /// <summary>The CONSTRAIN macro for floats.</summary>
    public static float Constrain(float value, float min, float max) => value < min ? min : value > max ? max : value;

    /// <summary>The CONSTRAIN macro for ints.</summary>
    public static int Constrain(int value, int min, int max) => value < min ? min : value > max ? max : value;

    /// <summary>Interpolate824 of utils/dsp.h for a signed 16-bit table: 8 bits of index and 16 of fraction in a 32-bit phase.</summary>
    public static short Interpolate824(ReadOnlySpan<short> table, uint phase)
    {
        int a = table[(int)(phase >> 24)];
        int b = table[(int)(phase >> 24) + 1];
        return (short)(a + (((b - a) * (int)((phase >> 8) & 0xffff)) >> 16));
    }

    /// <summary>Interpolate824 for an unsigned 8-bit table, centred to signed 16 bits.</summary>
    public static short Interpolate824(ReadOnlySpan<byte> table, uint phase)
    {
        int a = table[(int)(phase >> 24)];
        int b = table[(int)(phase >> 24) + 1];
        return (short)((a << 8) + (((b - a) * (int)(phase & 0xffffff)) >> 16) - 32768);
    }

    /// <summary>Interpolate88 for a signed 16-bit table: 8 bits of index and 8 of fraction.</summary>
    public static short Interpolate88(ReadOnlySpan<short> table, ushort index)
    {
        int a = table[index >> 8];
        int b = table[(index >> 8) + 1];
        return (short)(a + (((b - a) * (index & 0xff)) >> 8));
    }

    /// <summary>Interpolate1022 for a signed 16-bit table: 10 bits of index and 16 of fraction.</summary>
    public static short Interpolate1022(ReadOnlySpan<short> table, uint phase)
    {
        int a = table[(int)(phase >> 22)];
        int b = table[(int)(phase >> 22) + 1];
        return (short)(a + (((b - a) * (int)((phase >> 6) & 0xffff)) >> 16));
    }

    /// <summary>Interpolate115 for a signed 16-bit table: 11 bits of index and 5 of fraction.</summary>
    public static short Interpolate115(ReadOnlySpan<short> table, ushort phase)
    {
        int a = table[phase >> 5];
        int b = table[(phase >> 5) + 1];
        return (short)(a + (((b - a) * (phase & 0x1f)) >> 5));
    }

    /// <summary>
    /// A table written as C double literals, each rounded to float: the bits the C++ compiler gives a <c>const float</c> table written without the f suffix.
    /// </summary>
    public static float[] ToFloats(double[] values)
    {
        float[] result = new float[values.Length];
        for (int i = 0; i < values.Length; i++) result[i] = (float)values[i];
        return result;
    }

    /// <summary>The fixed-point mix of two signed 16-bit values by a 16-bit balance.</summary>
    public static short Mix(short a, short b, ushort balance) => (short)(((a * (65535 - balance)) + (b * balance)) >> 16);
}
