using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Where the caret is inside a call of the note language: the call, the argument, its name when written as name=, the text so far and the names used.</summary>
/// <param name="Call">The call.</param>
/// <param name="Piped">Whether it follows a |>.</param>
/// <param name="Index">The argument (0 first).</param>
/// <param name="Named">The name of a name= argument, or null.</param>
/// <param name="ValueText">The text of the value so far.</param>
/// <param name="InString">Whether the caret is inside a quoted string.</param>
/// <param name="Used">The names written as name= so far.</param>
public sealed record NoteCallContext(string Call, bool Piped, int Index, string? Named, string ValueText, bool InString, IReadOnlySet<string> Used);

/// <summary>
/// The typed completion of the note language in the source editor (plan/native-studio-gaps.md I12, the twin of <c>callContext</c>, <c>activeParam</c> and
/// <c>typedCompletion</c> in <c>web/lib/note-typed.mjs</c>): the values of the type of the argument being typed (the scales of a ScaleMode, note names for a pitch,
/// durations, intervals, the options of a choice) and the names of the arguments not given yet, from the catalogue of the operators.
/// </summary>
public static class NoteTypedCompletion
{
    private static readonly (string Label, string Detail)[] Durations =
    [
        ("0.25beat", "a sixteenth"), ("0.5beat", "an eighth"), ("1beat", "a quarter"), ("2beats", "a half"), ("1bar", "one bar"), ("2bars", "two bars"),
        ("250ms", "a quarter of a second"), ("1s", "one second"),
    ];

    private static readonly (string Label, string Detail)[] Intervals =
    [
        ("+7st", "a fifth up"), ("+12st", "an octave up"), ("-12st", "an octave down"), ("+5st", "a fourth up"), ("+4st", "a major third up"), ("+3st", "a minor third up"),
        ("-1oct", "one octave down"), ("+2st", "a whole tone up"),
    ];

    private static readonly (string Label, string Detail)[] Windows =
    [
        ("1..5", "bars 1 to 4"), ("1..=4", "bars 1 to 4, including 4"), ("bars(1..5)", "bar positions"), ("beats(1..9)", "beat positions"), ("time(0s..2s)", "seconds"),
    ];

