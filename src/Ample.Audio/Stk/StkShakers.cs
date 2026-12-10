// Ported to C# for AMPLE from the Synthesis ToolKit in C++ (STK), https://github.com/thestk/stk, commit 6aacd35:
// Shakers.h, Shakers.cpp (PhISEM, after Cook's particle models of shaken and scraped instruments).
// A modification; see THIRD-PARTY-NOTICES.md.
//
// The Synthesis ToolKit in C++ (STK)
// Copyright (c) 1995-2023 Perry R. Cook and Gary P. Scavone
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
// (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
// subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
//
// Any person wishing to distribute modifications to the Software is asked to send the modifications to the original developer so that
// they can be incorporated into the canonical version. This is, however, not a binding provision of this license.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
// MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
// ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
// THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

namespace Ample.Audio.Stk;

/// <summary>
/// Shakers: PhISEM, a statistical model of many small objects colliding in a shell. Each collision feeds noise into a few resonances.
/// The type follows the note as in the source (note number modulo 32); <see cref="TypeNote"/> gives the note of a type.
/// </summary>
internal sealed class StkShakers : IStkInstrument
{
    private const int MaxResonances = 7;
    private const double MinEnergy = 0.001;
    private const double WaterFreqSweep = 1.0001;
    private const double MaxShake = 1.0;

    // per type: sound decay, system decay, gain, objects, decay scale, vary factor, equalizer, frequencies, radii, gains, vary flags
    private static readonly Spec[] Specs = MakeSpecs();

    private readonly int sampleRate;
    private readonly StkRandom random;
    private readonly Resonance[] filters = new Resonance[MaxResonances];
    private readonly double[] baseFrequencies = new double[MaxResonances];
    private readonly double[] baseRadii = new double[MaxResonances];
    private readonly bool[] doVaryFrequency = new bool[MaxResonances];
    private readonly double[] tempFrequencies = new double[MaxResonances];
    private int nResonances;
    private double shakeEnergy, soundDecay, systemDecay, nObjects, sndLevel, baseGain, currentGain, baseDecay, baseObjects, decayScale;
    private double ratchetCount, ratchetDelta, baseRatchetDelta, varyFactor;
    private int lastRatchetValue;
    private double eqB0, eqB1, eqB2, eqX1, eqX2;
    private double last;

    public StkShakers(int sampleRate, StkRandom random, int type = 0)
    {
        this.sampleRate = sampleRate;
        this.random = random;
        Type = -1;
        SetType(type);
    }

    /// <summary>Gets the type (0 maracas ... 22 angklung).</summary>
    public int Type { get; private set; }

    public double SystemDecay => systemDecay;

    public double Objects => nObjects;

    public double CurrentGain => currentGain;

    public double Energy => shakeEnergy;

    /// <summary>The note whose number the source maps to a type (note modulo 32), in the octave of the source's own examples.</summary>
    public static int TypeNote(int type) => 64 + type;

    public void NoteOn(double frequency, double amplitude)
    {
        int noteNumber = (int)((12 * StkMath.Log(frequency / 220.0) / StkMath.Log(2.0)) + 57.01) % 32;
        if (Type != noteNumber) SetType(noteNumber);
        shakeEnergy += amplitude * MaxShake * 0.1;
        if (shakeEnergy > MaxShake) shakeEnergy = MaxShake;
        if (Type == 19 || Type == 20) ratchetCount += 1;
    }

    public void NoteOff(double amplitude)
    {
        shakeEnergy = 0.0;
        if (Type == 19 || Type == 20) ratchetCount = 0;
    }

