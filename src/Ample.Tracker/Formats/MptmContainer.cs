// After OpenMPT soundlib/Load_it.cpp, pattern.cpp, ModSequence.cpp, tuning.cpp and common/serialization_utils.cpp
// (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Playing;

namespace Ample.Tracker.Formats;

/// <summary>One part of a container.</summary>
internal sealed class BoxEntry
{
    /// <summary>Makes it.</summary>
    internal BoxEntry(string id, long at, long size)
    {
        Id = id;
        At = at;
        Size = size;
    }

    /// <summary>Its name, one character per byte.</summary>
    internal string Id { get; }

    /// <summary>Where its data is in the file.</summary>
    internal long At { get; }

    /// <summary>The bytes of its data.</summary>
    internal long Size { get; }
}

/// <summary>The container that OpenMPT calls 228: a name, a version and a map of parts. Containers stand in containers.</summary>
internal sealed class Box
{
    private const int MostEntries = 16384;
    private readonly Bytes file;
    private long at;

    private Box(Bytes file, long at)
    {
        this.file = file;
        this.at = at;
    }

    /// <summary>The version that it was written with.</summary>
    internal long Version { get; private set; }

    /// <summary>Its parts.</summary>
    internal List<BoxEntry> Entries { get; } = [];

    /// <summary>Where it ends, as far as it says.</summary>
    internal long End { get; private set; }

    /// <summary>Opens a container; null when there is none of this name.</summary>
    internal static Box? Open(Bytes b, long start, long size, string name)
    {
        long limit = Math.Min(start + size, b.Length);
        if (!b.Is(start, "228") || b.U8(start + 3) != name.Length || !b.Is(start + 4, name)) return null;
        Box box = new Box(b, start + 4 + name.Length);
        int head = b.U8(box.at++), ids = (head & 3) == 3 ? 4 : head & 3, fixedSize = 0;
        long more = box.Number32();
        int flags = 0;
        if (more >= 2 && b.U8(box.at) == 0) flags = b.U8(box.at + 1);
        box.at += more;
        if ((head & 16) != 0) box.Version = box.Number64();
        if ((flags & 1) != 0)
        {
            int form = b.U8(box.at++);
            ids = (form & 1) != 0 ? -1 : form >> 1;
        }

        if ((flags & 2) != 0) fixedSize = (int)Math.Min(box.Number32(), int.MaxValue);
        long count = box.Number64();
        bool map = ids != 0 || (head & (4 | 8 | 128)) != 0;
        long where = map ? box.Number64() : 0;
        if (count > MostEntries || !map || where <= 0 || start + where >= limit) return box;
        long next = box.at;
        box.at = start + where;
        for (int i = 0; i < count && box.at < limit; i++)
        {
            int length = ids < 0 ? box.Number16() : ids;
            string id = b.Ascii(box.at, Math.Min(length, 64));
            box.at += length;
            long from = (head & 4) != 0 ? start + box.Number64() : next, bytes = (head & 8) != 0 ? box.Number64() : fixedSize;
            if ((head & 128) != 0) box.at += box.Number16();
            next = from + bytes;
            if (from <= start || bytes < 0 || next > limit) continue;
            box.Entries.Add(new BoxEntry(id, from, bytes));
        }

        box.End = box.at;
        return box;
    }

    /// <summary>The part with a name; null when it is not there.</summary>
    internal BoxEntry? Find(string id)
    {
        foreach (BoxEntry e in Entries)
        {
            if (e.Id == id) return e;
        }

        return null;
    }

    /// <summary>A whole number in a part; the other value when it is not there.</summary>
    internal long Whole(string id, long otherwise)
    {
        BoxEntry? e = Find(id);
        if (e is null || e.Size == 0) return otherwise;
        return e.Size == 1 ? file.U8(e.At) : e.Size < 4 ? file.U16(e.At) : file.U32(e.At);
    }

    // Numbers that take as many bytes as they need.
    private int Number16()
    {
        int low = file.U8(at++);
        if ((low & 1) == 0) return low >> 1;
        return (low | (file.U8(at++) << 8)) >> 1;
    }

