using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>
/// The controllers of a midi-clip (its <c>controls</c>: a number, on/off or an automation curve per controller) as one value per frame of the take, for the
/// sources cc0 to cc127 of the sampler and the synth. A controller the clip does not write has the default the voice gives it (<c>set_ccN</c> of an SFZ region),
/// else 0. The value follows the controller per sample: it holds between two events and does not depend on where a note starts.
/// A lane keeps its events (the frame each value starts at), not a value per frame: a take of 5 minutes at 44.1 kHz would hold 13 MB per controller.
/// </summary>
public sealed class CcLanes
{
    private readonly Dictionary<int, Lane> lanes;

    private CcLanes(Dictionary<int, Lane> lanes) => this.lanes = lanes;

    /// <summary>Gets the controllers that have a lane.</summary>
    public IReadOnlyCollection<int> Numbers => lanes.Keys;

    /// <summary>Gets every change of every controller: the frame it starts at, the controller and the value (0 to 127), in the order of the lanes.</summary>
    /// <returns>The changes.</returns>
    public IEnumerable<(int Frame, int Number, int Value)> Events() =>
        lanes.SelectMany(l => l.Value.Changes().Select(c => (c.Frame, l.Key, c.Value)));

    /// <summary>Reads the controllers of a note input.</summary>
    /// <param name="notes">The JSON of the note input, or null.</param>
    /// <param name="firstBar">The first bar of the take.</param>
    /// <param name="samplesPerBar">The frames of a bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The lanes, or null when the clip writes no controller.</returns>
    public static CcLanes? Read(byte[]? notes, int firstBar, int samplesPerBar, int sampleRate, int length)
    {
        if (notes is null || length <= 0 || notes.AsSpan().IndexOf("\"controls\""u8) < 0) return null;
        using JsonDocument doc = JsonDocument.Parse(notes);
        if (!doc.RootElement.TryGetProperty("controls", out JsonElement controls) || controls.ValueKind != JsonValueKind.Array) return null;
        Dictionary<int, Lane> lanes = [];
        foreach (JsonElement entry in controls.EnumerateArray())
        {
            int number = entry.GetProperty("cc").GetInt32();
            if (number is < 0 or > 127) continue;
            IReadOnlyList<(int Sample, int Value)> events = ClipControls.Events(
                entry.GetProperty("value").GetString() ?? string.Empty, entry.GetProperty("unit").GetString() ?? "raw", firstBar, samplesPerBar, sampleRate, length);
            if (events.Count == 0) continue;
            int[] starts = new int[events.Count];
            byte[] values = new byte[events.Count];
            for (int e = 0; e < events.Count; e++)
            {
                starts[e] = Math.Clamp(events[e].Sample, 0, length);
                values[e] = (byte)Math.Clamp(events[e].Value, 0, 127);
            }

            lanes[number] = new Lane(starts, values, length);
        }

        return lanes.Count == 0 ? null : new CcLanes(lanes);
    }

    /// <summary>The value of a controller at a frame of the take.</summary>
    /// <param name="number">The controller, 0 to 127.</param>
    /// <param name="frame">The frame of the take (a frame past its end reads the last one).</param>
    /// <param name="fallback">The value before the first event, or when the clip does not write the controller (0..1).</param>
    /// <returns>The value, 0..1.</returns>
    public double Value(int number, long frame, double fallback)
    {
        if (!lanes.TryGetValue(number, out Lane? lane)) return fallback;
        int at = lane.IndexAt((int)Math.Clamp(frame, 0, lane.Length - 1));
        return at < 0 ? fallback : lane.Values[at] / 127.0;
    }

    /// <summary>
    /// The value of a controller at a frame after a one-pole smoothing (the <c>_smoothccN</c> opcodes): the written values of the last eight time constants
    /// are run through the filter.
    /// </summary>
    /// <param name="number">The controller, 0 to 127.</param>
    /// <param name="frame">The frame of the take.</param>
    /// <param name="fallback">The value before the first event, or when the clip does not write the controller (0..1).</param>
    /// <param name="ms">The smoothing time in ms (0: none).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The value, 0..1.</returns>
    public double Smoothed(int number, long frame, double fallback, double ms, int sampleRate)
    {
        if (ms <= 0 || !lanes.ContainsKey(number)) return Value(number, frame, fallback);
        double pole = EngineMath.Exp(-1000.0 / (ms * sampleRate));
        long first = frame - Math.Min(frame, (long)Math.Ceiling(ms * sampleRate / 1000.0 * 8));
        double y = Value(number, first, fallback);
        for (long i = first + 1; i <= frame; i++) y = (pole * y) + ((1 - pole) * Value(number, i, fallback));
        return y;
    }

    /// <summary>The events of one controller: the value from each start (in frames, rising) until the next one; the last one holds to the end.</summary>
    private sealed class Lane(int[] starts, byte[] values, int length)
    {
        private int last;   // the index the last question found: the voices ask frame after frame

        public byte[] Values { get; } = values;

        /// <summary>The events of the lane: where each starts and its value.</summary>
        /// <returns>The events.</returns>
        public IEnumerable<(int Frame, int Value)> Changes() => starts.Select((s, i) => (s, (int)Values[i]));

        public int Length { get; } = length;

        /// <summary>The index of the event that holds at a frame (of two events at one frame the later one), or -1 before the first.</summary>
        public int IndexAt(int frame)
        {
            int i = last;
            if (i < starts.Length && starts[i] <= frame && (i + 1 == starts.Length || starts[i + 1] > frame)) return i;
            int lo = 0, hi = starts.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >>> 1;
                if (starts[mid] <= frame)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (found >= 0) last = found;
            return found;
        }
    }
}
