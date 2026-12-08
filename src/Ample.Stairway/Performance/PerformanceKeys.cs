namespace Ample.Stairway.Performance;

/// <summary>What a key does in the Perform screen.</summary>
public enum PerformanceKeyKind
{
    /// <summary>The key does nothing here.</summary>
    None,

    /// <summary>It launches a pad (<see cref="PerformanceKey.Lane"/> and <see cref="PerformanceKey.Pad"/>).</summary>
    Pad,

    /// <summary>It launches a scene (<see cref="PerformanceKey.Scene"/>).</summary>
    Scene,

    /// <summary>Esc: stops everything (panic).</summary>
    Panic,

    /// <summary>Space: switches the quantize between bar and beat.</summary>
    Quantize,
}

/// <summary>A key resolved against a set.</summary>
/// <param name="Kind">What it does.</param>
/// <param name="Lane">The lane index of a pad key.</param>
/// <param name="Pad">The pad index in that lane.</param>
/// <param name="Scene">The scene index of an F key.</param>
public readonly record struct PerformanceKey(PerformanceKeyKind Kind, int Lane = -1, int Pad = -1, int Scene = -1);

/// <summary>
/// The keyboard of the Perform screen (PF6): a row of keys per lane (Q W E R, A S D F, Z X C V, 1 2 3 4, 5 6 7 8), F1 to F8 for the scenes, Esc stops everything, Space switches the
/// quantize. One table, so the pad shows its key and the window reads the same one.
/// </summary>
public static class PerformanceKeys
{
    /// <summary>The key row of each lane, by lane index (a lane past the table has no keys).</summary>
    public static IReadOnlyList<string> Rows { get; } = ["QWER", "ASDF", "ZXCV", "1234", "5678"];

    /// <summary>The most scenes that have an F key.</summary>
    public const int FunctionScenes = 8;

    /// <summary>The key of a pad as a character (upper case letter or digit), or null when the pad has none.</summary>
    /// <param name="lane">The lane index.</param>
    /// <param name="pad">The pad index in the lane.</param>
    /// <returns>The key.</returns>
    public static char? KeyOf(int lane, int pad) => lane >= 0 && lane < Rows.Count && pad >= 0 && pad < Rows[lane].Length ? Rows[lane][pad] : null;

    /// <summary>The F key of a scene, as <c>F1</c> to <c>F8</c>, or null.</summary>
    /// <param name="scene">The scene index.</param>
    /// <returns>The text.</returns>
    public static string? SceneKey(int scene) => scene >= 0 && scene < FunctionScenes ? "F" + (scene + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>What a key means for a set.</summary>
    /// <param name="key">The key name as WPF names it (<c>Q</c>, <c>D1</c>, <c>F3</c>, <c>Escape</c>, <c>Space</c>).</param>
    /// <param name="lanes">How many lanes the set has.</param>
    /// <param name="scenes">How many scenes it has.</param>
    /// <returns>What the key does.</returns>
    public static PerformanceKey Resolve(string? key, int lanes, int scenes)
    {
        if (string.IsNullOrEmpty(key)) return default;
        if (key == "Escape") return new PerformanceKey(PerformanceKeyKind.Panic);
        if (key == "Space") return new PerformanceKey(PerformanceKeyKind.Quantize);
        if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int f)
            && f is >= 1 and <= FunctionScenes)
        {
            return f - 1 < scenes ? new PerformanceKey(PerformanceKeyKind.Scene, Scene: f - 1) : default;
        }

        char c = key.Length == 1 ? char.ToUpperInvariant(key[0]) : key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]) ? key[1] : '\0';
        if (c == '\0') return default;
        for (int lane = 0; lane < Rows.Count && lane < lanes; lane++)
        {
            int at = Rows[lane].IndexOf(c, StringComparison.Ordinal);
            if (at >= 0) return new PerformanceKey(PerformanceKeyKind.Pad, lane, at);
        }

        return default;
    }
}