    public void ControlChange(int number, double value)
    {
        double normalized = value * StkMath.OneOver128;
        if (number == 2 || number == 128)
        {
            if (Type == 19 || Type == 20)
            {
                if (lastRatchetValue < 0.0) ratchetCount++;
                else ratchetCount = (int)Math.Abs(value - lastRatchetValue);
                ratchetDelta = baseRatchetDelta * ratchetCount;
                lastRatchetValue = (int)value;
            }
            else
            {
                shakeEnergy += normalized * MaxShake * 0.1;
                if (shakeEnergy > MaxShake) shakeEnergy = MaxShake;
            }
        }
        else if (number == 11)
        {
            systemDecay = baseDecay + (2.0 * (normalized - 0.5) * decayScale * (1.0 - baseDecay));
        }
        else if (number == 4)
        {
            SetObjects((2.0 * normalized * baseObjects) + 1.1);
        }
        else if (number == 1)
        {
            for (int i = 0; i < nResonances; i++)
            {
                double temp = baseFrequencies[i] * StkMath.Pow(4.0, normalized - 0.5);
                SetResonance(ref filters[i], temp, baseRadii[i]);
            }
        }
        else if (number == 1071)
        {
            SetType((int)(uint)(value + 0.5));
        }
    }

    /// <summary>Sets the number of objects (control 4 is 1.1 to 2 x the type's own + 1.1) and the gain that follows it.</summary>
    public void SetObjects(double objects)
    {
        nObjects = objects;
        currentGain = StkMath.Log(nObjects) * baseGain / nObjects;
    }

    public double Tick()
    {
        int iTube = 0;
        double input = 0.0;
        if (Type == 19 || Type == 20)
        {
            if (ratchetCount <= 0) return last = 0.0;
            shakeEnergy -= ratchetDelta + (0.002 * shakeEnergy);
            if (shakeEnergy < 0.0)
            {
                shakeEnergy = 1.0;
                ratchetCount--;
            }

            if (RandomFloat(1024) < nObjects) sndLevel += shakeEnergy * shakeEnergy;
            input = sndLevel * Noise() * shakeEnergy;
        }
        else
        {
            if (shakeEnergy < MinEnergy) return last = 0.0;
            shakeEnergy *= systemDecay;
            if (Type == 21)
            {
                WaterDrop();
                input = sndLevel;
            }
            else if (RandomFloat(1024.0) < nObjects)
            {
                sndLevel += shakeEnergy;
                input = sndLevel;
                for (int i = 0; i < nResonances; i++)
                {
                    if (doVaryFrequency[i])
                    {
                        double tempRand = baseFrequencies[i] * (1.0 + (varyFactor * Noise()));
                        filters[i].A1 = -2.0 * baseRadii[i] * StkMath.Cos(StkMath.TwoPi * tempRand / sampleRate);
                    }
                }

                if (Type == 22) iTube = RandomInt(7);
            }
        }

        sndLevel *= soundDecay;
        double y = 0.0;
        for (int i = 0; i < nResonances; i++)
        {
            y += TickResonance(ref filters[i], Type != 22 || i == iTube ? input : 0.0);
        }

        // the equalizer: b0 x + b1 x[-1] + b2 x[-2]
        double eq = (eqB0 * y) + (eqB1 * eqX1) + (eqB2 * eqX2);
        eqX2 = eqX1;
        eqX1 = y;
        return last = eq;
    }

    private double TickResonance(ref Resonance f, double input)
    {
        double y = input * f.Gain * currentGain;
        y -= (f.A1 * f.Y1) + (f.A2 * f.Y2);
        f.Y2 = f.Y1;
        f.Y1 = y;
        return y;
    }

    private void SetResonance(ref Resonance f, double frequency, double radius)
    {
        f.A1 = -2.0 * radius * StkMath.Cos(StkMath.TwoPi * frequency / sampleRate);
        f.A2 = radius * radius;
    }

    // (int)((float)max * rand() / (RAND_MAX + 1.0)): the product is a float in the source
    private int RandomInt(int max)
    {
        float product = (float)max * (float)random.Next();
        return (int)(product / (StkRandom.RandMax + 1.0));
    }

    private double RandomFloat(double max) => max * random.Next() / (StkRandom.RandMax + 1.0);

    private double Noise() => (2.0 * random.Next() / (StkRandom.RandMax + 1.0)) - 1.0;

