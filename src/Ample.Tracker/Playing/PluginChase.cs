namespace Ample.Tracker.Playing;

/// <summary>What the rows before the first one leave in the plugins when a song starts in the middle: the last value of every parameter, controller,
/// program, bend and pressure, in the order in which they came. It stands in for the plugins of the machine while these rows are walked without
/// sound. Notes are not in it: what sounded before the first row is missing. Neither are other MIDI messages: one of a macro may do more than set
/// a value.</summary>
internal sealed class PluginChase : ITrackerPlugins
{
    private readonly Dictionary<long, (int Turn, int Slot, TrackerPluginEvent Event)> last = [];
    private int turns;

    /// <summary>The slot and the event of every value, the oldest first.</summary>
    internal (int Slot, TrackerPluginEvent Event)[] Events = [];

    /// <summary>As in <see cref="PluginRack"/>: the values, the dry parts and the programs of all slots.</summary>
    internal double[] Values = [];
    internal double[] Dry = [];
    internal int[] Programs = [];

    /// <summary>Where the waves are, by place; empty for another effect.</summary>
    internal double[][] Memory = [];
    internal int[][] Marks = [];

    public bool Exact => true;

    public bool Has(int slot) => true;

    public int Latency(int slot) => 0;

    public void Send(int slot, in TrackerPluginEvent e)
    {
        long key = KeyOf(slot, e);
        if (key < 0) return;
        int b = e.B;

        // a program without a bank stays in the bank that was chosen before it
        if (e.Kind == TrackerPluginEventKind.ProgramChange && b < 0 && last.TryGetValue(key, out (int Turn, int Slot, TrackerPluginEvent Event) had)) b = had.Event.B;
        last[key] = (turns++, slot, new TrackerPluginEvent(0, e.Kind, e.Channel, e.A, b, e.Value));
    }

    //js-skip
    public void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames) => outputStereo.Clear();

    public void Reset(int slot)
    {
    }

    public byte[]? SaveState(int slot) => null;

    public bool RestoreState(int slot, byte[] state) => false;

    /// <summary>The bend of a slot is that of a note, which is not there after the start.</summary>
    internal void ForgetBend(int slot, int channel) => last.Remove(KeyOf(slot, new TrackerPluginEvent(0, TrackerPluginEventKind.Bend, channel, 0, 0, 0)));

    /// <summary>Puts the values in their order; nothing comes after this.</summary>
    internal void Close()
    {
        List<(int Turn, int Slot, TrackerPluginEvent Event)> all = [.. last.Values];
        all.Sort((x, y) => x.Turn.CompareTo(y.Turn));
        Events = new (int Slot, TrackerPluginEvent Event)[all.Count];
        for (int i = 0; i < all.Count; i++) Events[i] = (all[i].Slot, all[i].Event);
        last.Clear();
    }

    /// <summary>Whether two starts leave the same behind.</summary>
    internal static bool Same(PluginChase? a, PluginChase? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Events.Length != b.Events.Length || !Same(a.Values, b.Values) || !Same(a.Dry, b.Dry) || !Same(a.Programs, b.Programs)) return false;
        for (int i = 0; i < a.Events.Length; i++)
        {
            if (a.Events[i].Slot != b.Events[i].Slot || a.Events[i].Event != b.Events[i].Event) return false;
        }

        for (int i = 0; i < a.Memory.Length; i++)
        {
            if (!Same(a.Memory[i], b.Memory[i]) || !Same(a.Marks[i], b.Marks[i])) return false;
        }

        return true;
    }

    private static long KeyOf(int slot, in TrackerPluginEvent e)
    {
        long kind = (slot * 16L + (int)e.Kind) * 32 + e.Channel;
        switch (e.Kind)
        {
            case TrackerPluginEventKind.Parameter:
            case TrackerPluginEventKind.Controller:
                return kind * 65536 + e.A;
            case TrackerPluginEventKind.ProgramChange:
            case TrackerPluginEventKind.Bend:
                return kind * 65536;
            case TrackerPluginEventKind.RawMidi:
                // the pressure of a whole channel is a value too
                return e.B == 2 && e.Value == 1 && (e.A & 0xF0) == 0xD0 ? kind * 65536 + (e.A & 15) : -1;
            default:
                return -1;
        }
    }

    //js-skip
    private static bool Same<T>(T[] a, T[] b)
        where T : IEquatable<T> => a.AsSpan().SequenceEqual(b);
}