    private long Number32()
    {
        int low = file.U8(at++);
        long v = low >> 2, unit = 64;
        for (int i = 0; i < (low & 3); i++)
        {
            v += file.U8(at++) * unit;
            unit *= 256;
        }

        return v;
    }

    private long Number64()
    {
        int low = file.U8(at++), bytes = 1 << (low & 3);
        long v = low >> 2, unit = 64;
        for (int i = 1; i < bytes; i++)
        {
            int b = file.U8(at++);
            if (i < 7) v += b * unit;
            else if (b != 0) v = 1L << 52;
            unit *= 256;
        }

        return v;
    }

    /// <summary>A text with its length in front, as a part holds it.</summary>
    internal string Text(string id, CodePage page)
    {
        BoxEntry? e = Find(id);
        if (e is null) return "";
        at = e.At;
        long length = Number64();
        return TextCodec.Decode(at + length == e.At + e.Size ? file.Take(at, length) : file.Take(e.At, e.Size), page);
    }
}

/// <summary>What an MPTM file holds in its container: tunings, sequences, cells that IT does not have.</summary>
internal static class MptmContainer
{
    private static readonly string[] Known = ["UTF8Tuning", "0", "1", "2", "mptPc", "mptSeqC"];

    /// <summary>Reads the container that the last four bytes of the file point at.</summary>
    internal static void Read(ReadContext r, ModuleDraft d)
    {
        Bytes b = r.File;
        long at = b.U32(b.Length - 4);
        Box? box = at > 0 && at < b.Length - 4 ? Box.Open(b, at, b.Length - 4 - at, "mptm") : null;
        if (box is null)
        {
            r.Issues.Warn("AMP7044", "The part of this file that only OpenMPT writes is damaged: sequences and tunings may be missing.", new TrackerPlace(ByteOffset: at, Chunk: "228"));
            return;
        }

        CodePage page = box.Whole("UTF8Tuning", 0) != 0 ? CodePage.Utf8 : CodePage.Windows;
        BoxEntry? tunings = box.Find("0"), map = box.Find("1"), order = box.Find("2"), cells = box.Find("mptPc"), sequences = box.Find("mptSeqC");
        if (tunings is not null) Tunings(r, d, tunings, page);
        if (map is not null) TuningMap(r, d, map, page);
        if (order is not null)
        {
            int count = b.U16(order.At);
            d.Orders.Clear();
            for (int i = 0; i < count && i * 2 + 4 <= order.Size; i++) d.Orders.Add((ushort)b.U16(order.At + 2 + i * 2));
            r.FitOrders(d.Orders, d.Extras, order.At + 2, 2);
        }

        if (cells is not null) Patterns(r, d, cells);
        if (sequences is not null) Sequences(r, d, sequences);
        foreach (BoxEntry e in box.Entries)
        {
            if (Array.IndexOf(Known, e.Id) < 0) d.Keep(r, e.Id, ExtraPlace.Container, e.At, b.Take(e.At, e.Size));
        }

        r.Reach(b.Length);
    }

    private static void Tunings(ReadContext r, ModuleDraft d, BoxEntry part, CodePage page)
    {
        Bytes b = r.File;
        Box? box = Box.Open(b, part.At, part.Size, "TC");
        if (box is null)
        {
            d.Keep(r, "0", ExtraPlace.Container, part.At, b.Take(part.At, part.Size));
            return;
        }

        if (box.Whole("UTF8", 0) != 0) page = CodePage.Utf8;
        foreach (BoxEntry e in box.Entries)
        {
            if (e.Id != "2" || d.Tunings.Count >= ModelLimits.Tunings) continue;
            Box? tuning = Box.Open(b, e.At, e.Size, "CTB244RTI");
            if (tuning is not null) d.Tunings.Add(Tuning(r, tuning, page));
        }
    }

