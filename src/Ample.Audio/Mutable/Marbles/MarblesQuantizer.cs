// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// marbles/random/quantizer.h, quantizer.cc and the preset scales of marbles/settings.cc.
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

/// <summary>A scale of marbles/random/quantizer.h: the voltage of each degree within the base interval (1 V, an octave) and its weight (0 to 255).</summary>
internal sealed record MarblesScale(string Name, float[] Voltages, byte[] Weights)
{
    /// <summary>The six preset scales of marbles/settings.cc, in the order of the module (the names are the words of the block).</summary>
    public static readonly IReadOnlyList<MarblesScale> Presets =
    [
        new("major",
            [0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f],
            [255, 16, 96, 24, 128, 64, 8, 192, 16, 96, 24, 128]),
        new("minor",
            [0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f],
            [255, 16, 96, 128, 8, 64, 4, 192, 96, 16, 128, 16]),
        new("pentatonic",
            [0.0000f, 0.0833f, 0.1667f, 0.2500f, 0.3333f, 0.4167f, 0.5000f, 0.5833f, 0.6667f, 0.7500f, 0.8333f, 0.9167f],
            [255, 4, 96, 4, 4, 140, 4, 192, 4, 96, 4, 4]),
        new("pelog",
            [0.0000f, 0.1275f, 0.2625f, 0.4600f, 0.5883f, 0.7067f, 0.8817f],
            [255, 128, 32, 8, 192, 64, 16]),
        new("bhairav",
            [0.0000f, 0.0752f, 0.1699f, 0.2630f, 0.3219f, 0.4150f, 0.4918f, 0.5850f, 0.6601f, 0.7549f, 0.8479f, 0.9069f],
            [255, 128, 4, 4, 128, 64, 4, 192, 64, 4, 4, 64]),
        new("shri",
            [0.0000f, 0.0752f, 0.1699f, 0.2630f, 0.3219f, 0.4150f, 0.4918f, 0.5850f, 0.6601f, 0.7549f, 0.8479f, 0.9069f],
            [255, 4, 128, 64, 4, 128, 4, 192, 4, 64, 128, 4]),
    ];

    /// <summary>The preset of a name (major when the name is not one of them).</summary>
    public static MarblesScale Of(string name) => Presets.FirstOrDefault(s => s.Name == name) ?? Presets[0];
}

/// <summary>
/// Quantizer of marbles/random/quantizer.cc: the steps knob picks how many degrees of the scale take part (from the strongest weights down), and a
/// voltage goes to the nearest of them. Base interval 1 V. The hysteresis feedback is off, as the output channel calls it.
/// </summary>
internal sealed class MarblesQuantizer
{
    private const int NumThresholds = 7;

    private readonly float[] voltage;
    private readonly ushort[] bitmask = new ushort[NumThresholds];
    private readonly byte[] first = new byte[NumThresholds];
    private readonly byte[] last = new byte[NumThresholds];
    private readonly HysteresisQuantizer levelQuantizer = new();
    private readonly int numDegrees;
    private readonly float baseInterval = 1.0f;
    private readonly float baseIntervalReciprocal = 1.0f / 1.0f;

    /// <summary>Quantizer::Init with a scale.</summary>
    public MarblesQuantizer(MarblesScale scale)
    {
        int n = scale.Voltages.Length;
        numDegrees = n;
        voltage = [.. scale.Voltages];
        byte secondLargestThreshold = 0;
        for (int i = 0; i < n; ++i)
        {
            if (scale.Weights[i] != 255 && scale.Weights[i] >= secondLargestThreshold)
            {
                secondLargestThreshold = scale.Weights[i];
            }
        }

        byte[] thresholds = [0, 16, 32, 64, 128, 192, 255];
        if (secondLargestThreshold > 192)
        {
            thresholds[NumThresholds - 2] = secondLargestThreshold;
        }

        for (int t = 0; t < NumThresholds; ++t)
        {
            ushort mask = 0;
            byte firstDegree = 0xff, lastDegree = 0;
            for (int i = 0; i < n; ++i)
            {
                if (scale.Weights[i] >= thresholds[t])
                {
                    mask |= (ushort)(1 << i);
                    if (firstDegree == 0xff)
                    {
                        firstDegree = (byte)i;
                    }

                    lastDegree = (byte)i;
                }
            }

            bitmask[t] = mask;
            first[t] = firstDegree;
            last[t] = lastDegree;
        }

        levelQuantizer.Init();
    }

    /// <summary>Process(value, amount, false): amount below 0 leaves the voltage as it is; from 0 to 1 fewer and fewer degrees take part.</summary>
    public float Process(float value, float amount)
    {
        int level = levelQuantizer.Process(amount, NumThresholds + 1);
        float quantizedVoltage = value;
        if (level > 0)
        {
            level -= 1;
            float note = value * baseIntervalReciprocal;
            int noteIntegral = (int)note;
            float noteFractional = note - (float)noteIntegral;
            if (value < 0.0f)
            {
                noteIntegral -= 1;
                noteFractional += 1.0f;
            }

            noteFractional *= baseInterval;
            float a = voltage[last[level]] - baseInterval;
            float b = voltage[first[level]] + baseInterval;
            ushort mask = bitmask[level];
            for (int i = 0; i < numDegrees; ++i)
            {
                if ((mask & 1) != 0)
                {
                    float v = voltage[i];
                    if (noteFractional > v)
                    {
                        a = v;
                    }
                    else
                    {
                        b = v;
                        break;
                    }
                }

                mask >>= 1;
            }

            quantizedVoltage = noteFractional < (a + b) * 0.5f ? a : b;
            quantizedVoltage += (float)noteIntegral * baseInterval;
        }

        return quantizedVoltage;
    }
}
