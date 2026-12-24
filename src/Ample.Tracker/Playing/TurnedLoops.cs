namespace Ample.Tracker.Playing;

/// <summary>Copies of the samples that the invert loop effect (EFx) of ProTracker changes, and which frames are turned round. A frame that is
/// turned twice is as before, so one bit per frame is the whole state.</summary>
internal sealed class TurnedLoops
{
    /// <summary>The copy of a sample by number; an empty list when it has none.</summary>
    internal readonly short[][] Copies;

    /// <summary>One bit per frame of each copy, 32 in a number.</summary>
    internal readonly int[][] Marks;

    /// <summary>How many numbers all marks have.</summary>
    internal readonly int Words;

    /// <summary>True when a sample was too long for the limits: the effect does nothing to it.</summary>
    internal readonly bool Limited;

    internal TurnedLoops(Score score)
    {
        int count = score.Samples.Length, words = 0;
        long bytes = 0;
        bool used = score.IsMod && Uses(score.Module), limited = false;
        Copies = new short[count][];
        Marks = new int[count][];
        for (int i = 0; i < count; i++)
        {
            Copies[i] = [];
            Marks[i] = [];
            ScoreSample sample = score.Samples[i];
            if (!used || sample.LoopEnd == 0 || sample.Stereo || sample.Source.Encoding != SampleEncoding.Pcm8) continue;
            if (bytes + sample.Length > score.Limits.MaxMutatedBytes)
            {
                limited = true;
                continue;
            }

            bytes += sample.Length;
            Copies[i] = sample.Data.ToArray();
            Marks[i] = new int[(sample.Length + 31) / 32];
            words += Marks[i].Length;
        }

        Words = words;
        Limited = limited;
    }

    private static bool Uses(TrackerModule module)
    {
        foreach (TrackerPattern pattern in module.Patterns)
        {
            foreach (TrackerCell cell in pattern.Cells)
            {
                if (cell.Effect == TrackerEffect.ModExtended && (cell.Param & 0xF0) == 0xF0 && (cell.Param & 15) != 0) return true;
            }
        }

        return false;
    }

    /// <summary>Turns one frame round.</summary>
    internal void Turn(int sample, int frame)
    {
        short[] copy = Copies[sample];
        if (frame < 0 || frame >= copy.Length) return;
        copy[frame] = (short)(-1 - copy[frame]);
        Marks[sample][frame >> 5] ^= 1 << (frame & 31);
    }

    /// <summary>Everything as in the module.</summary>
    internal void Reset()
    {
        for (int i = 0; i < Marks.Length; i++)
        {
            for (int word = 0; word < Marks[i].Length; word++)
            {
                if (Marks[i][word] != 0) Set(i, word, 0);
            }
        }
    }

    /// <summary>Gives 32 frames the marks of a saved state.</summary>
    internal void Set(int sample, int word, int marks)
    {
        int changed = Marks[sample][word] ^ marks;
        for (int bit = 0; bit < 32; bit++)
        {
            if (((changed >> bit) & 1) != 0) Turn(sample, word * 32 + bit);
        }
    }
}
