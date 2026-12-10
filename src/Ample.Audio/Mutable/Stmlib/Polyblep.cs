// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/polyblep.h.
// A modification; not endorsed by the author.
//
// Copyright 2017 Emilie Gillet.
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

/// <summary>Polynomial approximations of the band-limited step (and of its integral), for band-limited waveforms.</summary>
internal static class Polyblep
{
    /// <summary>The correction of the sample in which the step happens, <paramref name="t"/> after it.</summary>
    public static float ThisBlepSample(float t) => 0.5f * t * t;

    /// <summary>The correction of the sample after the step.</summary>
    public static float NextBlepSample(float t)
    {
        t = 1.0f - t;
        return -0.5f * t * t;
    }

    /// <summary>The correction of the sample after a step of the slope.</summary>
    public static float NextIntegratedBlepSample(float t)
    {
        float t1 = 0.5f * t;
        float t2 = t1 * t1;
        float t4 = t2 * t2;
        return 0.1875f - t1 + (1.5f * t2) - t4;
    }

    /// <summary>The correction of the sample in which a step of the slope happens.</summary>
    public static float ThisIntegratedBlepSample(float t) => NextIntegratedBlepSample(1.0f - t);
}
