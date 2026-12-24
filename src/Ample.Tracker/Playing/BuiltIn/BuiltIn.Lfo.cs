// After OpenMPT soundlib/plugins/LFOPlugin.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Playing;

internal sealed partial class BuiltIn
{
    /// <summary>The number of the parameter, or of the MIDI controller, that a wave moves; -1 is none.</summary>
    internal int Moves = -1;

    /// <summary>True when it moves a controller.</summary>
    internal bool ToController;

    /// <summary>The value of the wave at this tick, 0 to 1.</summary>
    internal double WaveValue;

    private void ReadLfo(byte[] data)
    {
        for (int i = 0; i < 3; i++) start[i] = Tidy(FloatAt(data, 8 + i * 4), start[i]);
        start[4] = Math.Clamp(DataWords.Int(data, 20), 0, 5) / 32.0;
        int target = DataWords.Int(data, 24);
        Moves = target >= 0 && target < 0x10000 ? target : -1;
        start[3] = data[28] != 0 ? 1 : 0;
        start[5] = data[29] != 0 ? 1 : 0;
        start[6] = data[30] != 0 ? 1 : 0;
        ToController = data[31] != 0;
        start[7] = data[32] != 0 ? 1 : 0;
    }

    private void TuneLfo()
    {
        double hertz = 0.25 * DeterministicMath.Exp2(Knobs[2] * 8) - 0.25;
        if (Knobs[3] >= 0.5)
        {
            if (hertz > 0.00045)
            {
                double log = Logs.Log2(hertz), whole = Math.Floor(log), part = log - whole;
                part = part < 0.20751874963942191 ? 0 : part < 0.5 ? 0.41503749927884382 : part < 0.79248125036057809 ? 0.58496250072115618 : 1;
                hertz = DeterministicMath.Exp2(whole + part) * 0.5;
            }
            else hertz = 0;
        }

        k[0] = hertz;
        n[0] = Math.Clamp(Whole(Knobs[4], 32), 0, 5);
    }

    private void StartLfo()
    {
        Marks[0] = salt == 0 ? 1 : salt;
        Memory[1] = NextNoise();
        Memory[2] = NextNoise();
    }

    // The next value of the noise becomes the one of now.
    private void Draw()
    {
        Memory[1] = Memory[2];
        Memory[2] = NextNoise();
    }

    private double NextNoise()
    {
        uint x = (uint)Marks[0];
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        Marks[0] = (int)x;
        return (int)x / 2147483648.0;
    }

    /// <summary>The wave at the start of a tick, which then goes on for its frames. False when it rests.</summary>
    internal bool MoveLfo(int frames, int tempo)
    {
        if (Knobs[6] >= 0.5) return false;
        double phase = Memory[0], value;
        if (phase >= 1)
        {
            if (Knobs[7] >= 0.5) phase = 1;
            else
            {
                phase -= Math.Floor(phase);
                if (n[0] >= 4) Draw();
            }
        }

        switch (n[0])
        {
            case 1:
                value = 1 - 4 * Math.Abs(phase - 0.5);
                break;
            case 2:
                value = 2 * phase - 1;
                break;
            case 3:
                value = phase < 0.5 ? -1 : 1;
                break;
            case 4:
                value = Memory[1];
                break;
            case 5:
                value = Memory[1] + (Memory[2] - Memory[1]) * phase * phase * phase * (phase * (phase * 6 - 15) + 10);
                break;
            default:
                value = DeterministicMath.Sin(phase * 2 * Math.PI);
                break;
        }

        if (Knobs[5] >= 0.5) value = -value;
        WaveValue = Math.Clamp(value * Knobs[0] + Knobs[1], 0.0, 1.0);
        double step = k[0] / rate;
        if (Knobs[3] >= 0.5) step *= tempo / 600000.0;
        Memory[0] = phase + step * frames;
        return true;
    }
}
