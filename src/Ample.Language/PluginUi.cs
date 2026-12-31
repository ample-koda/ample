using System.Globalization;

namespace Ample.Language;

/// <summary>How one parameter of a plugin block is shown, as the <c>ui</c> section says it. Unset parts are null.</summary>
/// <param name="Kind">knob, fader, toggle, rotary or wave.</param>
/// <param name="Style">standard or alt.</param>
/// <param name="Label">The caption.</param>
/// <param name="Min">The lowest value that can be set.</param>
/// <param name="Max">The highest value that can be set.</param>
/// <param name="Scale">The size of the control, from <see cref="PluginUi.MinScale"/> to <see cref="PluginUi.MaxScale"/> (1 is the normal size).</param>
/// <param name="Group">The title of the group the control is shown under.</param>
/// <param name="Color">The tint of the lit parts: a name from <see cref="PluginUi.Palette"/> or "#RRGGBB" in quotes.</param>
/// <param name="Reset">True for the word <c>default</c>: what the layers below say about this parameter is dropped.</param>
public sealed record UiSpec(
    string? Kind = null, string? Style = null, string? Label = null, double? Min = null, double? Max = null,
    double? Scale = null, string? Group = null, string? Color = null, bool Reset = false);

/// <summary>
/// The <c>ui</c> section of a plugin block, one line per parameter: <c>decay fader alt label "Decay time" min 0.5 max 5</c>. The words can come in any order:
/// a kind (knob, fader, toggle, rotary, wave), a style (standard, alt), <c>label "text"</c>, <c>group "text"</c>, <c>scale N</c>,
/// <c>color name</c>, <c>default</c> (drops what the layers below say), <c>min N</c>, <c>max N</c>. A line that cannot be used is
/// reported as a warning and the plugin's own choice is used.
/// </summary>
public static class PluginUi
{
    /// <summary>The smallest size a control can be given.</summary>
    public const double MinScale = 0.75;

    /// <summary>The largest size a control can be given.</summary>
    public const double MaxScale = 1.5;

    /// <summary>The named tints a control can have (the lit parts: the arc, the fill, the glow); #RRGGBB is accepted too.</summary>
    public static readonly IReadOnlyDictionary<string, (byte R, byte G, byte B)> Palette = new Dictionary<string, (byte, byte, byte)>(StringComparer.Ordinal)
    {
        ["pink"] = (0xFF, 0x4F, 0xB8),
        ["cyan"] = (0x2D, 0xE2, 0xFF),
        ["violet"] = (0xA8, 0x7B, 0xFF),
        ["amber"] = (0xFF, 0xB3, 0x47),
        ["green"] = (0x5B, 0xE5, 0x9A),
        ["red"] = (0xFF, 0x5C, 0x5C),
        ["blue"] = (0x5B, 0x9B, 0xFF),
        ["white"] = (0xF4, 0xEC, 0xFF),
    };

    /// <summary>The kinds a control can have.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["knob", "fader", "toggle", "rotary", "wave"];

    /// <summary>The kind for a name, with the old names slider and choice turned into fader and rotary.</summary>
    /// <param name="text">What was written.</param>
    /// <returns>The kind, or null when it is not one.</returns>
    public static string? KindOf(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "knob" => "knob",
        "fader" or "slider" => "fader",
        "toggle" => "toggle",
        "rotary" or "choice" => "rotary",
        "wave" or "waveform" => "wave",
        _ => null,
    };

    /// <summary>Whether a kind can show the parameter: rotary and wave need two or more choices, a toggle needs two values, a knob and a fader need a range.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="p">The parameter.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(string kind, PluginSchemaParam p)
    {
        ArgumentNullException.ThrowIfNull(p);
        bool choices = p.Labels is { Count: >= 2 };
        return kind switch
        {
            "rotary" or "wave" => choices,
            "toggle" => choices ? p.Labels!.Count == 2 : p.Min == 0 && p.Max == 1 && (p.Step is null || p.Step == 1),
            "knob" or "fader" => !choices || p.Labels!.Count > 2,
            _ => false,
        };
    }

