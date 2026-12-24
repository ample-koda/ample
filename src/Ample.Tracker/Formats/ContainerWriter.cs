// After OpenMPT soundlib/pattern.cpp, ModSequence.cpp, tuning.cpp and common/serialization_utils.cpp
// (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Collects the parts of one container of the kind 228 and puts them in bytes: the head, the parts, and behind them the map
/// that says what each is called and where it stands.</summary>
internal sealed class BoxWriter
{
    private readonly ByteWriter data = new ByteWriter();
    private readonly ByteWriter map = new ByteWriter();
    private readonly string name;
    private readonly long version;
    private readonly int length;
    private readonly List<string> ids = [];
    private readonly List<int> starts = [];

    /// <summary>A container.</summary>
    /// <param name="name">What it is called.</param>
    /// <param name="version">The version of what is in it.</param>
    /// <param name="length">How many bytes the name of every part has; 0 when that differs.</param>
    internal BoxWriter(string name, long version, int length)
    {
        this.name = name;
        this.version = version;
        this.length = length;
    }

    /// <summary>The bytes of a number that takes what it needs: 1, 2, 4 or 8, and at least 2 to the power of a number.</summary>
    internal static void Number64(ByteWriter w, long v, int least)
    {
        int code = Math.Max(least, v < 64 ? 0 : v < 1 << 14 ? 1 : v < 1 << 30 ? 2 : 3);
        long rest = v * 4 + code;
        for (int i = 0; i < 1 << code; i++)
        {
            w.U8((int)(rest % 256));
            rest /= 256;
        }
    }

    // A number of 1 or 2 bytes.
    private static void Number16(ByteWriter w, int v)
    {
        if (v < 128) w.U8(v * 2);
        else w.U16(v * 2 + 1);
    }

    /// <summary>Adds a part.</summary>
    /// <param name="id">Its name, one character per byte.</param>
    /// <param name="bytes">Its data.</param>
    internal void Add(string id, byte[] bytes)
    {
        ids.Add(id);
        starts.Add(data.Length);
        data.Put(bytes);
    }

    /// <summary>Adds a whole number of 1, 2 or 4 bytes.</summary>
    internal void Whole(string id, long value, int size)
    {
        ByteWriter w = new ByteWriter();
        if (size == 1) w.U8((int)value);
        else if (size == 2) w.U16((int)value);
        else w.U32(value);
        Add(id, w.ToArray());
    }

    /// <summary>Adds a text with its length in front.</summary>
    internal void Text(string id, string text)
    {
        ByteWriter w = new ByteWriter();
        byte[] bytes = TextCodec.Utf8Bytes(text);
        Number64(w, bytes.Length, 0);
        w.Put(bytes);
        Add(id, w.ToArray());
    }

    /// <summary>The container.</summary>
    internal byte[] ToArray()
    {
        ByteWriter w = new ByteWriter();
        w.Ascii("228");
        w.U8(name.Length);
        w.Ascii(name);
        w.U8((length == 0 ? 3 : length) | 4 | 8 | 16);
        w.U8(2 * 4);
        w.U8(0);
        w.U8(length == 0 ? 1 : 0);
        Number64(w, version, 0);
        if (length == 0) w.U8(1);
        Number64(w, ids.Count, 1);
        int start = w.Length + 8;
        for (int i = 0; i < ids.Count; i++)
        {
            int end = i + 1 < starts.Count ? starts[i + 1] : data.Length;
            if (length == 0) Number16(map, ids[i].Length);
            map.Ascii(ids[i]);
            Number64(map, start + starts[i], 0);
            Number64(map, end - starts[i], 0);
        }

        Number64(w, start + data.Length, 3);
        w.Put(data.ToArray());
        w.Put(map.ToArray());
        return w.ToArray();
    }
}

