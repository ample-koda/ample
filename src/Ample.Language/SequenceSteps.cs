namespace Ample.Language;

/// <summary>How a drum row of a sequence is read as steps: bars split by <c>|</c>, a step per character (the sequencer plays the same: Sequencer.cs in Ample.Audio).</summary>
public static class SequenceSteps
{
    /// <summary>The cycle of a drum step on a click: off, hit, accent, open.</summary>
    public const string Cycle = ".xXo";

    /// <summary>The number of sixteenths in a bar of a meter given as quarter beats per bar (16 in 4/4, 12 in 3/4 and 6/8).</summary>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The sixteenths, at least 1.</returns>
    public static int PerBar(double beatsPerBar) => Math.Max(1, (int)WebRounding.HalfUp(beatsPerBar * 4));

    /// <summary>The steps of a drum row, one string per bar, each as long as the engine plays it; a missing bar repeats from the first one (as the engine reads them).</summary>
    /// <param name="row">The text of the row (bars split by |).</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The bars.</returns>
    public static IReadOnlyList<string> BarsOfRow(string? row, int bars, int sixteenths = 16) => [.. Written(row, bars).Select(g => Played(g, sixteenths))];

    /// <summary>How many steps the engine plays for a bar as written: 12, 24 or 32 characters are that many (triplets, thirty-seconds), any other bar has the steps of the meter.</summary>
    /// <param name="written">The bar as written.</param>
    /// <param name="sixteenths">The sixteenths of a bar.</param>
    /// <returns>The steps.</returns>
    public static int OfBar(string written, int sixteenths = 16) => written?.Length is 12 or 24 or 32 ? written.Length : Math.Max(1, sixteenths);

    /// <summary>Whether a step character sounds (anything but a dot, a dash or a space).</summary>
    /// <param name="c">The character.</param>
    /// <returns>True when it is a hit.</returns>
    public static bool IsHit(char c) => c is not ('.' or '-' or ' ');

    /// <summary>The bars of a drum row as written, white space removed; a missing bar repeats from the first one, as the engine reads them.</summary>
    /// <param name="row">The text of the row.</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <returns>The bars.</returns>
    internal static string[] Written(string? row, int bars)
    {
        string[] groups = [.. (row ?? string.Empty).Split('|').Select(g => new string([.. g.Where(c => !char.IsWhiteSpace(c))]))];
        return [.. Enumerable.Range(0, Math.Max(1, bars)).Select(i => groups[i % groups.Length])];
    }

    /// <summary>The steps the engine plays for a bar as written (a shorter bar repeats, an empty one is silent).</summary>
    /// <param name="written">The bar as written.</param>
    /// <param name="sixteenths">The sixteenths of a bar.</param>
    /// <returns>The steps.</returns>
    internal static string Played(string written, int sixteenths)
    {
        int steps = OfBar(written, sixteenths);
        return written.Length == 0 ? new string('.', steps) : new string([.. Enumerable.Range(0, steps).Select(s => written[s % written.Length])]);
    }
}
