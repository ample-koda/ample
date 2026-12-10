// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine/wavetable_engine.h, plaits/dsp/engine/wavetable_engine.cc,
// plaits/dsp/oscillator/wavetable_oscillator.h.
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

/// <summary>
/// Wavetable: four banks of 8x8 integrated waves. TIMBRE: the row, MORPH: the column, HARMONICS: the bank (the last bank holds
/// pseudo-random waves, or the user's waves); above the middle the moves between waves are quantized. AUX: the output at 5 bits.
/// </summary>
internal sealed class WavetableEngine : Engine
{
    private const int NumBanks = 4;
    private const int NumWavesPerBank = 64;
    private const int NumWaves = 192;
    private const int NumCustomWaves = 15;
    private const int TableSize = 128;
    private const float TableSizeF = TableSize;

    private readonly short[][] waveTables = new short[NumWavesPerBank * NumBanks][];
    private readonly int[] waveOffsets = new int[NumWavesPerBank * NumBanks];
    private float phase, xPreLp, yPreLp, zPreLp, xLp, yLp, zLp, previousX, previousY, previousZ, previousF0;
    private float diffLp, diffPrevious;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        phase = 0.0f;
        xLp = yLp = zLp = 0.0f;
        xPreLp = yPreLp = zPreLp = 0.0f;
        previousX = previousY = previousZ = 0.0f;
        previousF0 = PlaitsDsp.A0;
        diffLp = diffPrevious = 0.0f;
        LoadUserData(null);
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <summary>Builds the wave map: the fourth bank is a pseudo-random pick of the built-in waves, or the user's choice (the first 64 bytes
    /// pick waves; from byte 64 on, up to 15 custom waves of 132 16-bit samples follow).</summary>
    public override void LoadUserData(byte[]? userData)
    {
        short[]? custom = null;
        if (userData is not null && userData.Length > 64)
        {
            custom = new short[(userData.Length - 64) / 2];
            for (int i = 0; i < custom.Length; i++) custom[i] = (short)(userData[64 + (2 * i)] | (userData[64 + (2 * i) + 1] << 8));
        }

        for (int bank = 0; bank < NumBanks; bank++)
        {
            for (int wave = 0; wave < NumWavesPerBank; wave++)
            {
                int i = (bank * NumWavesPerBank) + wave;
                int w = i;
                if (bank == NumBanks - 1) w = userData is not null ? userData[wave] : w * 101 % NumWaves;
                short[] table = PlaitsTables.IntegratedWaves;
                if (w >= NumWaves && custom is not null)
                {
                    table = custom;
                    w = Math.Min(w - NumWaves, NumCustomWaves);
                }

                waveTables[i] = table;
                waveOffsets[i] = w * (TableSize + 4);
            }
        }
    }

    private static float Clamp(float x, float amount)
    {
        x -= 0.5f;
        x *= amount;
        x = StmDsp.Constrain(x, -0.5f, 0.5f);
        x += 0.5f;
        return x;
    }

