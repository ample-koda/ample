// After OpenMPT soundlib/Paula.cpp and Resampler.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>The sound chip of the Amiga. It holds the last value it was given; each change starts a step without anything above the hearing
/// range, and the output is the value minus what its last steps still lack.</summary>
internal sealed class PaulaBank
{
    /// <summary>Clocks of the chip per second, a PAL Amiga.</summary>
    internal const int Clock = 3546895;

    /// <summary>The steps of one voice at once.</summary>
    internal const int Steps = 128;

    /// <summary>Clocks between two looks at the sample.</summary>
    private const int Apart = 4;

    private const double One = 4294967296.0;

    /// <summary>What a voice is in a state: its value, its steps, the first of them, the clocks it still owes, then size and age of each.</summary>
    internal const int Words = 5 + Steps * 2;

    private readonly int[] values;
    private readonly int[] counts;
    private readonly int[] firsts;
    private readonly int[] owed;      // clocks below one, out of the rate
    private readonly int[] sizes;
    private readonly int[] ages;
    private readonly int rate;
    private readonly int whole;       // looks per frame
    private readonly int rest;        // clocks per frame that are left, times the rate

    private readonly int[] plain;
    private readonly int[] light;

    internal PaulaBank(Score score)
    {
        int voices = score.Voices;
        rate = score.Rate;
        values = new int[voices];
        counts = new int[voices];
        firsts = new int[voices];
        owed = new int[voices];
        sizes = new int[voices * Steps];
        ages = new int[voices * Steps];
        whole = Clock / rate / Apart;
        rest = Clock - whole * Apart * rate;
        plain = score.Amiga == 1 ? PaulaTables.A500 : score.Amiga == 2 ? PaulaTables.A1200 : PaulaTables.Plain;
        light = score.Amiga == 1 ? PaulaTables.A500Light : score.Amiga == 2 ? PaulaTables.A1200Light : PaulaTables.Plain;
    }

    /// <summary>All voices as at the start.</summary>
    internal void Reset()
    {
        Array.Clear(values);
        Array.Clear(counts);
        Array.Clear(firsts);
        Array.Clear(owed);
    }

    /// <summary>A voice as at the start: a new note.</summary>
    internal void Clear(int voice)
    {
        values[voice] = 0;
        counts[voice] = 0;
        firsts[voice] = 0;
        owed[voice] = 0;
    }

    /// <summary>Gives the sound of a voice to another one.</summary>
    internal void Move(int from, int to)
    {
        values[to] = values[from];
        counts[to] = counts[from];
        firsts[to] = firsts[from];
        owed[to] = owed[from];
        for (int i = 0; i < Steps; i++)
        {
            sizes[to * Steps + i] = sizes[from * Steps + i];
            ages[to * Steps + i] = ages[from * Steps + i];
        }
    }

    /// <summary>A value comes to the output of the chip.</summary>
    private void Put(int voice, int value)
    {
        int change = value - values[voice];
        if (change == 0) return;
        int first = (firsts[voice] + Steps - 1) % Steps;
        firsts[voice] = first;
        if (counts[voice] < Steps) counts[voice]++;
        sizes[voice * Steps + first] = change;
        ages[voice * Steps + first] = 0;
        values[voice] = value;
    }

    /// <summary>Time goes on by some clocks; the steps that have settled are forgotten.</summary>
    private void Pass(int voice, int clocks)
    {
        int count = counts[voice], first = firsts[voice], at = voice * Steps;
        for (int i = 0; i < count; i++)
        {
            int place = at + (first + i) % Steps;
            ages[place] += clocks;
            if (ages[place] < PaulaTables.Length) continue;
            counts[voice] = i;
            return;
        }
    }

    private double Output(int voice, int[] table)
    {
        double sum = values[voice] * 131072.0;
        int count = counts[voice], first = firsts[voice], at = voice * Steps;
        for (int i = 0; i < count; i++)
        {
            int place = at + (first + i) % Steps;
            sum -= (double)table[ages[place]] * sizes[place];
        }

        return sum / 131072;
    }

    /// <summary>Reads frames of a voice through the chip. The values that the chip looks at come from the reader.</summary>
    internal void Read(VoiceReader reader, int voice, int first, int run, bool lit, double scale)
    {
        int[] table = lit ? light : plain;
        for (int i = first; i < first + run; i++)
        {
            // most looks find the value that is there already: the clocks of those are counted and passed at once
            int waited = 0;
            for (int look = 0; look < whole; look++)
            {
                int value = reader.Look(look, whole);
                if (value != values[voice])
                {
                    if (waited > 0) Pass(voice, waited);
                    waited = 0;
                    Put(voice, value);
                }

                waited += Apart;
            }

            if (waited > 0) Pass(voice, waited);

            owed[voice] += rest;
            int clocks = owed[voice] / rate;
            if (clocks > 0)
            {
                Put(voice, reader.Look(whole, whole));
                Pass(voice, clocks);
                owed[voice] -= clocks * rate;
            }

            reader.Left[i] = Output(voice, table) * scale;
            reader.StepOn();
        }
    }

    /// <summary>Whether a voice has anything to keep.</summary>
    internal bool IsUsed(int voice) => values[voice] != 0 || counts[voice] != 0 || owed[voice] != 0;

    /// <summary>Writes a voice.</summary>
    internal void Save(int voice, long[] words, int from)
    {
        words[from] = values[voice];
        words[from + 1] = counts[voice];
        words[from + 2] = firsts[voice];
        words[from + 3] = owed[voice];
        words[from + 4] = 0;
        for (int i = 0; i < Steps; i++)
        {
            int place = voice * Steps + (firsts[voice] + i) % Steps;
            words[from + 5 + i * 2] = i < counts[voice] ? sizes[place] : 0;
            words[from + 6 + i * 2] = i < counts[voice] ? ages[place] : 0;
        }
    }

    /// <summary>Reads a voice; false when the words are none.</summary>
    internal bool Load(int voice, long[] words, int from)
    {
        bool good = words[from] >= -32768 && words[from] <= 32767 && words[from + 1] >= 0 && words[from + 1] <= Steps
            && words[from + 2] >= 0 && words[from + 2] < Steps && words[from + 3] >= 0 && words[from + 3] < rate;
        for (int i = 0; i < Steps; i++)
        {
            long size = words[from + 5 + i * 2], age = words[from + 6 + i * 2];
            good = good && size >= -65535 && size <= 65535 && age >= 0 && age < PaulaTables.Length;
        }

        if (!good) return false;
        values[voice] = (int)words[from];
        counts[voice] = (int)words[from + 1];
        firsts[voice] = (int)words[from + 2];
        owed[voice] = (int)words[from + 3];
        for (int i = 0; i < Steps; i++)
        {
            int place = voice * Steps + (firsts[voice] + i) % Steps;
            sizes[place] = (int)words[from + 5 + i * 2];
            ages[place] = (int)words[from + 6 + i * 2];
        }

        return true;
    }
}
