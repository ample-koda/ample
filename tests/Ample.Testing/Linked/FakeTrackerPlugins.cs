using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Testing;

/// <summary>
/// The plugins of a tracker without a plugin: an instrument that holds a level from the frame of a note on to the frame of its note off. It is put in the place of the plugins
/// of the computer until it is disposed, so a class that uses it runs alone (a collection without parallel tests).
/// </summary>
internal sealed class FakeTrackerPlugins : IDisposable
{
    /// <summary>The level of a held note.</summary>
    internal const float Level = 0.25f;

    private readonly Func<TrackerPluginRequest, TrackerPluginFacts>? look = TrackerPluginHost.Look;
    private readonly Func<TrackerPluginRequest, CancellationToken, TrackerPluginRack>? open = TrackerPluginHost.Open;
    private readonly Lock gate = new();
    private readonly List<Rack> racks = [];

    internal FakeTrackerPlugins()
    {
        TrackerPluginHost.Look = _ => new TrackerPluginFacts("fake", Missing);
        TrackerPluginHost.Open = Open;
    }

    /// <summary>Gets or sets what is missing or may not run.</summary>
    internal IReadOnlyList<string> Missing { get; set; } = [];

    /// <summary>Gets or sets the delay of the plugin.</summary>
    internal int Latency { get; set; }

    /// <summary>Gets or sets what the plugin says it is: an instrument, an effect, or null when it says nothing.</summary>
    internal bool? Instrument { get; set; } = true;

    /// <summary>Gets or sets the block at which a live plugin stops.</summary>
    internal int DiesAt { get; set; } = int.MaxValue;

    /// <summary>Gets or sets whether a live plugin does not start.</summary>
    internal bool Refuses { get; set; }

    /// <summary>Gets or sets what the end of a live plugin waits for (a program that does not answer), or null.</summary>
    internal ManualResetEventSlim? Ends { get; set; }

    /// <summary>Gets the sets of plugins that were started for live play, the oldest first.</summary>
    internal IReadOnlyList<Rack> Live
    {
        get
        {
            lock (gate) return [.. racks.Where(r => r.IsLive)];
        }
    }

    public void Dispose()
    {
        TrackerPluginHost.Look = look;
        TrackerPluginHost.Open = open;
    }

    private TrackerPluginRack Open(TrackerPluginRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Refuses && request.Live) throw new AmpleException("AMP5812", "Slot 1: the plugin Fake did not start.");
        Rack rack = new(request.Live, Latency, request.Live ? DiesAt : int.MaxValue, Instrument);
        lock (gate) racks.Add(rack);
        return new TrackerPluginRack(rack, () => End(rack)) { Watch = rack.Watch, Place = (_, _, frame) => rack.PlacedAt(frame) };
    }

    private void End(Rack rack)
    {
        if (rack.IsLive) Ends?.Wait(TimeSpan.FromSeconds(30));
        rack.Release();
    }

    /// <summary>One running set.</summary>
    internal sealed class Rack(bool live, int latency, int diesAt, bool? instrument) : ITrackerPlugins
    {
        private const string Death = "Slot 1: the plugin Fake stopped while it played.";
        private readonly int delay = latency;
        private readonly Lock gate = new();
        private readonly List<TrackerPluginEvent> sent = [], waiting = [];
        private readonly HashSet<int> held = [];
        private readonly Queue<float> late = new(Enumerable.Repeat(0f, latency));
        private Action<string>? told;
        private int inside, released, resets, together, blocks;
        private bool dead;

        public bool IsLive => live;

        /// <summary>Gets how many calls came while another one was going on: always 0.</summary>
        public int Together => Volatile.Read(ref together);

        public int Released => Volatile.Read(ref released);

        public int Resets => Volatile.Read(ref resets);

        /// <summary>Gets the place that was told last.</summary>
        public long Placed { get; private set; } = -1;

        /// <summary>Gets every event, in the order it came.</summary>
        public IReadOnlyList<TrackerPluginEvent> Sent
        {
            get
            {
                lock (gate) return [.. sent];
            }
        }

        public bool Exact => false;

        public bool Has(int slot) => slot == 1 && !dead;

        public bool? IsInstrument(int slot) => slot == 1 ? instrument : null;

        public int Latency(int slot) => Has(slot) ? delay : 0;

        public void Send(int slot, in TrackerPluginEvent e)
        {
            lock (gate) sent.Add(e);
            waiting.Add(e);
        }

        public void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames)
        {
            if (Interlocked.Exchange(ref inside, 1) != 0) Interlocked.Increment(ref together);
            outputStereo[..(2 * frames)].Clear();
            if (!dead && blocks++ >= diesAt)
            {
                dead = true;
                told?.Invoke(Death);
            }

            for (int i = 0; i < frames && !dead; i++)
            {
                foreach (TrackerPluginEvent e in waiting)
                {
                    if (Math.Clamp(e.Frame, 0, frames - 1) != i) continue;
                    if (e.Kind == TrackerPluginEventKind.NoteOn) held.Add(e.A);
                    else if (e.Kind == TrackerPluginEventKind.NoteOff) held.Remove(e.A);
                }

                late.Enqueue(held.Count * Level);
                outputStereo[2 * i] = outputStereo[(2 * i) + 1] = late.Dequeue();
            }

            waiting.Clear();
            Volatile.Write(ref inside, 0);
        }

        public void Reset(int slot)
        {
            Interlocked.Increment(ref resets);
            held.Clear();
            waiting.Clear();
            late.Clear();
            for (int i = 0; i < delay; i++) late.Enqueue(0);
        }

        public byte[]? SaveState(int slot) => null;

        public bool RestoreState(int slot, byte[] state) => false;

        internal void Watch(Action<string> listener) => told = listener;

        internal void PlacedAt(long frame) => Placed = frame;

        internal void Release() => Interlocked.Increment(ref released);
    }
}
