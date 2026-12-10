namespace Ample.Serendipity;

/// <summary>
/// How long the Studio waits after the last key before it checks a song again. The check costs about 0.5 microseconds per character (measured, see
/// plan/native-studio-next.md), so a big song makes it slow; checking after every pause while the person is still typing only burns the processor.
/// The wait grows with what the last check cost and falls back when the checks are fast again.
/// </summary>
public static class CheckPacing
{
    /// <summary>The wait after the last key for a song that checks fast (milliseconds).</summary>
    public const int MinDelayMs = 400;

    /// <summary>The longest wait (milliseconds): a song that is slower than this to check is still checked at least this often.</summary>
    public const int MaxDelayMs = 3000;

    /// <summary>Gets the wait before the next check.</summary>
    /// <param name="lastCheckMs">How long the last check took (milliseconds); zero or less when there was none.</param>
    /// <returns>The wait in milliseconds: three times the last check, held between <see cref="MinDelayMs"/> and <see cref="MaxDelayMs"/>.</returns>
    public static int DelayMs(double lastCheckMs)
    {
        if (!double.IsFinite(lastCheckMs) || lastCheckMs <= 0) return MinDelayMs;
        return (int)Math.Clamp(Math.Ceiling(lastCheckMs * 3), MinDelayMs, MaxDelayMs);
    }

    /// <summary>Tells whether a check can be skipped: the text is the one the views already show.</summary>
    /// <param name="text">The text to check.</param>
    /// <param name="shownText">The text of the last finished check, or null before the first one.</param>
    /// <returns>True when the text did not change.</returns>
    public static bool IsUpToDate(string text, string? shownText) => shownText is not null && string.Equals(text, shownText, StringComparison.Ordinal);
}
