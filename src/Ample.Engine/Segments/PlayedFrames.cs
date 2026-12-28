namespace Ample.Engine.Segments;

/// <summary>
/// The approximate frames of a block that quick has made and played, a bar at a time, so a jump back plays them again instead of making them a second time. The same frames
/// come back to the bit. It holds a number of bytes at most: the bar that was used the longest ago goes first. Not thread-safe: only the adaptive thread uses it.
/// </summary>
/// <param name="barFrames">The frames of a bar.</param>
/// <param name="maxBytes">The most bytes of sound it holds; a bar that does not fit is not kept.</param>
internal sealed class PlayedFrames(long barFrames, long maxBytes)
{
    // a bar holds one stretch [From, To) of its frames: play may have begun in the middle of it
    private sealed class Bar(int frames, bool wide)
    {
        public short[][] Steps { get; } = [new short[frames], new short[frames]];

        public float[][]? Floats { get; } = wide ? [new float[frames], new float[frames]] : null;

        public int From { get; set; }

        public int To { get; set; }

        public long Used { get; set; }

        public long Bytes { get; } = 2L * frames * (sizeof(short) + (wide ? sizeof(float) : 0));
    }

    private readonly Dictionary<long, Bar> bars = [];
    private long uses;

    /// <summary>Gets the bytes of sound it holds.</summary>
    public long Bytes { get; private set; }

    /// <summary>Keeps frames; those it had of the same place are replaced.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="steps">Two channels of 16-bit samples.</param>
    /// <param name="floats">The same frames as floats, or null for a 16-bit song.</param>
    public void Put(long from, short[][] steps, float[][]? floats)
    {
        long to = from + steps[0].Length;
        for (long at = from, next; at < to; at = next)
        {
            long index = at / barFrames;
            next = Math.Min(to, (index + 1) * barFrames);
            int a = (int)(at % barFrames), n = (int)(next - at), source = (int)(at - from);
            if (bars.TryGetValue(index, out Bar? bar) && bar.Floats is null != floats is null) Remove(index, bar);
            if (!bars.TryGetValue(index, out bar))
            {
                bar = new Bar((int)barFrames, floats is not null) { From = a, To = a };
                if (!MakeRoom(bar.Bytes)) return;
                bars.Add(index, bar);
                Bytes += bar.Bytes;
            }

            for (int c = 0; c < 2; c++)
            {
                Array.Copy(steps[c], source, bar.Steps[c], a, n);
                if (floats is not null) Array.Copy(floats[c], source, bar.Floats![c], a, n);
            }

            bool joins = a <= bar.To && a + n >= bar.From;   // else there is a hole between the two stretches, and the newest is the one that counts
            (bar.From, bar.To) = joins ? (Math.Min(bar.From, a), Math.Max(bar.To, a + n)) : (a, a + n);
            bar.Used = ++uses;
        }
    }

    /// <summary>Gives whether it holds every frame of a range.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last one.</param>
    /// <returns>True when none is missing.</returns>
    public bool Holds(long from, long to)
    {
        for (long at = from, next; at < to; at = next)
        {
            long index = at / barFrames;
            next = Math.Min(to, (index + 1) * barFrames);
            if (!bars.TryGetValue(index, out Bar? bar) || at - (index * barFrames) < bar.From || next - (index * barFrames) > bar.To) return false;
        }

        return to > from;
    }

    /// <summary>Gives the frames of a range, or null when one is missing. They are a copy: the caller may blend into them.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last one.</param>
    /// <returns>The frames, as 16-bit samples and as floats when they were kept as floats.</returns>
    public (short[][] Steps, float[][]? Floats)? Take(long from, long to)
    {
        if (!Holds(from, to)) return null;
        long first = from / barFrames, count = to - from;
        bool wide = bars[first].Floats is not null;
        short[][] steps = [new short[count], new short[count]];
        float[][]? floats = wide ? [new float[count], new float[count]] : null;
        for (long at = from, next; at < to; at = next)
        {
            long index = at / barFrames;
            next = Math.Min(to, (index + 1) * barFrames);
            Bar bar = bars[index];
            if (bar.Floats is not null != wide) return null;
            for (int c = 0; c < 2; c++)
            {
                Array.Copy(bar.Steps[c], at % barFrames, steps[c], at - from, next - at);
                if (floats is not null) Array.Copy(bar.Floats![c], at % barFrames, floats[c], at - from, next - at);
            }

            bar.Used = ++uses;
        }

        return (steps, floats);
    }

    private void Remove(long index, Bar bar)
    {
        bars.Remove(index);
        Bytes -= bar.Bytes;
    }

    private bool MakeRoom(long wanted)
    {
        while (Bytes + wanted > maxBytes && bars.Count > 0)
        {
            (long oldest, Bar bar) = bars.MinBy(b => b.Value.Used);
            Remove(oldest, bar);
        }

        return Bytes + wanted <= maxBytes;
    }
}