    private float ReadWave(int x, int y, int z, int phaseIntegral, float phaseFractional)
    {
        int i = x + (y * 8) + (z * NumWavesPerBank);
        short[] table = waveTables[i];
        int o = waveOffsets[i] + phaseIntegral;
        float xm1 = table[o];
        float x0 = table[o + 1];
        float x1 = table[o + 2];
        float x2 = table[o + 3];
        float c = (x1 - xm1) * 0.5f;
        float v = x0 - x1;
        float w = c + v;
        float a = w + v + ((x2 - x0) * 0.5f);
        float bNeg = w + a;
        float f = phaseFractional;
        return ((((a * f) - bNeg) * f) + c) * f + x0;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        float f0Target = PlaitsDsp.NoteToFrequency(parameters.Note);
        StmDsp.OnePole(ref xPreLp, parameters.Timbre * 6.9999f, 0.2f);
        StmDsp.OnePole(ref yPreLp, parameters.Morph * 6.9999f, 0.2f);
        StmDsp.OnePole(ref zPreLp, parameters.Harmonics * 6.9999f, 0.05f);
        float quantization = MathF.Min(MathF.Max(zPreLp - 3.0f, 0.0f), 1.0f);
        float lpCoefficient = MathF.Min(MathF.Max(2.0f * f0Target * (4.0f - (3.0f * quantization)), 0.01f), 0.1f);
        int xi = (int)xPreLp, yi = (int)yPreLp, zi = (int)zPreLp;
        float xf = xPreLp - xi, yf = yPreLp - yi, zf = zPreLp - zi;
        xf += quantization * (Clamp(xf, 16.0f) - xf);
        yf += quantization * (Clamp(yf, 16.0f) - yf);
        zf += quantization * (Clamp(zf, 16.0f) - zf);
        ParameterInterpolator xModulation = new(ref previousX, xi + xf, size);
        ParameterInterpolator yModulation = new(ref previousY, yi + yf, size);
        ParameterInterpolator zModulation = new(ref previousZ, zi + zf, size);
        ParameterInterpolator f0Modulation = new(ref previousF0, f0Target, size);
        for (int n = 0; n < size; n++)
        {
            float f0 = f0Modulation.Next();
            float gain = 1.0f / (f0 * 131072.0f) * (0.95f - f0);
            float cutoff = MathF.Min(TableSizeF * f0, 1.0f);
            StmDsp.OnePole(ref xLp, xModulation.Next(), lpCoefficient);
            StmDsp.OnePole(ref yLp, yModulation.Next(), lpCoefficient);
            StmDsp.OnePole(ref zLp, zModulation.Next(), lpCoefficient);
            int xInt = (int)xLp, yInt = (int)yLp, zInt = (int)zLp;
            float xFrac = xLp - xInt, yFrac = yLp - yInt, zFrac = zLp - zInt;
            phase += f0;
            if (phase >= 1.0f) phase -= 1.0f;
            float p = phase * TableSizeF;
            int pInt = (int)p;
            float pFrac = p - pInt;
            int x0 = xInt, x1 = xInt + 1, y0 = yInt, y1 = yInt + 1, z0 = zInt, z1 = zInt + 1;
            if (z0 >= 4) z0 = 7 - z0;
            if (z1 >= 4) z1 = 7 - z1;
            float x0y0z0 = ReadWave(x0, y0, z0, pInt, pFrac);
            float x1y0z0 = ReadWave(x1, y0, z0, pInt, pFrac);
            float xy0z0 = x0y0z0 + ((x1y0z0 - x0y0z0) * xFrac);
            float x0y1z0 = ReadWave(x0, y1, z0, pInt, pFrac);
            float x1y1z0 = ReadWave(x1, y1, z0, pInt, pFrac);
            float xy1z0 = x0y1z0 + ((x1y1z0 - x0y1z0) * xFrac);
            float xyz0 = xy0z0 + ((xy1z0 - xy0z0) * yFrac);
            float x0y0z1 = ReadWave(x0, y0, z1, pInt, pFrac);
            float x1y0z1 = ReadWave(x1, y0, z1, pInt, pFrac);
            float xy0z1 = x0y0z1 + ((x1y0z1 - x0y0z1) * xFrac);
            float x0y1z1 = ReadWave(x0, y1, z1, pInt, pFrac);
            float x1y1z1 = ReadWave(x1, y1, z1, pInt, pFrac);
            float xy1z1 = x0y1z1 + ((x1y1z1 - x0y1z1) * xFrac);
            float xyz1 = xy0z1 + ((xy1z1 - xy0z1) * yFrac);
            float mix = xyz0 + ((xyz1 - xyz0) * zFrac);
            StmDsp.OnePole(ref diffLp, mix - diffPrevious, cutoff);
            diffPrevious = mix;
            mix = diffLp * gain;
            output[n] = mix;
            aux[n] = (int)(mix * 32.0f) / 32.0f;
        }
    }
}
