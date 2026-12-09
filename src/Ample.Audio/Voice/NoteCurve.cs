namespace Ample.Audio.Voice;

/// <summary>The value of a curve inside a note (ID07). Twin of curveAt in web/lib/note-curves.mjs; the table is spec-tests/note-curves/cases.json.</summary>
internal static class NoteCurve
{
    /// <summary>The value at a place in the note: a straight line between points, held before the first and after the last.</summary>
    /// <param name="points">The points (micro-beats from the note start, value), in order.</param>
    /// <param name="micro">The place, in micro-beats from the note start.</param>
    /// <returns>The value.</returns>
    public static double At(IReadOnlyList<(long Micro, int Value)> points, double micro)
    {
        if (points.Count == 0) return 0;
        if (micro <= points[0].Micro) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            if (micro > points[i].Micro) continue;
            (long a, int va) = points[i - 1];
            (long b, int vb) = points[i];
            return b == a ? vb : va + ((vb - (double)va) * (micro - a) / (b - a));
        }

        return points[^1].Value;
    }
}
