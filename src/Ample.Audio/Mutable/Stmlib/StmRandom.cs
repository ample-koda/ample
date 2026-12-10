// Ported to C# for AMPLE from Mutable Instruments' stmlib (https://github.com/pichenettes/stmlib, commit e3bd7c9c):
// stmlib/utils/random.h, stmlib/utils/random.cc.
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
/// The linear congruential generator of stmlib (state * 1664525 + 1013904223). The source keeps one global state that starts at 0x21; here each
/// voice owns an instance, so a render does not depend on what else runs in the process.
/// </summary>
internal sealed class StmRandom
{
    /// <summary>The start state of the source.</summary>
    public const uint DefaultSeed = 0x21;

    /// <summary>Makes a generator with a start state.</summary>
    public StmRandom(uint seed = DefaultSeed) => State = seed;

    /// <summary>Gets the state.</summary>
    public uint State { get; private set; }

    /// <summary>Sets the state.</summary>
    public void Seed(uint seed) => State = seed;

    /// <summary>The next 32-bit word.</summary>
    public uint GetWord()
    {
        State = unchecked((State * 1664525u) + 1013904223u);
        return State;
    }

    /// <summary>The next signed 16-bit sample (the high half of the word).</summary>
    public short GetSample() => unchecked((short)(GetWord() >> 16));

    /// <summary>The next float in 0..1.</summary>
    public float GetFloat() => GetWord() / 4294967296.0f;
}
