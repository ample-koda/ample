namespace Ample.Audio.Engine;

/// <summary>Points joined by straight lines, read a frame at a time: the numbers of <see cref="Automation.CurveFrom"/>. It remembers the place it read last.</summary>
internal sealed class CurveLine
{
    private readonly long[] places;
    private readonly int[] values;
    private int last;

    public CurveLine(IReadOnlyList<(long Sample, int Value)> points, int min, int max)
        : this([.. points.Select(p => p.Sample)], [.. points.Select(p => Math.Clamp(p.Value, min, max))])
    {
    }

    private CurveLine(long[] places, int[] values) => (this.places, this.values) = (places, values);

    public bool Moves => values.Any(v => v != values[0]);

    public CurveLine Again() => new(places, values);

    public int At(long frame)
    {
        if (frame < places[0]) return values[0];
        if (frame < places[last])
        {
            int found = Array.BinarySearch(places, frame);
            last = found >= 0 ? found : ~found - 1;
        }

        while (last + 1 < places.Length && frame >= places[last + 1]) last++;
        if (last + 1 >= places.Length) return values[^1];
        long from = places[last], to = places[last + 1];
        return (int)(values[last] + ((values[last + 1] - (long)values[last]) * (frame - from) / Math.Max(1, to - from)));
    }
}
