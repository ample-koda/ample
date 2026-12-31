namespace Ample.Testing;

/// <summary>
/// Holds one sound against another, sample by sample. A sample that is no number (NaN) or infinite is always a difference, on both sides: every comparison with a NaN is false, so a
/// search for the largest difference with <c>&gt;</c> passes over it.
/// </summary>
public static class SoundCompare
{
    /// <summary>The first sample that differs.</summary>
    /// <param name="want">What it must be.</param>
    /// <param name="got">What it is, as long as <paramref name="want"/>.</param>
    /// <param name="within">The largest difference that is still the same sound.</param>
    /// <returns>Its index, or -1 when every sample is a number and is the same.</returns>
    public static int FirstDifference(ReadOnlySpan<float> want, ReadOnlySpan<float> got, float within)
    {
        if (want.Length != got.Length) throw new ArgumentException($"{got.Length} samples are held against {want.Length}.", nameof(got));
        for (int i = 0; i < want.Length; i++)
        {
            // an infinite one minus the same infinite one is a NaN too; written as "not within", so whatever is no number is a difference
            if (!float.IsFinite(want[i]) || !float.IsFinite(got[i]) || !(MathF.Abs(want[i] - got[i]) <= within)) return i;
        }

        return -1;
    }

    /// <summary>Whether two sounds are the same.</summary>
    /// <param name="want">What it must be.</param>
    /// <param name="got">What it is.</param>
    /// <param name="within">The largest difference that is still the same sound.</param>
    /// <returns>False also when a sample of either is no number.</returns>
    public static bool Same(ReadOnlySpan<float> want, ReadOnlySpan<float> got, float within) => FirstDifference(want, got, within) < 0;

    /// <summary>Whether a sound is heard: every sample is a number and one is over the level.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="over">The level.</param>
    /// <returns>False for silence, and for a sound with a sample that is no number.</returns>
    public static bool IsHeard(ReadOnlySpan<float> sound, float over)
    {
        bool heard = false;
        foreach (float v in sound)
        {
            if (!float.IsFinite(v)) return false;
            heard |= MathF.Abs(v) > over;
        }

        return heard;
    }
}
