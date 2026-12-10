using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The maximums of the voice engine (plan instrument-depth D3): a default per option, which the project settings (<c>limits</c> in project.json) can raise or lower,
/// and above that a hard ceiling that protects the machine. A song that goes over the project's maximum fails to build; nothing is silently cut. Counts that
/// multiply (oscillators x unison x voices) are checked as a <c>long</c> by <see cref="Product"/>.
/// </summary>
public static class VoiceLimits
{
    /// <summary>The options: default and hard ceiling.</summary>
    public static readonly IReadOnlyDictionary<string, (int Default, int Ceiling)> Options = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["oscillators"] = (8, 64),
        ["unison"] = (16, 64),
        ["filters"] = (3, 16),
        ["envelopes"] = (8, 64),
        ["lfos"] = (8, 64),
        ["mod-slots"] = (32, 256),
        ["voices"] = (64, 512),
        ["drum-voices"] = (32, 256),
        ["eq-bands"] = (8, 8),
    };

    /// <summary>The most voice work one block may ask for: oscillators x unison x polyphony (and the like) together.</summary>
    public const long MaxProduct = 1L << 16;

    /// <summary>The maximum of an option for a project: its <c>limits</c> value when that is a whole number from 1 to the ceiling, else the default.</summary>
    /// <param name="key">The option.</param>
    /// <param name="project">The <c>limits</c> of the project settings, or null.</param>
    /// <returns>The maximum.</returns>
    public static int Max(string key, IReadOnlyDictionary<string, string>? project)
    {
        (int fallback, int ceiling) = Options.TryGetValue(key, out (int Default, int Ceiling) o) ? o : throw new ArgumentException($"There is no limit \"{key}\".", nameof(key));
        return project is not null && project.TryGetValue(key, out string? text)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1
            ? Math.Min(n, ceiling)
            : fallback;
    }

    /// <summary>The project values that cannot be used: not a whole number of at least 1, an unknown option, or above the ceiling (then the ceiling is used).</summary>
    /// <param name="project">The <c>limits</c> of the project settings.</param>
    /// <returns>The problems, one sentence each.</returns>
    public static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, string>? project)
    {
        List<string> problems = [];
        foreach ((string key, string text) in project ?? new Dictionary<string, string>())
        {
            if (!Options.TryGetValue(key, out (int Default, int Ceiling) o)) problems.Add($"limits.{key} is not a limit (limits: {string.Join(", ", Options.Keys)})");
            else if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1) problems.Add($"limits.{key} must be a whole number of at least 1 (found {text})");
            else if (n > o.Ceiling) problems.Add($"limits.{key} {n} is above the ceiling of this machine, {o.Ceiling}: {o.Ceiling} is used");
        }

        return problems;
    }

    /// <summary>The sentence for a count over the project's maximum, or null when it fits.</summary>
    /// <param name="key">The option.</param>
    /// <param name="count">What the song asks for.</param>
    /// <param name="project">The <c>limits</c> of the project settings, or null.</param>
    /// <param name="where">What asks (the block, the section).</param>
    /// <returns>The sentence or null.</returns>
    public static string? Over(string key, long count, IReadOnlyDictionary<string, string>? project, string where)
    {
        int max = Max(key, project);
        if (count <= max) return null;
        int ceiling = Options[key].Ceiling;
        string raise = max < ceiling ? $"raise limits.{key} in the project settings (at most {ceiling})" : $"{ceiling} is the most this machine allows";
        return $"{where} asks for {count} {key}, the project allows {max}: {raise}";
    }

    /// <summary>Whether a product of counts (oscillators x unison x voices) stays within <see cref="MaxProduct"/>, counted as a <c>long</c>.</summary>
    /// <param name="counts">The counts.</param>
    /// <returns>The product, or -1 when it is over.</returns>
    public static long Product(params int[] counts)
    {
        long p = 1;
        foreach (int c in counts ?? [])
        {
            p *= Math.Max(0, c);
            if (p > MaxProduct) return -1;
        }

        return p;
    }
}
