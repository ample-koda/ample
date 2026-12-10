using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What the editor says about the segment shapes of <c>auto(...)</c> (plan ID13): the words, one line each, and where in a line they can be written.</summary>
public static partial class AutomationShapeHelp
{
    /// <summary>The shape words with one line each; the engine reads them in <c>AutomationShapes</c>.</summary>
    public static readonly IReadOnlyList<(string Word, string Insert, string Doc)> Words =
    [
        ("linear", "linear", "A straight line to the next point (what a point without a word does)."),
        ("hold", "hold", "Keeps this value until the next point, then jumps."),
        ("exp", "exp 40", "Exponential bend to the next point: tension -100 to 100 %. Positive starts slowly, negative starts quickly, 0 is straight."),
        ("s", "s 30", "S-curve to the next point: slow at both ends. Tension -100 to 100 %: positive steepens the middle, negative flattens it."),
        ("sine", "sine 4", "A smooth wave from this value to the next and back, repeated count times (1 to 256) over the segment."),
        ("square", "square 4", "Switches between this value and the next one, count times (1 to 256), half of each cycle high."),
        ("saw", "saw 4", "A ramp from this value to the next, repeated count times (1 to 256), jumping back after each."),
        ("pulse", "pulse 4 25", "Like square with a width: the next value for width % (1 to 99) of each of count cycles."),
        ("stairs", "stairs 5", "Steps from this value to the next in the given number of steps (2 to 256), evenly spaced."),
    ];

    /// <summary>Splits the text after a colon of <c>auto(...)</c> into the value and the shape words (the value of <c>2:-6.5 dB exp 40</c> is <c>-6.5 dB</c>).
    /// The one split: the engine (<c>AutomationShapes.Split</c>) and the hover call it; JavaScript twin: <c>splitShape</c> in web/lib/automation-shapes.mjs.</summary>
    /// <param name="text">The text after the colon.</param>
    /// <param name="value">The value text.</param>
    /// <param name="shape">The shape words, or an empty string.</param>
    public static void Split(string text, out string value, out string shape)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int at = Array.FindIndex(tokens, t => Words.Any(w => w.Word == t));
        value = string.Join(' ', at < 0 ? tokens : tokens[..at]);
        shape = at < 0 ? string.Empty : string.Join(' ', tokens[at..]);
    }

    [GeneratedRegex(@"auto\([^)]*[0-9]\s*:\s*[-+]?[0-9.]+(?:\s*dB)?\s+(?<word>[a-z]*)$")]
    private static partial Regex AfterValue();

    /// <summary>The shape words that fit after the text before the cursor, or null when the cursor is not after a value inside <c>auto(</c>.</summary>
    /// <param name="before">The text of the line before the cursor.</param>
    /// <returns>The matching words, or null.</returns>
    public static IReadOnlyList<(string Word, string Insert, string Doc)>? Completions(string before)
    {
        Match m = AfterValue().Match(before);
        if (!m.Success) return null;
        string typed = m.Groups["word"].Value;
        return [.. Words.Where(w => w.Word.StartsWith(typed, StringComparison.Ordinal))];
    }

    /// <summary>The hover text of a shape word inside an <c>auto(</c> text, or null.</summary>
    /// <param name="line">The line.</param>
    /// <param name="word">The word under the cursor.</param>
    /// <returns>The text or null.</returns>
    public static string? Hover(string line, string word)
    {
        if (!line.Contains("auto(", StringComparison.Ordinal)) return null;
        foreach ((string w, _, string doc) in Words)
        {
            if (w == word && Regex.IsMatch(line, @"[0-9]\s*:\s*[-+]?[0-9.]+(?:\s*dB)?\s+" + Regex.Escape(word) + @"\b")) return $"`{w}`: {doc}";
        }

        return null;
    }
}
