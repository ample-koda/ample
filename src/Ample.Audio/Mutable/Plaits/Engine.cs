// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/engine.h.
// A modification; not endorsed by the author.
//
// Copyright 2016 Emilie Gillet.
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

/// <summary>The trigger state an engine sees (flags).</summary>
[Flags]
internal enum TriggerState
{
    /// <summary>Low.</summary>
    Low = 0,

    /// <summary>A rising edge in this block.</summary>
    RisingEdge = 1,

    /// <summary>Nothing is patched into the trigger input.</summary>
    Unpatched = 2,

    /// <summary>High.</summary>
    High = 4,
}

/// <summary>The parameters an engine renders a block with.</summary>
internal struct EngineParameters
{
    /// <summary>The trigger state.</summary>
    public TriggerState Trigger;

    /// <summary>The pitch as a MIDI note.</summary>
    public float Note;

    /// <summary>TIMBRE, 0..1.</summary>
    public float Timbre;

    /// <summary>MORPH, 0..1.</summary>
    public float Morph;

    /// <summary>HARMONICS, 0..1.</summary>
    public float Harmonics;

    /// <summary>The accent (the LEVEL input, or 0.8).</summary>
    public float Accent;
}

/// <summary>How the voice treats the output of an engine.</summary>
internal struct PostProcessingSettings
{
    /// <summary>The gain of OUT; below 0 a limiter with that pre-gain is used.</summary>
    public float OutGain;

    /// <summary>The gain of AUX; below 0 a limiter with that pre-gain is used.</summary>
    public float AuxGain;

    /// <summary>Gets whether the engine makes its own envelope, so the voice bypasses the low pass gate.</summary>
    public bool AlreadyEnveloped;
}

/// <summary>The base of all engines. Each engine gets the random generator of its voice.</summary>
internal abstract class Engine
{
    /// <summary>The post processing settings the voice applies.</summary>
    public PostProcessingSettings PostProcessing;

    /// <summary>Sets up the engine (the source's Init, with the voice's random generator instead of the global one).</summary>
    public abstract void Init(StmRandom random);

    /// <summary>Called when the engine is selected.</summary>
    public abstract void Reset();

    /// <summary>Loads user data (the six-op patches); most engines ignore it.</summary>
    public virtual void LoadUserData(byte[]? userData)
    {
    }

    /// <summary>Renders a block into OUT and AUX.</summary>
    public abstract void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped);
}