    private static TrackerTuning Tuning(ReadContext r, Box box, CodePage page)
    {
        Bytes b = r.File;
        if (box.Whole("UTF8", 0) != 0) page = CodePage.Utf8;
        long kind = box.Whole("2", 0);
        List<double> ratios = [];
        BoxEntry? table = box.Find("RTI0"), names = box.Find("3"), group = box.Find("RTI3");
        if (table is not null)
        {
            // An adaptive number of up to 8 bytes says how many; the rest is 4 bytes each.
            int head = 1 << (b.U8(table.At) & 3);
            for (long p = table.At + head; p + 4 <= table.At + table.Size && ratios.Count < 1024; p += 4) ratios.Add(Finite(r, b.F32(p), 1));
        }

        List<TuningName> words = [];
        if (names is not null)
        {
            long p = names.At + (1 << (b.U8(names.At) & 3)), end = names.At + names.Size;
            while (p + 3 <= end && words.Count < 256)
            {
                int length = b.U8(p + 2);
                words.Add(new TuningName(b.S16(p), TextCodec.Decode(b.Take(p + 3, Math.Min(length, end - p - 3)), page)));
                p += 3 + length;
            }
        }

        TuningKind type = kind == 1 ? TuningKind.GroupGeometric : kind == 3 ? TuningKind.Geometric : TuningKind.General;
        int first = (int)box.Whole("RTI1", type == TuningKind.General ? 65536 - 64 : 0);
        TrackerTuning tuning = new TrackerTuning(
            box.Text("0", page), type, first >= 32768 ? first - 65536 : first, [.. ratios], (int)box.Whole("RTI2", type == TuningKind.General ? 0 : ratios.Count),
            group is null ? 0 : Finite(r, b.F32(group.At), 2), (int)Math.Min(box.Whole("4", 0), 1000), [.. ModuleDraft.SortNames(words)]);
        return TuningRatios.Within(tuning, (int)Math.Min(box.Whole("RTI4", 0), 32767));
    }

    private static double Finite(ReadContext r, double v, double otherwise)
    {
        if (double.IsFinite(v) && v >= 0) return v;
        r.Issues.Warn("AMP7044", $"A ratio of a tuning is no number: {Foundations.Num.Shortest(otherwise)} is taken.", TrackerPlace.None);
        return otherwise;
    }

    // Names with numbers first, then one number per instrument.
    private static void TuningMap(ReadContext r, ModuleDraft d, BoxEntry part, CodePage page)
    {
        Bytes b = r.File;
        long p = part.At + 2, end = part.At + part.Size;
        int count = Math.Min(b.U16(part.At), 500);
        List<string> names = [];
        List<int> numbers = [];
        for (int i = 0; i < count && p < end; i++)
        {
            int length = b.U8(p);
            names.Add(TextCodec.Decode(b.Take(p + 1, length), page));
            numbers.Add(b.U16(p + 1 + length));
            p += 3 + length;
        }

        for (int i = 0; i < d.Instruments.Count && p + 2 <= end; i++)
        {
            int at = numbers.IndexOf(b.U16(p));
            p += 2;
            if (at < 0 || names[at] == "->MPT_ORIGINAL_IT<-") continue;
            int found = 0;
            for (int t = 0; t < d.Tunings.Count; t++)
            {
                if (d.Tunings[t].Name == names[at]) found = t + 1;
            }

            if (found > 0) d.Instruments[i] = d.Instruments[i] with { Tuning = found };
            else r.Issues.Warn("AMP7044", $"Instrument {i + 1} asks for the tuning {names[at]}, which the file does not hold: it plays in twelve equal steps.", TrackerPlace.None);
        }
    }

    // Patterns have parts of their own for parameter cells, colour, beat and swing.
    private static void Patterns(ReadContext r, ModuleDraft d, BoxEntry part)
    {
        Bytes b = r.File;
        Box? box = Box.Open(b, part.At, part.Size, "mptPc");
        if (box is null) return;
        HashSet<int> seen = [];
        foreach (BoxEntry e in box.Entries)
        {
            r.Token.ThrowIfCancellationRequested();
            if (e.Id == "num" || e.Id.Length != 2) continue;
            int number = e.Id[0] + e.Id[1] * 256;
            if (number >= d.Patterns.Count || !seen.Add(number)) continue;
            Box? own = Box.Open(b, e.At, e.Size, "mptP");
            if (own is null) continue;
            // a channel with nothing but parameters is not in the pattern itself
            TrackerPattern p = d.Patterns[number];
            p = ModuleDraft.Widen(p, Math.Max(p.Channels, d.Channels.Count));
            BoxEntry? data = own.Find("data"), swing = own.Find("SWNG");
            if (data is not null) p = Cells(b, p, data);
            long color = own.Whole("COL", 0xFFFFFFFF), beat = own.Whole("RPB.", 0), measure = own.Whole("RPM.", 0);

            // a beat longer than the measure is no signature, and a swing goes with the beat of the pattern
            if (beat > measure || measure > ModelLimits.Rows) beat = measure = 0;
            if (beat == 0) measure = 0;
            d.Patterns[number] = p with
            {
                RowsPerBeat = (int)beat,
                RowsPerMeasure = (int)measure,
                Color = color > 0xFFFFFF ? null : (int)((color & 255) * 65536 + (color & 0xFF00) + color / 65536),
                Swing = swing is null ? [] : [.. OpenMptExtensions.Swing(b, swing.At, (int)Math.Min(swing.Size, 8192), (int)beat)],
            };
        }
    }

