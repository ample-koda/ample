// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/cosine_oscillator.h.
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

using Ample.Audio.Engine;

namespace Ample.Audio.Mutable.Stmlib;

/// <summary>A cosine between 0 and 1 by a two-pole recursion, with an exact or an approximate coefficient.</summary>
internal sealed class CosineOscillator
{
    private float y1, y0, iirCoefficient, initialAmplitude;

    /// <summary>Gets the current value.</summary>
    public float Value => y1 + 0.5f;

    /// <summary>Sets the frequency (over the sample rate) with an exact or an approximate coefficient, and starts (Init of the C++).</summary>
    public void Init(bool exact, float frequency)
    {
        if (exact)
        {
            iirCoefficient = 2.0f * (float)EngineMath.Cos(2.0f * OnePole.PiF * frequency);
            initialAmplitude = iirCoefficient * 0.25f;
        }
        else
        {
            InitApproximate(frequency);
        }

        Start();
    }

    /// <summary>Sets the frequency (over the sample rate) with an approximate coefficient; does not start.</summary>
    public void InitApproximate(float frequency)
    {
        float sign = 16.0f;
        frequency -= 0.25f;
        if (frequency < 0.0f)
        {
            frequency = -frequency;
        }
        else
        {
            if (frequency > 0.5f) frequency -= 0.5f;
            else sign = -16.0f;
        }

        iirCoefficient = sign * frequency * (1.0f - (2.0f * frequency));
        initialAmplitude = iirCoefficient * 0.25f;
    }

    /// <summary>Gets the coefficient of the recursion, for a caller that runs several cosines side by side: it starts at a quarter of it and 0.5 (<see cref="Start"/>).</summary>
    public float Coefficient => iirCoefficient;

    /// <summary>Restarts the cosine.</summary>
    public void Start()
    {
        y1 = initialAmplitude;
        y0 = 0.5f;
    }

    /// <summary>The next value.</summary>
    public float Next()
    {
        float temp = y0;
        y0 = (iirCoefficient * y0) - y1;
        y1 = temp;
        return temp + 0.5f;
    }
}
