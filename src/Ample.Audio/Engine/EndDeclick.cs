namespace Ample.Audio.Engine;

/// <summary>
/// A voice that is still sounding when its block ends is cut at the last sample of the block: a step in the wave, heard as a click when the next block of the same instrument goes on at once
/// (a cello chord that rings over the bar where the next eight bars begin). This fades the end of the buffer out softly instead, with integer arithmetic only.
/// </summary>
internal static class EndDeclick
{
    /// <summary>How long the end fades out.</summary>
    internal const int Milliseconds = 40;

    /// <summary>
    /// Fades out the last <see cref="Milliseconds"/> of the buffer, but only when something is still sounding at its end: a buffer that ends in silence stays exactly as it was. The gain falls from one to
    /// zero on a smooth step (3x² - 2x³), so the last sample is zero.
    /// </summary>
    internal static void Apply(long[]? buffer, int sampleRate) => Apply(buffer, buffer?.Length ?? 0, sampleRate);

    /// <summary>The same for the first <paramref name="length"/> samples of a buffer that may be longer (a pooled one).</summary>
    internal static void Apply(long[]? buffer, int length, int sampleRate)
    {
        if (buffer is null || length < 2)
        {
            return;
        }

        int fade = FadeOf(length, sampleRate);
        if (fade < 2 || !Sounding(buffer, length))
        {
            return;
        }

        for (int k = 0; k < fade; k++)
        {
            int at = length - fade + k;
            buffer[at] = Faded(buffer[at], k, fade);
        }
    }

    /// <summary>How many samples at the end of a buffer of <paramref name="length"/> fade out (fewer than 2: none).</summary>
    internal static int FadeOf(int length, int sampleRate) => Math.Min(length, sampleRate * Milliseconds / 1000);

    /// <summary>A sample at place <paramref name="k"/> of the fade (one rule for Build and the streaming twins).</summary>
    internal static long Faded(long value, int k, int fade) => value * GainOf(k, fade) / 32768;

    /// <summary>The Q15 gain at place <paramref name="k"/> of a fade of <paramref name="fade"/> samples.</summary>
    internal static long GainOf(int k, int fade)
    {
        long x = (long)(fade - 1 - k) * 32768 / (fade - 1);   // 1.0 at the start of the fade, 0 at the last sample (fifteen bits behind the point)
        return ((3 * x * x) - (2 * x * x * x / 32768)) / 32768;
    }

    /// <summary>The same fade on a float-mode sum (ample 3): the same gains and the same test, the samples keep their fractions (no integer step).</summary>
    internal static void ApplyFloat(double[]? buffer, int length, int sampleRate)
    {
        if (buffer is null || length < 2) return;
        int fade = FadeOf(length, sampleRate);
        if (fade < 2) return;
        bool sounding = false;
        for (int i = Math.Max(0, length - Watched); i < length; i++) sounding |= buffer[i] != 0;
        if (!sounding) return;
        for (int k = 0; k < fade; k++)
        {
            int at = length - fade + k;
            buffer[at] = buffer[at] * GainOf(k, fade) / 32768.0;
        }
    }

    /// <summary>The number of samples at the end that decide whether the fade is applied (one of them is not 0).</summary>
    internal const int Watched = 8;

    private static bool Sounding(long[] buffer, int length)
    {
        for (int i = Math.Max(0, length - Watched); i < length; i++)
        {
            if (buffer[i] != 0)
            {
                return true;
            }
        }

        return false;
    }
}
