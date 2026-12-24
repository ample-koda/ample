// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).

namespace Ample.Tracker.Formats;

/// <summary>Writes a MOD file of a module that was made to fit one.</summary>
internal static class ModWriter
{
    /// <summary>The file.</summary>
    internal static byte[] Write(TrackerModule m)
    {
        ByteWriter w = new ByteWriter();
        int channels = m.Channels.Length;
        bool halves = m.Profile.Name == "startrekker" && channels == 8 && m.Patterns.Length <= 64;
        TrackerSequence song = m.Sequences[0];
        w.Field(m.Title, CodePage.Latin1, 20);
        foreach (TrackerSample s in m.Samples) Head(w, s);
        w.U8(song.Orders.Length);
        w.U8(ModRules.Restart(song.Restart, channels, m.Profile.Quirks.Has(Quirk.ModOneShotLoops)));
        int[] orders = new int[128];
        int highest = 0;
        for (int i = 0; i < song.Orders.Length; i++)
        {
            orders[i] = song.Orders[i];
            highest = Math.Max(highest, orders[i]);
        }

        // The highest number among all 128 says how many patterns there are.
        if (highest < m.Patterns.Length - 1) orders[127] = m.Patterns.Length - 1;
        foreach (int order in orders) w.U8(halves ? order * 2 : order);
        w.Ascii(ModRules.Mark(m.Profile.Name, channels, m.Patterns.Length));
        Dictionary<int, int> raw = [];
        foreach (RawPeriod r in m.RawPeriods) raw[Key(r.Pattern, r.Row, r.Channel - 1)] = r.Value;
        for (int p = 0; p < m.Patterns.Length; p++)
        {
            if (halves)
            {
                Pattern(w, m.Patterns[p], p, 0, 4, raw);
                Pattern(w, m.Patterns[p], p, 4, 8, raw);
            }
            else
            {
                Pattern(w, m.Patterns[p], p, 0, channels, raw);
            }
        }

        foreach (TrackerSample s in m.Samples) w.Put(SampleCoding.Write(s.Data.Span, s.Frames, 1, false, new SampleSource(SampleStorage.Raw)));
        ExtensionWriter.Tail(w, m);
        return w.ToArray();
    }

    private static int Key(int pattern, int row, int channel) => (pattern * 64 + row) * 128 + channel;

    private static void Head(ByteWriter w, TrackerSample s)
    {
        w.Field(s.Name, CodePage.Latin1, 22);
        w.U16Be(s.Frames / 2);
        w.U8(s.Finetune & 15);
        w.U8(s.Volume);
        w.U16Be(s.Loop is null ? 0 : s.Loop.Value.Start / 2);
        w.U16Be(s.Loop is null ? 1 : (s.Loop.Value.End - s.Loop.Value.Start) / 2);
    }

    private static void Pattern(ByteWriter w, TrackerPattern p, int number, int first, int end, Dictionary<int, int> raw)
    {
        for (int row = 0; row < p.Rows; row++)
        {
            for (int c = first; c < end; c++)
            {
                RawCell cell = CellBytes.Of(TrackerFormat.Mod, p.Cells[row * p.Channels + c]);
                int key = Key(number, row, c), value = raw.GetValueOrDefault(key, cell.Note);
                w.U8(((value >> 8) & 0xEF) | (cell.Instrument & 16));
                w.U8(value & 255);
                w.U8(((cell.Instrument & 15) << 4) | cell.Command);
                w.U8(cell.Param);
            }
        }
    }
}