    /// <summary>The colour a tint stands for.</summary>
    /// <param name="text">A name of the palette or #RRGGBB.</param>
    /// <param name="rgb">The colour.</param>
    /// <returns>True when it was understood.</returns>
    public static bool TryColor(string? text, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        if (text is null) return false;
        string t = text.Trim().Trim('"').ToLowerInvariant();
        if (Palette.TryGetValue(t, out rgb)) return true;
        if (t.Length != 7 || t[0] != '#' || !int.TryParse(t.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v)) return false;
        rgb = ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    /// <summary>Reads the value of one line of the section.</summary>
    /// <param name="text">What follows the parameter name.</param>
    /// <param name="problem">What was not understood (the first word or value that did not fit), or null.</param>
    /// <returns>What could be read; the words that were not understood are left out.</returns>
    public static UiSpec Parse(string text, out string? problem)
    {
        problem = null;
        string? kind = null, style = null, label = null, group = null, color = null;
        bool reset = false;
        double? min = null, max = null, scale = null;
        List<string> words = Split(text);
        for (int i = 0; i < words.Count; i++)
        {
            string w = words[i];
            string lower = w.ToLowerInvariant();
            if (KindOf(lower) is { } k && !w.StartsWith('"')) kind = k;
            else if (lower is "standard" or "alt") style = lower;
            else if (lower is "default" or "initial") reset = true;
            else if (lower is "label" && i + 1 < words.Count) label = words[++i].Trim('"');
            else if (lower is "group" && i + 1 < words.Count) group = words[++i].Trim('"');
            else if (lower is "color" or "colour" && i + 1 < words.Count && TryColor(words[i + 1], out _)) color = words[++i].Trim('"').ToLowerInvariant();
            else if (lower is "scale" && i + 1 < words.Count && double.TryParse(words[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
            {
                i++;
                scale = size;
            }
            else if (lower is "min" or "max" && i + 1 < words.Count && double.TryParse(words[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
            {
                i++;
                if (lower == "min") min = n;
                else max = n;
            }
            else if (lower is "color" or "colour" && i + 1 < words.Count) problem ??= "color " + words[++i];
            else problem ??= w;
        }

        return new UiSpec(kind, style, label, min, max, scale, group, color, reset);
    }

    /// <summary>The problem a line has for one parameter: a word that is not understood, or a kind that does not fit its values; null when it is fine.</summary>
    /// <param name="p">The parameter.</param>
    /// <param name="text">The value of the line.</param>
    /// <returns>The message, or null.</returns>
    public static string? Problem(PluginSchemaParam p, string text)
    {
        ArgumentNullException.ThrowIfNull(p);
        UiSpec spec = Parse(text, out string? bad);
        if (bad is not null)
        {
            string colors = string.Join("/", Palette.Keys);
            return $"'{bad}' is not understood (a kind: {string.Join(", ", Kinds)}; a style: standard, alt; label \"text\"; group \"text\"; "
                + $"scale N; default; color {colors} or \"#RRGGBB\" in quotes; min N; max N).";
        }
        if (spec.Kind is { } kind && !Fits(kind, p)) return $"{kind} does not fit the values of {p.Name}.";
        if (spec.Min is { } lo && spec.Max is { } hi && lo >= hi) return "min must be lower than max.";
        if (spec.Scale is { } size && (size < MinScale || size > MaxScale)) return string.Create(CultureInfo.InvariantCulture, $"scale is limited to {MinScale} to {MaxScale}.");
        return null;
    }

    /// <summary>Puts a layer on top of another: what the upper one says wins per field; <c>default</c> drops the lower one.</summary>
    /// <param name="below">The layer below, or null.</param>
    /// <param name="above">The layer on top.</param>
    /// <returns>The two together.</returns>
    public static UiSpec Merge(UiSpec? below, UiSpec above)
    {
        ArgumentNullException.ThrowIfNull(above);
        if (below is null || above.Reset) return above with { Reset = false };
        return new UiSpec(above.Kind ?? below.Kind, above.Style ?? below.Style, above.Label ?? below.Label, above.Min ?? below.Min,
            above.Max ?? below.Max, above.Scale ?? below.Scale, above.Group ?? below.Group, above.Color ?? below.Color);
    }

    /// <summary>Writes, changes or removes the words of one parameter in the <c>ui "id" { ... }</c> line of a song.</summary>
    /// <param name="text">The song.</param>
    /// <param name="id">The plugin id.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="words">The words, or null to take the parameter out (the line goes with its last parameter).</param>
    /// <returns>The new text.</returns>
    public static string WithSongLine(string text, string id, string parameter, string? words)
    {
        ArgumentNullException.ThrowIfNull(text);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        int at = lines.FindIndex(l => LineId(l.Trim(), out string found, out _) && found == id);
        List<(string Name, string Words)> items = [];
        if (at >= 0)
        {
            LineId(lines[at].Trim(), out _, out string inside);
            foreach (string part in SplitLines(inside))
            {
                string t = part.Trim();
                int space = t.IndexOfAny([' ', '\t']);
                if (t.Length > 0) items.Add((space < 0 ? t : t[..space], space < 0 ? string.Empty : t[(space + 1)..].Trim()));
            }
        }

        int i = items.FindIndex(x => x.Name == parameter);
        if (words is null)
        {
            if (i >= 0) items.RemoveAt(i);
        }
        else if (i >= 0)
        {
            items[i] = (parameter, words);
        }
        else
        {
            items.Add((parameter, words));
        }

        string made = "ui \"" + id + "\" { " + string.Join("; ", items.Select(x => (x.Name + " " + x.Words).TrimEnd())) + " }";
        if (at >= 0)
        {
            if (items.Count == 0) lines.RemoveAt(at);
            else lines[at] = made;
        }
        else if (items.Count > 0)
        {
            int head = lines.FindIndex(l => l.TrimStart().StartsWith("composition", StringComparison.Ordinal) || l.TrimStart().StartsWith("project", StringComparison.Ordinal));
            if (head < 0) return text;
            int end = head;
            while (end < lines.Count - 1 && !lines[end].TrimEnd().EndsWith('}')) end++;
            lines.Insert(end + 1, made);
        }

        return string.Join(newline, lines);
    }

    private static bool LineId(string line, out string id, out string inside)
    {
        id = inside = string.Empty;
        if (!line.StartsWith("ui ", StringComparison.Ordinal) || !line.EndsWith('}')) return false;
        int open = line.IndexOf('"', StringComparison.Ordinal), length = open < 0 ? -1 : Statements.QuotedLength(line[open..]);
        int close = length < 0 ? -1 : open + length - 1, brace = line.IndexOf('{', Math.Max(0, close));
        if (open < 0 || close < 0 || brace < close) return false;
        id = line[(open + 1)..close];
        inside = line[(brace + 1)..^1];
        return true;
    }

    /// <summary>Cuts the inside of a song's ui line into one text per parameter (at each semicolon outside quotes).</summary>
    /// <param name="text">The inside of the braces.</param>
    /// <returns>The texts.</returns>
    public static List<string> SplitLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> parts = [];
        bool quoted = false;
        int from = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (Quotes.EscapeFrom4(text, ref i, quoted)) continue;
            if (text[i] == '"') quoted = !quoted;
            else if (text[i] == ';' && !quoted)
            {
                parts.Add(text[from..i]);
                from = i + 1;
            }
        }

        parts.Add(text[from..]);
        return parts;
    }

    private static List<string> Split(string text)
    {
        List<string> words = [];
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            int start = i;
            if (text[i] == '"')
            {
                // a ui line is a line of the song, as the ui of a component (ComponentUi): the text is walked by the one rule
                int length = Statements.QuotedLength(text[i..]);
                i = length < 0 ? text.Length : i + length;
            }
            else
            {
                while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            }

            words.Add(text[start..i]);
        }

        return words;
    }
}