/// <summary>Writes the container of an MPTM file, the counterpart of <see cref="MptmContainer"/>.</summary>
internal static class ContainerWriter
{
    /// <summary>The container, and the four bytes at the end of the file that point at it.</summary>
    internal static void Write(ByteWriter w, TrackerModule m)
    {
        BoxWriter box = new BoxWriter("mptm", 1, 0);
        box.Whole("UTF8Tuning", 1, 1);
        if (m.Tunings.Length > 0) box.Add("0", Tunings(m));
        Kept(box, m, "0");
        bool tuned = false;
        foreach (TrackerInstrument i in m.Instruments) tuned |= i.Tuning is not null;
        if (tuned) box.Add("1", TuningMap(m));
        if (NeedsOrders(m.Sequences[0])) box.Add("2", Orders(m.Sequences[0], true));
        BoxWriter patterns = new BoxWriter("mptPc", 1, 0);
        bool any = false;
        for (int p = 0; p < m.Patterns.Length; p++)
        {
            if (!HasMore(m.Patterns[p])) continue;
            any = true;
            patterns.Add("" + (char)(p & 255) + (char)(p >> 8), Pattern(m.Patterns[p]));
        }

        if (any)
        {
            patterns.Whole("num", m.Patterns.Length, 2);
            box.Add("mptPc", patterns.ToArray());
        }

        int current = Current(m);
        if (m.Sequences.Length > 1 || m.Sequences[0].Name.Length > 0 || current > 0) box.Add("mptSeqC", Sequences(m, current));
        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.Container && e.Id != "0" && e.Id != "current sequence") box.Add(e.Id, e.Data.ToArray());
        }

        int at = w.Length;
        w.Put(box.ToArray());
        w.U32(at);
    }

    private static void Kept(BoxWriter box, TrackerModule m, string id)
    {
        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.Container && e.Id == id) box.Add(id, e.Data.ToArray());
        }
    }

    private static int Current(TrackerModule m)
    {
        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.Container && e.Id == "current sequence" && e.Data.Length > 0) return e.Data.Span[0];
        }

        return 0;
    }

    // ---- Orders ----

    // The head of the file has 255 orders of one byte, and a reader drops the end marks behind the last one.
    private static bool NeedsOrders(TrackerSequence s)
    {
        if (s.Orders.Length > 255 || (s.Orders.Length > 0 && s.Orders[s.Orders.Length - 1] == TrackerSequence.End)) return true;
        foreach (ushort o in s.Orders)
        {
            if (o > 253 && o < TrackerSequence.Skip) return true;
        }

        return false;
    }

    private static byte[] Orders(TrackerSequence s, bool counted)
    {
        ByteWriter w = new ByteWriter();
        if (counted) w.U16(s.Orders.Length);
        foreach (ushort o in s.Orders) w.U16(o);
        return w.ToArray();
    }

    private static byte[] Sequences(TrackerModule m, int current)
    {
        BoxWriter all = new BoxWriter("mptSeqC", 1, 1);
        all.Whole("n", m.Sequences.Length, 1);
        all.Whole("c", current, 1);
        for (int i = 0; i < m.Sequences.Length; i++)
        {
            TrackerSequence s = m.Sequences[i];
            BoxWriter one = new BoxWriter("mptSeq", 1, 0);
            one.Whole("u", 1, 1);
            one.Text("n", s.Name);
            one.Whole("l", s.Orders.Length, 2);
            one.Add("a", Orders(s, false));
            one.Whole("r", s.Restart, 2);
            one.Whole("t", s.Tempo, 4);
            one.Whole("s", s.Speed, 4);
            all.Add("" + (char)i, one.ToArray());
        }

        return all.ToArray();
    }

    // ---- Patterns ----

    private static bool HasParameters(TrackerPattern p)
    {
        foreach (TrackerCell c in p.Cells)
        {
            if (TrackerNote.IsParameter(c.Note)) return true;
        }

        return false;
    }

    private static bool HasMore(TrackerPattern p) =>
        p.Color is not null || p.RowsPerBeat != 0 || p.RowsPerMeasure != 0 || p.Swing.Length > 0 || HasParameters(p);

    private static byte[] Pattern(TrackerPattern p)
    {
        BoxWriter box = new BoxWriter("mptP", 1, 0);
        if (HasParameters(p)) box.Add("data", Cells(p));
        if (p.RowsPerBeat != 0) box.Whole("RPB.", p.RowsPerBeat, 4);
        if (p.RowsPerMeasure != 0) box.Whole("RPM.", p.RowsPerMeasure, 4);
        if (p.Color is not null)
        {
            int color = p.Color.Value;
            box.Whole("COL", (color >> 16) | (color & 0xFF00) | ((color & 255) << 16), 4);
        }

        if (p.Swing.Length > 0)
        {
            ByteWriter w = new ByteWriter();
            ExtensionWriter.Swing(w, [.. p.Swing]);
            box.Add("SWNG", w.ToArray());
        }

        return box.ToArray();
    }

    // Only the cells that an IT pattern cannot hold; the others stand in the pattern itself.
    private static byte[] Cells(TrackerPattern p)
    {
        ByteWriter w = new ByteWriter();
        for (int row = 0; row < p.Rows; row++)
        {
            for (int c = 0; c < p.Channels; c++)
            {
                TrackerCell cell = p.Cells[row * p.Channels + c];
                if (!TrackerNote.IsParameter(cell.Note)) continue;
                w.U8((c + 1) | 128);
                w.U8(0x3F);
                w.U8(cell.Note == TrackerNote.Parameter ? 0xFC : 0xFB);
                w.U8(cell.Instrument);
                w.U16Be(cell.Volume);
                w.U16Be(cell.Param);
            }

            w.U8(0);
        }

        return w.ToArray();
    }

    // ---- Tunings ----

    private static byte[] Tunings(TrackerModule m)
    {
        BoxWriter all = new BoxWriter("TC", 3, 0);
        all.Whole("UTF8", 1, 1);
        all.Text("0", "Tune specific tunings");
        all.Whole("1", 0xFFFF, 2);
        foreach (TrackerTuning t in m.Tunings) all.Add("2", Tuning(t));
        return all.ToArray();
    }

    private static byte[] Tuning(TrackerTuning t)
    {
        BoxWriter box = new BoxWriter("CTB244RTI", 4 * 16777216 + 4, 0);
        box.Whole("UTF8", 1, 1);
        box.Text("0", t.Name);
        box.Whole("1", 0xFFFF, 2);
        box.Whole("2", t.Kind == TuningKind.GroupGeometric ? 1 : t.Kind == TuningKind.Geometric ? 3 : 0, 1);
        if (t.NoteNames.Length > 0) box.Add("3", Names(t));
        if (t.FineSteps != 0) box.Whole("4", t.FineSteps, 2);
        if (t.GroupRatio != 0)
        {
            ByteWriter group = new ByteWriter();
            group.F32(t.GroupRatio);
            box.Add("RTI3", group.ToArray());
        }

        box.Whole("RTI2", t.GroupSize, 2);
        ByteWriter ratios = new ByteWriter();
        BoxWriter.Number64(ratios, t.Ratios.Length, 0);
        foreach (double r in t.Ratios) ratios.F32(r);
        box.Add("RTI0", ratios.ToArray());
        box.Whole("RTI1", t.FirstNote & 0xFFFF, 2);

        // OpenMPT refuses a tuning of groups or of equal steps that does not say how many notes it reaches
        if (t.Kind != TuningKind.General) box.Whole("RTI4", Math.Max(t.Ratios.Length, 64 - t.FirstNote), 2);
        return box.ToArray();
    }

    private static byte[] Names(TrackerTuning t)
    {
        ByteWriter w = new ByteWriter();
        BoxWriter.Number64(w, t.NoteNames.Length, 0);
        foreach (TuningName n in t.NoteNames)
        {
            byte[] text = TextCodec.Utf8Bytes(n.Name);
            w.U16(n.Index & 0xFFFF);
            w.U8(text.Length);
            w.Put(text);
        }

        return w.ToArray();
    }

    // The names of the tunings that instruments ask for, each with a number, and then the number for every instrument.
    private static byte[] TuningMap(TrackerModule m)
    {
        ByteWriter w = new ByteWriter();
        bool[] used = new bool[m.Tunings.Length + 1];
        int count = 1;
        foreach (TrackerInstrument i in m.Instruments)
        {
            int number = i.Tuning ?? 0;
            if (number == 0 || used[number]) continue;
            used[number] = true;
            count++;
        }

        w.U16(count);
        Named(w, "->MPT_ORIGINAL_IT<-", 0);
        for (int i = 0; i < m.Tunings.Length; i++)
        {
            if (used[i + 1]) Named(w, m.Tunings[i].Name, i + 1);
        }

        foreach (TrackerInstrument i in m.Instruments) w.U16(i.Tuning ?? 0);
        return w.ToArray();
    }

    private static void Named(ByteWriter w, string name, int number)
    {
        byte[] text = TextCodec.Utf8Bytes(name);
        w.U8(text.Length);
        w.Put(text);
        w.U16(number);
    }
}
