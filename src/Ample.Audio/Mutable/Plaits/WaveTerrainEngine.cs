// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// plaits/dsp/engine2/wave_terrain_engine.h, plaits/dsp/engine2/wave_terrain_engine.cc.
// A modification; not endorsed by the author.
//
// Copyright 2021 Emilie Gillet.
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
/// Wave terrain: a circular path through a 2D surface (five formulas, three wavetable banks, or a user terrain of 64 x 64 signed bytes).
/// HARMONICS: the terrain, TIMBRE: the path radius, MORPH: the path offset. AUX: the sine of the height plus the y coordinate.
/// </summary>
internal sealed class WaveTerrainEngine : Engine
{
    private const int Oversampling = 2;
    private readonly FastSineOscillator path = new();
    private readonly float[] tempBuffer = new float[PlaitsDsp.MaxBlockSize * 4];
    private float offset, terrain;
    private byte[]? userTerrain;

    /// <inheritdoc/>
    public override void Init(StmRandom random)
    {
        path.Init();
        offset = 0.0f;
        terrain = 0.0f;
        userTerrain = null;
    }

    /// <inheritdoc/>
    public override void Reset()
    {
    }

    /// <inheritdoc/>
    public override void LoadUserData(byte[]? userData) => userTerrain = userData is { Length: >= 4096 } ? userData : null;

    private static float TerrainLookup(float x, float y, byte[] t)
    {
        const int terrainSize = 64;
        const float valueScale = 1.0f / 128.0f;
        const float coordScale = (terrainSize - 2) * 0.5f;
        x = (x + 1.0f) * coordScale;
        y = (y + 1.0f) * coordScale;
        int xi = (int)x;
        float xf = x - xi;
        int yi = (int)y;
        float yf = y - yi;
        int row = yi * terrainSize;
        float a0 = (sbyte)t[row + xi], b0 = (sbyte)t[row + xi + 1];
        float xy0 = a0 + ((b0 - a0) * xf);
        row += terrainSize;
        float a1 = (sbyte)t[row + xi], b1 = (sbyte)t[row + xi + 1];
        float xy1 = a1 + ((b1 - a1) * xf);
        return (xy0 + ((xy1 - xy0) * yf)) * valueScale;
    }

    private static float InterpolateIntegratedWave(short[] table, int index, float t)
    {
        float a = table[index];
        float b = table[index + 1];
        float c = table[index + 2];
        return b - a + ((c - b - b + a) * t);
    }

    private static float TerrainLookupWt(float x, float y, int bank)
    {
        const int tableSize = 128;
        const int tableSizeFull = tableSize + 4;
        const int numWaves = 64;
        float sample = (y + 1.0f) * 0.5f * tableSize;
        float wt = (x + 1.0f) * 0.5f * (numWaves - 1);
        int waves = bank * numWaves * tableSizeFull;
        int si = (int)sample;
        float sf = sample - si;
        int wi = (int)wt;
        float wf = wt - wi;
        const float valueScale = 1.0f / 1024.0f;
        short[] table = PlaitsTables.IntegratedWaves;
        waves += wi * tableSizeFull;
        float xy0 = InterpolateIntegratedWave(table, waves + si, sf);
        waves += tableSizeFull;
        float xy1 = InterpolateIntegratedWave(table, waves + si, sf);
        return (xy0 + ((xy1 - xy0) * wf)) * valueScale;
    }

    private static float Squash(float x, float a)
    {
        x *= a;
        return x / (1.0f + MathF.Abs(x));
    }

    private float Terrain(float x, float y, int terrainIndex)
    {
        const float k = 4.0f;
        switch (terrainIndex)
        {
            case 0:
                return (Squash(PlaitsDsp.Sine(k + (x * 1.273f)), 2.0f) - PlaitsDsp.Sine(k + (y * (x + 1.571f) * 0.637f))) * 0.57f;
            case 1:
                {
                    float xy = x * y;
                    return PlaitsDsp.Sine(k + (PlaitsDsp.Sine(k + ((x + y) * 0.637f)) / (0.2f + (xy * xy)) * 0.159f));
                }

            case 2:
                {
                    float xy = x * y;
                    return PlaitsDsp.Sine(k + (PlaitsDsp.Sine(k + (2.387f * xy)) / (0.350f + (xy * xy)) * 0.159f));
                }

            case 3:
                {
                    float xy = x * y;
                    float xys = (x - 0.25f) * (y + 0.25f);
                    return PlaitsDsp.Sine(k + (xy / (2.0f + MathF.Abs(5.0f * xys)) * 6.366f));
                }

            case 4:
                return PlaitsDsp.Sine((0.159f / (0.170f + MathF.Abs(y - 0.25f))) + (0.477f / (0.350f + MathF.Abs((x + 0.5f) * (y + 1.5f)))) + k);
            case 5:
            case 6:
            case 7:
                return TerrainLookupWt(x, y, 2 - (terrainIndex - 5));
            case 8:
                return userTerrain is null ? 0.0f : TerrainLookup(x, y, userTerrain);
        }

        return 0.0f;
    }

    /// <inheritdoc/>
    public override void Render(in EngineParameters parameters, Span<float> output, Span<float> aux, ref bool alreadyEnveloped)
    {
        int size = output.Length;
        const float scale = 1.0f / Oversampling;
        Span<float> pathX = tempBuffer.AsSpan(0, Oversampling * size);
        Span<float> pathY = tempBuffer.AsSpan(Oversampling * size, Oversampling * size);
        float f0 = PlaitsDsp.NoteToFrequency(parameters.Note);
        float attenuation = MathF.Max(1.0f - (8.0f * f0), 0.0f);
        float radius = 0.1f + (0.9f * parameters.Timbre * attenuation * (2.0f - attenuation));
        path.RenderQuadrature(f0 * scale, radius, pathX, pathY);
        ParameterInterpolator offsetModulation = new(ref offset, (1.9f * parameters.Morph) - 1.0f, size);
        int numTerrains = userTerrain is not null ? 9 : 8;
        ParameterInterpolator terrainModulation = new(ref terrain, MathF.Min(parameters.Harmonics * 1.05f, 1.0f) * (numTerrains - 1.0001f), size);
        int ij = 0;
        for (int i = 0; i < size; i++)
        {
            float xOffset = offsetModulation.Next();
            float zv = terrainModulation.Next();
            int zi = (int)zv;
            float zf = zv - zi;
            float outS = 0.0f;
            float auxS = 0.0f;
            for (int j = 0; j < Oversampling; j++)
            {
                float x = (pathX[ij] * (1.0f - MathF.Abs(xOffset))) + xOffset;
                float y = pathY[ij];
                ++ij;
                float z0 = Terrain(x, y, zi);
                float z1 = Terrain(x, y, zi + 1);
                float z = z0 + ((z1 - z0) * zf);
                outS += z;
                auxS += y + z;
            }

            output[i] = scale * outS;
            aux[i] = PlaitsDsp.Sine(1.0f + (0.5f * scale * auxS));
        }
    }
}
