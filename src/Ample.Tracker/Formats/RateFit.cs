// After OpenMPT soundlib/S3MTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Brings the rates of samples under the most that a player takes from an S3M. Scream Tracker reads 16 bits of a rate, and other
/// players do the same with a file that names it as its maker (S3MSampleHeader::ConvertToMPT). The sound stays as it is: the rate is
/// halved until it fits, and the notes of the sample are written as many octaves higher, which gives the same periods.</summary>
internal static class RateFit
{
    /// <summary>The highest rate of a sample in an S3M.</summary>
    internal const int Most = 65535;

    private const int HighestNote = 108;

    /// <summary>How many times a rate is halved to fit.</summary>
    internal static int Octaves(int rate)
    {
        int octaves = 0;
        while (Halved(rate, octaves) > Most) octaves++;
        return octaves;
    }

    /// <summary>Halves the rates that are too high and moves the notes that play these samples.</summary>
    internal static void Run(ModuleDraft d, LossList losses)
    {
        int[] octaves = new int[d.Samples.Count];
        bool any = false;
        for (int i = 0; i < octaves.Length; i++)
        {
            int rate = d.Samples[i].C5Rate;
            octaves[i] = Octaves(rate);
            if (octaves[i] == 0) continue;
            any = true;
            int kept = Halved(rate, octaves[i]);
            d.Samples[i] = d.Samples[i] with { C5Rate = kept };
            if (d.Samples[i].Frames == 0 && d.Samples[i].Opl is null) continue;
            losses.Add("Rates of samples over 65,535 Hz, which S3M does not have: they are halved until they fit, and the notes stand as many octaves higher.",
                new TrackerPlace(Field: $"sample {i + 1}"), (long)kept << octaves[i] != rate);
        }

        if (any) Notes(d, octaves, losses);
    }

    private static int Halved(int rate, int octaves) => octaves == 0 ? rate : (rate + (1 << (octaves - 1))) >> octaves;

    // A note without a number plays the sample that the channel had last, so the patterns are walked in the order of the song.
    private static void Notes(ModuleDraft d, int[] octaves, LossList losses)
    {
        int[] playing = new int[d.Channels.Count];
        int[]?[] moved = new int[]?[d.Patterns.Count];
        foreach (ushort o in d.Orders)
        {
            if (o < moved.Length) moved[o] = Pattern(d, o, moved[o], playing, octaves, losses);
        }

        for (int p = 0; p < moved.Length; p++)
        {
            if (moved[p] is not null) continue;
            Array.Fill(playing, 0);
            moved[p] = Pattern(d, p, null, playing, octaves, losses);
        }
    }

    // Moves the notes of a pattern the first time, and looks the other times whether they are right then too. Gives how far each was moved.
    private static int[] Pattern(ModuleDraft d, int number, int[]? before, int[] playing, int[] octaves, LossList losses)
    {
        TrackerPattern p = d.Patterns[number];
        TrackerCell[] cells = [.. p.Cells];
        int[] moved = before ?? new int[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            TrackerCell c = cells[i];
            int channel = i % p.Channels;
            if (c.Instrument > 0 && c.Instrument <= octaves.Length) playing[channel] = c.Instrument;
            if (!TrackerNote.IsNote(c.Note)) continue;
            int up = playing[channel] == 0 ? 0 : octaves[playing[channel] - 1];
            TrackerPlace place = new TrackerPlace(Pattern: number, Row: i / p.Channels, Channel: channel + 1);
            if (before is not null)
            {
                if (up != moved[i]) losses.Add("Notes without a sample that play one with such a rate at one time and another one later: they are right the first time only.", place, true);
                continue;
            }

            moved[i] = up;
            if (up == 0) continue;
            int note = c.Note + up * 12;
            if (note > HighestNote) losses.Add("Notes that go above B-8 with the lower rate of their sample are left out.", place, true);
            cells[i] = note > HighestNote ? c with { Note = TrackerNote.None, Instrument = 0 } : c with { Note = (byte)note };
        }

        if (before is null) d.Patterns[number] = p with { Cells = [.. cells] };
        return moved;
    }
}