    private void WaterDrop()
    {
        if (RandomInt(32767) < nObjects)
        {
            sndLevel = shakeEnergy;
            uint j = (uint)RandomInt(3);
            if (j == 0 && filters[0].Gain == 0.0)
            {
                tempFrequencies[0] = baseFrequencies[1] * (0.75 + (0.25 * Noise()));
                filters[0].Gain = Math.Abs(Noise());
            }
            else if (j == 1 && filters[1].Gain == 0.0)
            {
                tempFrequencies[1] = baseFrequencies[1] * (1.0 + (0.25 * Noise()));
                filters[1].Gain = Math.Abs(Noise());
            }
            else if (filters[2].Gain == 0.0)
            {
                tempFrequencies[2] = baseFrequencies[1] * (1.25 + (0.25 * Noise()));
                filters[2].Gain = Math.Abs(Noise());
            }
        }

        for (int i = 0; i < 3; i++)
        {
            filters[i].Gain *= baseRadii[i];
            if (filters[i].Gain > 0.001)
            {
                tempFrequencies[i] *= WaterFreqSweep;
                filters[i].A1 = -2.0 * baseRadii[i] * StkMath.Cos(StkMath.TwoPi * tempFrequencies[i] / sampleRate);
            }
            else
            {
                filters[i].Gain = 0.0;
            }
        }
    }

    /// <summary>Shakers::setType. The resonances keep their state where the source's vectors keep their elements.</summary>
    public void SetType(int type)
    {
        if (Type == type) return;
        varyFactor = 0.0;
        Type = type;
        if (type is < 0 or > 22 || (type == 0)) Type = 0;
        Spec s = Specs[Type];
        nResonances = s.Frequencies.Length;
        for (int i = nResonances; i < MaxResonances; i++) filters[i] = default;   // the vector shrinks: these are made new when it grows
        baseObjects = s.Objects;
        for (int i = 0; i < nResonances; i++)
        {
            baseRadii[i] = s.Radii[i];
            baseFrequencies[i] = s.Frequencies[i];
            filters[i].Gain = s.Gains[i];
            doVaryFrequency[i] = s.Vary[i];
            if (Type == 21) tempFrequencies[i] = s.Frequencies[i];
        }

        if (Type is 19 or 20)
        {
            ratchetCount = 0;
            baseRatchetDelta = Type == 19 ? 0.0001 : 0.00015;
            ratchetDelta = baseRatchetDelta;
            lastRatchetValue = -1;
        }
        else
        {
            baseDecay = s.SystemDecay;
            decayScale = s.DecayScale;
            varyFactor = s.VaryFactor;
        }

        baseGain = s.Gain;
        soundDecay = s.SoundDecay;
        (eqB0, eqB1, eqB2) = s.Equalizer;
        shakeEnergy = 0.0;
        sndLevel = 0.0;
        nObjects = baseObjects;
        systemDecay = baseDecay;
        currentGain = StkMath.Log(nObjects) * baseGain / nObjects;
        for (int i = 0; i < nResonances; i++) SetResonance(ref filters[i], baseFrequencies[i], baseRadii[i]);
    }

    private struct Resonance
    {
        public double Gain, A1, A2, Y1, Y2;
    }

    private sealed record Spec(
        double SoundDecay, double SystemDecay, double Gain, double Objects, double DecayScale, double VaryFactor, (double, double, double) Equalizer,
        double[] Frequencies, double[] Radii, double[] Gains, bool[] Vary);