    private static TrackerPattern Cells(Bytes b, TrackerPattern p, BoxEntry data)
    {
        TrackerCell[] cells = p.Cells.ToArray();
        int[] last = new int[128 * 6];
        long at = data.At, end = data.At + data.Size;
        int row = 0;
        while (row < p.Rows && at < end)
        {
            int c = b.U8(at++);
            if (c == 0)
            {
                row++;
                continue;
            }

            int channel = Math.Max((c & 127) - 1, 0);
            if (c >= 128)
            {
                int mask = b.U8(at++);
                for (int f = 0; f < 6; f++)
                {
                    if ((mask & (1 << f)) != 0) last[channel * 6 + f] = b.U8(at++);
                }

                if ((mask & 64) != 0) at += 1 + b.U8(at);
            }

            int note = last[channel * 6];
            if (channel >= p.Channels || (note != 0xFC && note != 0xFB)) continue;
            int parameter = Math.Min(last[channel * 6 + 2] * 256 + last[channel * 6 + 3], 999), value = Math.Min(last[channel * 6 + 4] * 256 + last[channel * 6 + 5], 999);
            cells[row * p.Channels + channel] = new TrackerCell(
                note == 0xFC ? TrackerNote.Parameter : TrackerNote.ParameterSmooth, (byte)last[channel * 6 + 1], VolumeCommand.None, (ushort)parameter, TrackerEffect.None, (ushort)value);
        }

        return p with { Cells = [.. cells] };
    }

    private static void Sequences(ReadContext r, ModuleDraft d, BoxEntry part)
    {
        Bytes b = r.File;
        Box? box = Box.Open(b, part.At, part.Size, "mptSeqC");
        if (box is null) return;
        int count = (int)Math.Min(box.Whole("n", 0), ModelLimits.Sequences);
        for (int i = 0; i < count; i++)
        {
            BoxEntry? e = box.Find("" + (char)i);
            Box? own = e is null ? null : Box.Open(b, e.At, e.Size, "mptSeq");
            if (own is null) continue;
            BoxEntry? orders = own.Find("a");
            List<ushort> list = [];
            long length = Math.Min(own.Whole("l", 0), 65536);
            for (int o = 0; orders is not null && o < length && (o + 1) * 2 <= orders.Size; o++) list.Add((ushort)b.U16(orders.At + o * 2));
            if (orders is not null) r.FitOrders(list, d.Extras, orders.At, 2);
            long tempo = own.Whole("t", d.Tempo), speed = own.Whole("s", d.Speed), restart = own.Whole("r", d.Restart);
            CodePage page = own.Whole("u", 0) != 0 ? CodePage.Utf8 : CodePage.Windows;
            d.Sequences.Add(new TrackerSequence(
                own.Text("n", page), [.. list], restart < list.Count ? (int)restart : 0, tempo < ModelLimits.MinTempo ? d.Tempo : (int)Math.Min(tempo, ModelLimits.MaxTempo),
                speed is < 1 or > 255 ? d.Speed : (int)speed));
        }

        if (box.Whole("c", 0) != 0) d.Extras.Add(new TrackerExtra("current sequence", ExtraPlace.Container, 0, new byte[] { (byte)box.Whole("c", 0) }));
    }
}
