namespace Ample.Language;

/// <summary>
/// The echo time of a delay with sections. Up to ample 3 a <c>time</c> above 486.95 ms at 44.1 kHz did not fit the whole number it was worked out in: it came out below zero and the echo
/// sounded one sample after the sound. From ample 4 on the time is the one that is written (<c>long-time exact</c>, the default); <c>long-time ample-legacy-v0.3.2</c> keeps the old one.
/// A delay without sections, a delay on <c>sync</c>, a curve on <c>time</c> and the <c>left</c> and <c>right</c> times of the sections were right.
/// The browser twin is <c>web/lib/delay-time.mjs</c>.
/// </summary>
public static class DelayTime
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "long-time";

    /// <summary>The word for the time as written (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word that keeps the time of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has its written time.</summary>
    public const int ExactFrom = 4;

    // a song is built at 44.1 kHz: above this many hundredths of a millisecond the product no longer fitted
    private const int LongestThatFitted = int.MaxValue / 44100;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Exact, Legacy, ExactFrom, new HashSet<string>(StringComparer.Ordinal) { "delay" }, IsLong);

    /// <summary>The echo time in samples.</summary>
    /// <param name="time">The text of <c>time</c>.</param>
    /// <param name="rate">Samples per second.</param>
    /// <param name="legacy">True for the reading of ample 3.</param>
    /// <returns>The whole number of samples; below zero for a time that did not fit in ample 3.</returns>
    public static double Samples(string time, int rate, bool legacy)
    {
        int hundredths = Hundredths(time);
        return Math.Round((legacy ? unchecked(hundredths * rate) : (long)hundredths * rate) / 100000.0);
    }

    private static int Hundredths(string time) => Math.Clamp(Decibels.Hundredths(time, 25000), 100, 200000);

    private static bool IsLong(BlockNode block)
    {
        string Text(string name) => Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
        string time = Text("time");
        return block.Sections.Count > 0 && Text("sync") is "" or "off" && time.Length > 0 && !time.Contains('(', StringComparison.Ordinal) && Hundredths(time) > LongestThatFitted;
    }
}