    private static Spec[] MakeSpecs()
    {
        static bool[] All(int n, bool v) => [.. Enumerable.Repeat(v, n)];
        (double, double, double) lowCut = (1.0, -1.0, 0.0), band = (1.0, 0.0, -1.0);
        Spec mug = new(0.97, 0.9995, 0.8, 3, 0.95, 0, band, [2123, 4518, 8856, 10753], [0.997, 0.997, 0.997, 0.997], [1.0, 0.8, 0.6, 0.4], All(4, false));
        Spec Coin(double[] f, double[] r, double[] g) =>
            mug with { Frequencies = [.. mug.Frequencies, .. f], Radii = [.. mug.Radii, .. r], Gains = [.. mug.Gains, .. g], Vary = All(7, false) };
        bool[] tambourineVary = [false, true, true];
        return
        [
            new(0.95, 0.999, 4.0, 25, 0.97, 0, lowCut, [3200], [0.96], [1.0], All(1, false)),                                     // 0 maracas
            new(0.96, 0.997, 8.0, 512, 0.97, 0, lowCut, [3000], [0.7], [1.0], All(1, false)),                                     // 1 cabasa
            new(0.96, 0.999, 4.0, 64, 0.94, 0, band, [5500], [0.6], [1.0], All(1, false)),                                        // 2 sekere
            new(0.95, 0.9985, 1.0, 32, 0.95, 0.05, band, [2300, 5600, 8100], [0.96, 0.99, 0.99], [0.1, 0.8, 1.0], tambourineVary), // 3
            new(0.97, 0.9994, 1.0, 32, 0.9, 0.03, band, [2500, 5300, 6500, 8300, 9800], [0.99, 0.99, 0.99, 0.99, 0.99],
                [1.0, 1.0, 1.0, 0.5, 0.3], All(5, true)),                                                                         // 4 sleigh bells
            new(0.9, 0.9999, 0.4, 1.2, 0.7, 0.2, (1.0, 0.0, 0.0), [2800, 0.8 * 2800.0, 1.2 * 2800.0], [0.995, 0.995, 0.995],
                [1.0, 1.0, 1.0], All(3, true)),                                                                                   // 5 bamboo
            new(0.999, 0.999, 0.5, 128, 0.97, 0, band, [4500], [0.6], [1.0], All(1, false)),                                      // 6 sandpaper
            new(0.97, 0.999, 0.5, 48, 0.95, 0, band, [370, 1025, 1424, 2149, 3596], [0.99, 0.992, 0.992, 0.992, 0.992],
                [1.0, 1.8, 1.8, 1.8, 1.8], All(5, false)),                                                                        // 7 coke can
            new(0.96, 0.998, 6.0, 2, 0.96, 0, band, [5500], [0.6], [1.0], All(1, false)),                                         // 8 sticks
            new(0.95, 0.99806, 4.0, 7, 0.96, 0, lowCut, [800], [0.95], [1.0], All(1, false)),                                     // 9 crunch
            new(0.98, 0.9965, 4.0, 23, 0.95, 0.11, band, [6460], [0.932], [1.0], All(1, true)),                                   // 10 big rocks
            new(0.98, 0.99586, 4.0, 1600, 0.95, 0.18, band, [9000], [0.843], [1.0], All(1, true)),                                // 11 little rocks
            mug,                                                                                                                   // 12 next mug
            Coin([11000, 5200, 3835], [0.999, 0.999, 0.999], [1.0, 0.8, 0.5]),                                                    // 13 penny
            Coin([5583, 9255, 9805], [0.9992, 0.9992, 0.9992], [1.0, 0.8, 0.5]),                                                  // 14 nickel
            Coin([4450, 4974, 9945], [0.9993, 0.9993, 0.9993], [1.0, 0.8, 0.5]),                                                  // 15 dime
            Coin([1708, 8863, 9045], [0.9995, 0.9995, 0.9995], [1.0, 0.8, 0.5]),                                                  // 16 quarter
            Coin([5583, 11010, 1917], [0.9995, 0.9995, 0.9995], [0.7, 0.4, 0.3]),                                                 // 17 franc
            Coin([7250, 8150, 10060], [0.9996, 0.9996, 0.9996], [1.0, 1.2, 0.7]),                                                 // 18 peso
            new(0.95, 0, 0.4, 128, 0, 0, band, [2500, 4000], [0.97, 0.97], [1.0, 1.0], All(2, false)),                            // 19 guiro
            new(0.95, 0, 0.4, 128, 0, 0, band, [3200, 8000], [0.99, 0.992], [1.0, 1.0], All(2, false)),                           // 20 wrench
            new(0.95, 0.996, 1.0, 10, 0.8, 0, (-1.0, 0.0, 1.0), [450, 600, 750], [0.9985, 0.9985, 0.9985], [1.0, 1.0, 1.0],
                All(3, false)),                                                                                                   // 21 water
            new(0.95, 0.9999, 0.5, 1.2, 0.7, 0, band, [1046.6, 1174.8, 1397.0, 1568, 1760, 2093.3, 2350], [.. Enumerable.Repeat(0.996, 7)],
                [.. Enumerable.Repeat(1.0, 7)], All(7, false)),                                                                   // 22 angklung
        ];
    }
}
