namespace Ample.Language;

/// <summary>
/// The filter that finds the peaks between the samples in a <c>limiter</c> with <c>detector { true-peak on }</c>. Up to ample 3 it was 16 samples long and read such a peak of a bright
/// sound up to 1.2 dB too low, so the limiter let it over its ceiling. From ample 4 on it is 32 long (<c>true-peak-filter long</c>, the default);
/// <c>true-peak-filter ample-legacy-v0.3.2</c> keeps the short one. The browser twin is <c>truePeakTaps</c> in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class TruePeakFilter
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "true-peak-filter";

    /// <summary>The word for the long filter (the default from ample 4 on).</summary>
    public const string LongFilter = "long";

    /// <summary>The word that keeps the short filter of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has the long filter.</summary>
    public const int LongFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, LongFilter, Legacy, LongFrom, new HashSet<string>(StringComparer.Ordinal) { "limiter" }, CountsTruePeaks);

    /// <summary>
    /// Whether a block looks for peaks between the samples: nothing else reads the filter. In a module or a component the value can come from the song that uses it (<c>true-peak $peaks</c>), so
    /// everything but <c>off</c> counts.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    public static bool CountsTruePeaks(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Sections.Where(s => s.Kind == "detector")
            .Any(s => s.Parameters.LastOrDefault(p => p.Name == "true-peak") is { } said && Comments.WithoutTrailing(said.Value).Trim().Trim('"').Trim() is not ("off" or ""));
    }
}