    /// <summary>The call the end of a text is inside, or null.</summary>
    /// <param name="before">The text before the caret.</param>
    public static NoteCallContext? Context(string before)
    {
        ArgumentNullException.ThrowIfNull(before);
        List<(string Name, int ArgStart, int Index, int Open, bool Piped)> stack = [];
        bool inString = false;
        for (int i = 0; i < before.Length; i++)
        {
            char c = before[i];
            // quotes-ok: the note language has no escape: a text ends at the next quote
            if (c == '"') { inString = !inString; continue; }
            if (inString) continue;
            if (c == '#' && !(i > 0 && char.IsAsciiLetterOrDigit(before[i - 1])))
            {
                int eol = before.IndexOf('\n', i);
                if (eol < 0) return null;
                i = eol;
                continue;
            }

            if (c == '(')
            {
                int s = i;
                while (s > 0 && (char.IsAsciiLetterOrDigit(before[s - 1]) || before[s - 1] is '_' or '-')) s--;
                bool piped = before[..s].TrimEnd().EndsWith("|>", StringComparison.Ordinal);
                stack.Add((before[s..i], i + 1, 0, i, piped));
            }
            else if (c == ')' && stack.Count > 0)
            {
                stack.RemoveAt(stack.Count - 1);
            }
            else if (c == ',' && stack.Count > 0)
            {
                (string name, _, int index, int open, bool piped) = stack[^1];
                stack[^1] = (name, i + 1, index + 1, open, piped);
            }
        }

        if (stack.Count == 0 || stack[^1].Name.Length == 0) return null;
        (string call, int argStart, int at, int opened, bool pipe) = stack[^1];
        string argText = before[argStart..];
        string? named = null;
        string value = argText.TrimStart();
        int eq = value.IndexOf('=', StringComparison.Ordinal);
        if (eq > 0 && char.IsAsciiLetter(value[0]) && value[..eq].TrimEnd().All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-'))
        {
            named = value[..eq].TrimEnd();
            value = value[(eq + 1)..].TrimStart();
        }

        HashSet<string> used = new(StringComparer.Ordinal);
        string inside = before[(opened + 1)..];
        for (int i = 0; i < inside.Length; i++)
        {
            if (inside[i] != '=' || i == 0) continue;
            int end = i;
            while (end > 0 && inside[end - 1] == ' ') end--;
            int start = end;
            while (start > 0 && (char.IsAsciiLetterOrDigit(inside[start - 1]) || inside[start - 1] is '_' or '-')) start--;
            if (start < end && char.IsAsciiLetter(inside[start]) && (start == 0 || inside[start - 1] is '(' or ',' or ' ')) used.Add(inside[start..end]);
        }

        return new NoteCallContext(call, pipe, at, named, value, inString, used);
    }

    /// <summary>The parameter the caret is in (by name when written as name=, else by position; a Values parameter takes every later position).</summary>
    /// <param name="context">The call.</param>
    public static NoteParam? ActiveParam(NoteCallContext? context)
    {
        if (context is null || !NoteCatalog.Signatures.TryGetValue(context.Call, out NoteSignature? sig)) return null;
        if (context.Named is { } name) return sig.Params.FirstOrDefault(p => p.Name == name);
        int skip = context.Piped && sig.Kind == "helper" && sig.Receiver == "Notes" ? 1 : 0;
        int valuesAt = sig.Params.ToList().FindIndex(p => p.Type == "Values");
        if (valuesAt >= 0 && context.Index + skip >= valuesAt) return sig.Params[valuesAt];
        int at = context.Index + skip;
        return at < sig.Params.Count ? sig.Params[at] : null;
    }

    /// <summary>The completion at the end of a text: the values of the type of the argument, or the names not given yet; null when it is not a typed place.</summary>
    /// <param name="before">The text before the caret.</param>
    public static (string Word, IReadOnlyList<(string Label, string Detail)> Items)? At(string before)
    {
        NoteCallContext? context = Context(before ?? string.Empty);
        if (context is null || !NoteCatalog.Signatures.TryGetValue(context.Call, out NoteSignature? sig)) return null;
        NoteParam? param = ActiveParam(context);
        if (param?.Type is "RandomSource" or "Notes" or "Text" or "Identifier") return null;
        if (context.InString)
        {
            // only a string of chords has words of its own
            if (param?.Type != "Chords") return null;
            string chord = LastWord(context.ValueText, c => char.IsAsciiLetterOrDigit(c) || c is '#' or '/');
            return (chord, [.. ValueItems(param).Where(i => i.Label.StartsWith(chord, StringComparison.OrdinalIgnoreCase))]);
        }

        string word = LastWord(context.ValueText, c => char.IsAsciiLetterOrDigit(c) || c is '#' or '+' or '.' or '%' or '-');
        List<(string Label, string Detail)> items = param is null ? [] : [.. ValueItems(param)];
        if (context.Named is null && context.ValueText.Trim().Length == 0)
        {
            bool skipFirst = context.Piped && sig.Kind == "helper" && sig.Receiver == "Notes";
            items.AddRange(sig.Params
                .Where((p, i) => !(skipFirst && i == 0) && !context.Used.Contains(p.Name) && p.Type != "Values")
                .Select(p => (p.Name + "=", TypeText(p) + (p.Default is { } d ? " = " + d : string.Empty) + (p.Required ? " (required)" : string.Empty))));
        }

        return (word, [.. items.Where(i => i.Label.StartsWith(word, StringComparison.OrdinalIgnoreCase))]);
    }

    /// <summary>The type of a parameter as a signature writes it: Range&lt;Pitch&gt;, Values…, else its name.</summary>
    /// <param name="param">The parameter.</param>
    public static string TypeText(NoteParam param)
    {
        ArgumentNullException.ThrowIfNull(param);
        if (param.Type == "Range" && param.Of is { } of) return "Range<" + of + ">";
        return param.Type == "Values" ? "Values..." : param.Type;
    }

    private static string LastWord(string text, Func<char, bool> belongs)
    {
        int start = text.Length;
        while (start > 0 && belongs(text[start - 1])) start--;
        return text[start..];
    }

    private static IEnumerable<(string Label, string Detail)> ValueItems(NoteParam param)
    {
        NoteCatalog.Types.TryGetValue(param.Type, out NoteTypeInfo? type);
        switch (type?.Kind)
        {
            case "vocabulary":
                return type.Values.Select(v => (v, type.Name == "ScaleMode" ? param.Type + ": a scale" : param.Type));
            case "refined":
                List<(string, string)> refined = [];
                if (type.NoteNames)
                {
                    refined.AddRange([("C2", "Pitch: note name, 36"), ("C3", "Pitch: note name, 48"), ("C4", "Pitch: note name, 60"), ("A4", "Pitch: note name, 69")]);
                    refined.AddRange(new[] { "36", "48", "60" }.Select(v => (v, "Pitch: MIDI number")));
                }

                refined.AddRange(type.Suggest.Select(v => (v, $"{param.Type} ({type.Doc})")));
                if (type.Percent) refined.Add(("25%", "Probability: 0.25"));
                return refined;
            case "quantity":
                return type.Name == "Interval"
                    ? Intervals.Select(i => (i.Label, "Interval: " + i.Detail))
                    : type.Name == "Time"
                        ? Durations.Where(d => d.Label.EndsWith('s')).Select(d => (d.Label, "Time: " + d.Detail))
                        : Durations.Where(d => !d.Label.EndsWith("ms", StringComparison.Ordinal) && !(d.Label.EndsWith('s') && char.IsAsciiDigit(d.Label[^2])))
                            .Select(d => (d.Label, "Length: " + d.Detail));
            case "union":
                return Durations.Select(d => (d.Label, "Duration: " + d.Detail));
            case "choice":
                return (param.Options ?? []).Select(v => (v, param.Name + ": " + v));
            case "window":
                return Windows.Select(w => (w.Label, "Window: " + w.Detail));
            case "range":
                return param.Of switch
                {
                    "Pitch" => [("48..=72", "Range<Pitch>: C3 to C5")],
                    "Velocity" => [("60..=100", "Range<Velocity>")],
                    _ => [("-5..=5", "Range: from..=to")],
                };
            case "vocabulary-list":
                return new[] { "Am", "F", "C", "G7", "Dm", "Em", "Cmaj7", "F#m7b5" }.Select(v => (v, "Chord symbol"));
            default:
                return [];
        }
    }
}
