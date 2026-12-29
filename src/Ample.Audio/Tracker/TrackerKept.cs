using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// What is kept in case it is asked again, up to a number and a size: the least recently used goes first. What was made from files that a page sent has a share of its own, so the
/// visitors of a public page can push each other out but never the projects of the server. Not safe for threads: the owner holds its lock.
/// </summary>
/// <typeparam name="T">What is kept.</typeparam>
/// <param name="most">The most entries.</param>
/// <param name="mostBytes">The most bytes.</param>
internal sealed class TrackerKept<T>(int most, long mostBytes)
    where T : class
{
    /// <summary>The part of the entries and of the bytes that sent files may take: one in this many.</summary>
    internal const int SentShare = 4;

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private long clock;

    /// <summary>Gets the bytes of everything that is kept.</summary>
    public long Bytes { get; private set; }

    /// <summary>Gets how many there are.</summary>
    public int Count => entries.Count;

    /// <summary>What is kept under a key, or null; asking makes it the youngest.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The value, or null.</returns>
    public T? Find(string key)
    {
        if (!entries.TryGetValue(key, out Entry? entry)) return null;
        entry.Used = ++clock;
        return entry.Value;
    }

    /// <summary>Keeps a value; one that is larger than all there may be is not kept.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="size">Its bytes.</param>
    /// <param name="sent">Whether it was made from sent files.</param>
    public void Keep(string key, T value, long size, bool sent)
    {
        Remove(key);
        if (size > (sent ? mostBytes / SentShare : mostBytes)) return;
        entries[key] = new Entry(value, size, sent) { Used = ++clock };
        Bytes += size;
        if (sent) Trim(entries.Where(e => e.Value.Sent), Math.Max(1, most / SentShare), mostBytes / SentShare);
        Trim(entries, most, mostBytes);
    }

    /// <summary>Lets go of everything.</summary>
    public void Clear()
    {
        entries.Clear();
        Bytes = 0;
    }

    private void Trim(IEnumerable<KeyValuePair<string, Entry>> some, int count, long bytes)
    {
        List<KeyValuePair<string, Entry>> byAge = [.. some.OrderBy(e => e.Value.Used)];
        long sum = byAge.Sum(e => e.Value.Size);
        for (int i = 0; byAge.Count - i > count || sum > bytes; i++)
        {
            sum -= byAge[i].Value.Size;
            Remove(byAge[i].Key);
        }
    }

    private void Remove(string key)
    {
        if (entries.Remove(key, out Entry? gone)) Bytes -= gone.Size;
    }

    private sealed class Entry(T value, long size, bool sent)
    {
        public T Value { get; } = value;

        public long Size { get; } = size;

        public bool Sent { get; } = sent;

        public long Used { get; set; }
    }
}

/// <summary>The memory that music takes while it is kept. The arrays are counted as they are (a window counts its whole array, an array that is used twice counts once); the many
/// small objects around them are an estimate.</summary>
internal static class TrackerSize
{
    /// <summary>One small object with a few fields.</summary>
    private const int Small = 200;

    /// <summary>The bytes of a module and of all that was read with it.</summary>
    /// <param name="loaded">The music.</param>
    /// <returns>The bytes.</returns>
    public static long Of(TrackerLoaded loaded)
    {
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        long size = Of(loaded.Module, seen) + Of(loaded.Text, seen) + Of(loaded.Identity, seen) + Of(loaded.Issues, seen);
        if (loaded.Parse is { } parse) size += Of(parse.Issues, seen) + parse.Map.Size;
        if (loaded.Fill is { } fill)
        {
            size += Of(fill.Text, seen) + fill.Lines.Sum(l => 80L + (8L * l.Inserted.Count)) + fill.Issues.Sum(i => Small + Of(i.Message, seen));
        }

        size += loaded.Files.Sum(f => Small + Of(f.Path, seen) + Of(f.Full, seen)) + loaded.Passed.Sum(p => Of(p, seen));
        return size + loaded.Missing.Sum(m => Small + Of(m.Name, seen) + Of(m.Folder, seen) + Of(m.Why, seen));
    }

    /// <summary>The bytes of a plan with the module it holds on to.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The bytes.</returns>
    public static long Of(TrackerPlan plan)
    {
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        return Of(plan.Module, seen) + Of(plan.Issues, seen) + plan.KeptBytes;
    }

    private static long Of(TrackerModule module, HashSet<object> seen)
    {
        long size = (4 * Small) + Of(module.Original, seen) + Of(module.MidiMappings, seen);
        foreach (string text in new[] { module.Title, module.Artist, module.Message, module.MadeWith, module.SavedWith }) size += Of(text, seen);
        size += module.Channels.Sum(c => Small + Of(c.Name, seen));
        foreach (TrackerSample s in module.Samples)
        {
            size += (2 * Small) + Of(s.Data, seen) + (4L * s.Cues.Length);
            size += Of(s.Name, seen) + Of(s.FileName, seen) + Of(s.ExternalPath, seen) + Of(s.TextPath, seen) + Of(s.Sha256, seen);
        }

        // an instrument has a map of 128 keys with a note and a sample, and up to three envelopes
        foreach (TrackerInstrument i in module.Instruments) size += (8 * Small) + Of(i.Name, seen);
        foreach (TrackerPattern p in module.Patterns) size += Small + ((long)p.Cells.Length * Unsafe.SizeOf<TrackerCell>());
        foreach (TrackerSequence s in module.Sequences) size += Small + (2L * s.Orders.Length) + Of(s.Name, seen);
        foreach (TrackerPlugin p in module.Plugins) size += Small + Of(p.Data, seen) + Of(p.Reserved, seen) + Of(p.Name, seen) + Of(p.Library, seen);
        foreach (TrackerExtra e in module.Extras) size += Small + Of(e.Data, seen);
        foreach (string line in module.EditHistory) size += Of(line, seen);
        return size + ((long)module.RawPeriods.Length * Unsafe.SizeOf<RawPeriod>()) + (module.Tunings.Length * 8L * Small);
    }

    private static long Of(IReadOnlyList<TrackerIssue> issues, HashSet<object> seen) =>
        seen.Add(issues) ? issues.Sum(i => Small + Of(i.Message, seen) + Of(i.Fix, seen)) : 0;

    private static long Of(string? text, HashSet<object> seen) => text is { Length: > 0 } && seen.Add(text) ? 24 + (2L * text.Length) : 0;

    private static long Of<TValue>(ReadOnlyMemory<TValue> memory, HashSet<object> seen)
        where TValue : unmanaged
    {
        if (memory.IsEmpty) return 0;
        if (!MemoryMarshal.TryGetArray(memory, out ArraySegment<TValue> part) || part.Array is not { } whole) return (long)memory.Length * Unsafe.SizeOf<TValue>();
        return seen.Add(whole) ? 24 + ((long)whole.Length * Unsafe.SizeOf<TValue>()) : 0;
    }
}
