// Ported to C# for AMPLE from Mutable Instruments Elements, elements/dsp/tube.h and tube.cc
// (https://github.com/pichenettes/eurorack).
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

/// <summary>The reed and tube of the blow exciter: a delay line at the note's period with a reed table in its loop.</summary>
internal sealed class ElementsTube
{
    private const int DelaySize = 2048;
    private readonly float[] delayLine = new float[DelaySize];
    private int delayPtr;
    private float zeroState;
    private float poleState;

    public void Init()
    {
        zeroState = 0.0f;
        poleState = 0.0f;
        delayPtr = 0;
    }

    public void Process(float frequency, float envelope, float damping, float timbre, Span<float> inputOutput, float gain)
    {
        float delay = 1.0f / frequency;
        while (delay >= (float)DelaySize) delay *= 0.5f;
        int delayIntegral = (int)delay;
        float delayFractional = delay - (float)delayIntegral;
        if (envelope >= 1.0f) envelope = 1.0f;
        damping = 3.6f - (damping * 1.8f);
        float lpfCoefficient = frequency * (1.0f + (timbre * timbre * 256.0f));
        if (lpfCoefficient >= 0.995f) lpfCoefficient = 0.995f;
        int d = delayPtr;
        for (int i = 0; i < inputOutput.Length; i++)
        {
            float breath = (inputOutput[i] * damping) + 0.8f;
            float a = delayLine[(d + delayIntegral) % DelaySize];
            float b = delayLine[(d + delayIntegral + 1) % DelaySize];
            float input = a + ((b - a) * delayFractional);
            float pressureDelta = (-0.95f * ((input * envelope) + zeroState)) - breath;
            zeroState = input;
            float reed = (pressureDelta * -0.2f) + 0.8f;
            float output = (pressureDelta * reed) + breath;
            output = Math.Clamp(output, -5.0f, 5.0f);
            delayLine[d] = output * 0.5f;
            --d;
            if (d < 0) d = DelaySize - 1;
            poleState += lpfCoefficient * (output - poleState);
            inputOutput[i] += gain * envelope * poleState;
        }

        delayPtr = d;
    }
}
