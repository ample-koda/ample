namespace Ample.Language;

/// <summary>
/// The <c>choke</c> text of a drums or drum-voice block: rules separated by ;, each the voice that is cut, a colon and the voices that cut it
/// (<c>open:hat,pedal; crash:crash</c>). The keyword <c>self</c> after the colon names the voice of its rule (<c>crash: self</c> is <c>crash:crash</c>).
/// A block may write several <c>choke</c> lines, one rule each; the parser joins them with "; " in their order.
/// </summary>
public static class DrumChoke
{
    /// <summary>The keyword after a colon that names the voice of its rule.</summary>
    public const string Self = "self";

    /// <summary>The block types whose <c>choke</c> is this text (and may be written on several lines).</summary>
    public static bool HasRules(string type) => type is "drums" or "drum-voice";

    /// <summary>One rule: the voice that is cut (lower case), the voices that cut it (lower case, <c>self</c> read as the voice), and whether it has a colon.</summary>
    /// <param name="Voice">The voice that is cut.</param>
    /// <param name="Closers">The voices that cut it.</param>
    /// <param name="HasColon">Whether the rule has a colon (a rule without one is refused by the build).</param>
    public readonly record struct Rule(string Voice, string[] Closers, bool HasColon);

    /// <summary>
    /// The rules of a choke text, in their order: quotes around the whole text, spaces after : and , and the case of the names do not matter; <c>self</c> after
    /// the colon is the voice of the rule. Every reader of the rules (the build, the kit pass, the Studio) reads them here.
    /// </summary>
    /// <param name="text">The text as written, quoted or not.</param>
    /// <returns>The rules.</returns>
    public static IReadOnlyList<Rule> Rules(string? text)
    {
        List<Rule> rules = [];
        foreach (string rule in (text ?? string.Empty).Trim().Trim('"').Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            string voice = (colon < 0 ? rule : rule[..colon]).Trim().ToLowerInvariant();
            string[] closers = colon < 0 ? [] : [.. rule[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(c => c.ToLowerInvariant()).Select(c => c == Self ? voice : c)];
            rules.Add(new Rule(voice, closers, colon >= 0));
        }

        return rules;
    }

    /// <summary>Why the language refuses a choke text: <c>self</c> where a voice that is cut belongs (<c>self:hat</c>, <c>choke self</c>); null when it reads.</summary>
    /// <param name="text">The text as written.</param>
    /// <returns>The message, or null.</returns>
    public static string? SelfError(string? text)
    {
        foreach (string rule in (text ?? string.Empty).Trim().Trim('"').Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            string voice = (colon < 0 ? rule : rule[..colon]).Trim();
            if (string.Equals(voice, Self, StringComparison.OrdinalIgnoreCase))
            {
                return $"self names the voice of its rule, after the colon: write the voice first, as in crash: self (found \"{rule}\").";
            }
        }

        return null;
    }

    /// <summary>The voices that have a rule in a choke text, lower case, in their order (a voice given twice is there twice).</summary>
    /// <param name="text">The text as written.</param>
    public static IEnumerable<string> Voices(string? text) => Rules(text).Where(r => r.HasColon).Select(r => r.Voice);

    /// <summary>The longest choke fade, in ms.</summary>
    public const double MaxFadeMs = 1000;

    /// <summary>Reads <c>choke-fade</c>: a number of ms from 0 to 1000 (<c>12 ms</c>, <c>12</c>); null when nothing is written.</summary>
    /// <param name="written">The value as written, or null.</param>
    /// <param name="ms">The fade, or null for the default (the off_time of an SFZ kit, else 7 ms).</param>
    /// <param name="error">Why the value is refused, or null.</param>
    /// <returns>Whether the value is taken.</returns>
    public static bool TryFade(string? written, out double? ms, out string? error)
    {
        string text = (written ?? string.Empty).Trim().Trim('"').Trim();
        ms = null;
        error = null;
        if (text.Length == 0) return true;
        string number = text.EndsWith("ms", StringComparison.OrdinalIgnoreCase) ? text[..^2].TrimEnd() : text;
        if (!double.TryParse(number, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double v)
            || !double.IsFinite(v) || v > MaxFadeMs)
        {
            error = $"choke-fade {text} is not 0 to {MaxFadeMs} ms";
            return false;
        }

        ms = v;
        return true;
    }

    /// <summary>
    /// The choke text without the names a voice gives itself (<c>crash:crash,ride</c> and <c>crash: self, ride</c> become <c>crash:ride</c>); a rule left with no closer goes,
    /// a rule without a colon stays (the build reports it). The same text when nothing is left out; <c>""</c> when no rule is left.
    /// </summary>
    /// <param name="value">The value as written, quoted or not.</param>
    /// <returns>The value without self names.</returns>
    public static string WithoutSelf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string trimmed = value.Trim();
        bool quoted = trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"';
        string text = trimmed.Trim('"');
        bool changed = false;
        List<string> kept = [];
        foreach (string rule in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = rule.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                kept.Add(rule);
                continue;
            }

            string voice = rule[..colon].Trim();
            string[] closers = rule[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] others = [.. closers.Where(c => !string.Equals(c, voice, StringComparison.OrdinalIgnoreCase) && !string.Equals(c, Self, StringComparison.OrdinalIgnoreCase))];
            if (others.Length == closers.Length)
            {
                kept.Add(rule);
                continue;
            }

            changed = true;
            if (others.Length > 0) kept.Add(voice + ":" + string.Join(',', others));
        }

        if (!changed) return value;
        string joined = string.Join("; ", kept);
        return joined.Length == 0 ? "\"\"" : quoted ? "\"" + joined + "\"" : joined;
    }
}
