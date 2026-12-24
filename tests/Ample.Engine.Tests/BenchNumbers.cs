using System.Globalization;

namespace Ample.Core.Tests;

/// <summary>The numbers a benchmark takes from the environment: a value that cannot be used is refused by name, never measured as something else.</summary>
internal static class BenchNumbers
{
    /// <summary>A whole number from 1.</summary>
    /// <param name="name">The variable, for the message.</param>
    /// <param name="text">What it holds (null or empty: the fallback).</param>
    /// <param name="fallback">The value when nothing is set.</param>
    /// <param name="most">The largest value.</param>
    /// <returns>The number.</returns>
    public static int One(string name, string? text, int fallback, int most)
    {
        if (string.IsNullOrEmpty(text)) return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= most) return n;
        throw new ArgumentException($"{name} is '{text}': it takes whole numbers from 1 to {most}");
    }

    /// <summary>A list of whole numbers from 1, with commas.</summary>
    /// <param name="name">The variable, for the message.</param>
    /// <param name="text">What it holds (null or empty: the fallback).</param>
    /// <param name="fallback">The values when nothing is set.</param>
    /// <param name="most">The largest value of one.</param>
    /// <returns>The numbers, in the order written.</returns>
    public static int[] List(string name, string? text, int[] fallback, int most)
    {
        if (string.IsNullOrEmpty(text)) return fallback;
        return [.. text.Split(',').Select(part => part.Trim() is { Length: > 0 } one ? One(name, one, 0, most) : throw new ArgumentException($"{name} is '{text}': a number is missing"))];
    }
}
