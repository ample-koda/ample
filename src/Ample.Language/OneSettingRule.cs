namespace Ample.Language;

/// <summary>
/// One setting per line: a block line is a name and one value. A value that goes on with the name of another setting of the same block
/// (<c>direction in start 0s length 1.5s</c>) is one long value that the renderer reads as something else, so the check refuses it and offers a split.
/// One function for every template; sections are not covered because a section may hold its options on one line.
/// </summary>
internal static class OneSettingRule
{
    /// <summary>Text parameters that hold one value (a position, a length, a number written as text); every other text parameter is free text.</summary>
    internal static readonly IReadOnlySet<string> SingleValueText = new HashSet<string>(StringComparer.Ordinal)
    {
        "fade.start", "fade.length", "crossfade.start", "crossfade.length", "silence.length", "trim.fadein", "trim.fadeout", "stretch.speed",
        "map.in_low", "map.in_high", "map.out_low", "map.out_high", "fire.threshold", "fire.velocity",
    };

    /// <summary>Gets whether the rule reads this parameter: a choice, a number or a seed, or a text that holds one value. File, sample set, pattern, list and free text are exempt.</summary>
    /// <param name="template">The block type.</param>
    /// <param name="spec">The parameter.</param>
    /// <returns>True when a second setting in the value is an error.</returns>
    internal static bool Applies(string template, TemplateParameterSpec spec)
    {
        if (spec.Multiline || spec.Kind is "file" or "sampleset" or "pattern" or "voicemap" or "channels") return false;
        if (spec.Options is { Count: > 0 } || spec.Type == "number" || spec.Kind is "choice" or "combo" or "engine" or "number" or "seed") return true;
        return SingleValueText.Contains(template + "." + spec.Name);
    }

    /// <summary>Finds the split of a value.</summary>
    /// <param name="value">The value after the name.</param>
    /// <param name="names">The names of the settings of the block.</param>
    /// <returns>Null when the value is one setting; otherwise the value of the first setting and the later settings as name and value (a name without a value gives an empty value).</returns>
    internal static (string First, IReadOnlyList<(string Name, string Value)> Later)? Split(string value, IReadOnlyCollection<string> names)
    {
        string[] words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words.Any(w => w.Contains('"', StringComparison.Ordinal))) return null;
        int at = Array.FindIndex(words, 1, w => names.Contains(w));
        if (at < 0) return null;
        List<(string, string)> rest = [];
        for (int i = at; i < words.Length;)
        {
            int next = Array.FindIndex(words, i + 1, w => names.Contains(w));
            if (next < 0) next = words.Length;
            rest.Add((words[i], string.Join(' ', words[(i + 1)..next])));
            i = next;
        }

        return (string.Join(' ', words[..at]), rest);
    }

    /// <summary>The text that replaces the value: the first value, then every later setting on a line of its own.</summary>
    /// <param name="value">The value after the name.</param>
    /// <param name="names">The names of the settings of the block.</param>
    /// <param name="indent">The indent of the line.</param>
    /// <returns>The text, or null when there is no split or a setting would have no value.</returns>
    internal static string? FixText(string value, IReadOnlyCollection<string> names, string indent)
    {
        if (Split(value, names) is not { } split || split.Later.Any(r => r.Value.Length == 0)) return null;
        return split.First + string.Concat(split.Later.Select(r => "\n" + indent + r.Name + " " + r.Value));
    }
}
