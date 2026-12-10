// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/multistage_envelope.h and multistage_envelope.cc
// (https://github.com/pichenettes/eurorack). Only the ADSR shape is used by a voice, so only set_adsr is ported.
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

namespace Ample.Audio.Mutable.Elements;

/// <summary>The multistage envelope of Elements, stepped once per block (its times are per block of 16 samples).</summary>
internal sealed class ElementsEnvelope
{
    private const int MaxSegments = 6;
    private readonly float[] level = new float[MaxSegments];
    private readonly float[] time = new float[MaxSegments];
    private readonly int[] shape = new int[MaxSegments];   // 0 linear, 1 exponential, 2 quartic
    private int segment;
    private float startValue;
    private float value;
    private float phase;
    private int segments;
    private int sustainPoint;
    private int loopStart;
    private int loopEnd;
    private bool hardReset;

    public void Init()
    {
        SetAdsr(0, 0.25f, 0.25f, 0.5f);
        segment = segments;
        phase = 0.0f;
        startValue = 0.0f;
        value = 0.0f;
        hardReset = false;
    }

    public void SetAdsr(float attack, float decay, float sustain, float release)
    {
        segments = 3;
        sustainPoint = 2;
        level[0] = 0.0f;
        level[1] = 1.0f;
        level[2] = sustain;
        level[3] = 0.0f;
        time[0] = attack;
        time[1] = decay;
        time[2] = release;
        shape[0] = 2;
        shape[1] = 1;
        shape[2] = 1;
        loopStart = loopEnd = 0;
    }

    public float Process(GateFlags flags)
    {
        if ((flags & GateFlags.RisingEdge) != 0)
        {
            startValue = segment == segments || hardReset ? level[0] : value;
            segment = 0;
            phase = 0.0f;
        }
        else if ((flags & GateFlags.FallingEdge) != 0 && sustainPoint != 0)
        {
            startValue = value;
            segment = sustainPoint;
            phase = 0.0f;
        }
        else if (phase >= 1.0f)
        {
            startValue = level[segment + 1];
            ++segment;
            phase = 0.0f;
            if (segment == loopEnd) segment = loopStart;
        }

        bool done = segment == segments;
        bool sustained = sustainPoint != 0 && segment == sustainPoint && (flags & GateFlags.Gate) != 0;
        float phaseIncrement = 0.0f;
        if (!sustained && !done) phaseIncrement = Interpolate8(ElementsTables.EnvIncrements, time[segment]);
        float[] table = shape[segment] switch
        {
            1 => ElementsTables.EnvExpo,
            2 => ElementsTables.EnvQuartic,
            _ => ElementsTables.EnvLinear,
        };
        float t = Interpolate8(table, phase);
        phase += phaseIncrement;
        value = startValue + ((level[segment + 1] - startValue) * t);
        return value;
    }

    private static float Interpolate8(float[] table, float index)
    {
        index *= 256.0f;
        int integral = (int)index;
        float fractional = index - (float)integral;
        float a = table[integral];
        float b = table[integral + 1];
        return a + ((b - a) * fractional);
    }
}
