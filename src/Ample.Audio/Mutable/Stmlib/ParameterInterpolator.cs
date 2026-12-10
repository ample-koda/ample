// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/dsp/parameter_interpolator.h.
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

namespace Ample.Audio.Mutable.Stmlib;

/// <summary>
/// Linear interpolation of a parameter over a block. The C++ class keeps the running value in a member and writes it back into the state in its
/// destructor; here the running value lives in the state itself (the same float operations), so nothing is lost when the struct is copied and
/// nothing needs to be written back at the end of the scope.
/// </summary>
internal readonly ref struct ParameterInterpolator
{
    private readonly ref float state;
    private readonly float increment;

    /// <summary>Starts at the state and reaches <paramref name="newValue"/> after <paramref name="size"/> steps.</summary>
    public ParameterInterpolator(ref float state, float newValue, int size)
    {
        this.state = ref state;
        increment = (newValue - state) / size;
    }

    /// <summary>Starts at the state and moves toward <paramref name="newValue"/> by the fraction <paramref name="step"/> each step.</summary>
    public ParameterInterpolator(ref float state, float newValue, float step)
    {
        this.state = ref state;
        increment = (newValue - state) * step;
    }

    /// <summary>The next value.</summary>
    public float Next()
    {
        state += increment;
        return state;
    }

    /// <summary>The value a fraction <paramref name="t"/> of a step after the current one.</summary>
    public float Subsample(float t) => state + (increment * t);

}
