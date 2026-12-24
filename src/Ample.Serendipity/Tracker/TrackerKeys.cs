using System.Collections.Immutable;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>A key with its modifiers, in the names of the browser, which both Studios use.</summary>
/// <param name="Code">The place on the keyboard (<c>KeyZ</c>, <c>Digit2</c>, <c>NumpadDivide</c>), whatever is printed on it.</param>
/// <param name="Key">What it gives (<c>z</c>, <c>é</c>, <c>ArrowUp</c>, a space).</param>
/// <param name="Ctrl">Ctrl, or Command.</param>
/// <param name="Shift">Shift.</param>
/// <param name="Alt">Alt.</param>
public readonly record struct TrackerChord(string Code, string Key, bool Ctrl = false, bool Shift = false, bool Alt = false);

/// <summary>What a key means in the grid.</summary>
/// <param name="Command">The command; empty for none.</param>
/// <param name="Piano">Semitones above the C of the octave, or -1.</param>
/// <param name="Character">The character that is typed in a column, or a zero character.</param>
public readonly record struct TrackerKeyMeaning(string Command, int Piano = -1, char Character = '\0');

/// <summary>A row of the key table.</summary>
/// <param name="Id">The command.</param>
/// <param name="Title">Its name in the settings.</param>
/// <param name="NoteColumn">Whether it works only in the note column.</param>
/// <param name="Keys">The keys of the four schemes; more keys of one scheme with spaces between them.</param>
public sealed record TrackerKeyRow(string Id, string Title, bool NoteColumn, ImmutableArray<string> Keys);

/// <summary>
/// The keys of the pattern grid in four schemes: AMPLE's own and those of OpenMPT, FastTracker 2 and Impulse Tracker. Notes go by the place on the keyboard, commands by what
/// is printed on the key, so both work on every layout. The twin of <c>web/lib/tracker-host/keys.mjs</c>, tested with <c>spec-tests/tracker-ui/keys.json</c>.
/// </summary>
public static partial class TrackerKeys
{
    /// <summary>The names of the schemes, as the setting <c>tracker.keys</c> has them.</summary>
    public static ImmutableArray<string> Schemes { get; } = ["ample", "openmpt", "ft2", "it"];

    /// <summary>Keys that a browser or Windows keeps for itself: no scheme uses one.</summary>
    public static ImmutableArray<string> Forbidden { get; } =
        ["Ctrl+Tab", "Ctrl+Shift+Tab", "Ctrl+W", "Ctrl+Shift+W", "Ctrl+T", "Ctrl+Shift+T", "Ctrl+N", "Ctrl+Shift+N", "F11", "Ctrl+F4", "Alt+F4", "Alt+Tab"];

    // the lower row from Z is an octave, the upper row from Q goes on from the next C
    private static readonly string[] Lower = ["KeyZ", "KeyS", "KeyX", "KeyD", "KeyC", "KeyV", "KeyG", "KeyB", "KeyH", "KeyN", "KeyJ", "KeyM"];
    private static readonly string[] Upper =
        ["KeyQ", "Digit2", "KeyW", "Digit3", "KeyE", "KeyR", "Digit5", "KeyT", "Digit6", "KeyY", "Digit7", "KeyU", "KeyI", "Digit9", "KeyO", "Digit0", "KeyP"];

    /// <summary>The semitones of a piano key above the C of the octave.</summary>
    /// <param name="code">The place on the keyboard.</param>
    /// <returns>0 to 28, or -1.</returns>
    public static int PianoOf(string code)
    {
        int low = Array.IndexOf(Lower, code);
        if (low >= 0) return low;
        int high = Array.IndexOf(Upper, code);
        return high < 0 ? -1 : high + 12;
    }

    /// <summary>What a key means.</summary>
    /// <param name="chord">The key.</param>
    /// <param name="scheme">The scheme.</param>
    /// <param name="column">The column of the cursor.</param>
    /// <param name="own">The person's own keys by command, or null.</param>
    /// <returns>A command, a piano key, a character, or nothing.</returns>
    public static TrackerKeyMeaning Meaning(TrackerChord chord, string scheme, TrackerColumn column, IReadOnlyDictionary<string, string>? own = null)
    {
        foreach (TrackerKeyRow row in Rows)
        {
            if (row.NoteColumn && column != TrackerColumn.Note) continue;
            foreach (string text in KeysOf(row, scheme, own).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Matches(chord, text)) return new TrackerKeyMeaning(row.Id);
            }
        }

        if (chord.Ctrl || chord.Alt) return new TrackerKeyMeaning("");
        if (column == TrackerColumn.Note) return new TrackerKeyMeaning("", chord.Shift ? -1 : PianoOf(chord.Code), chord.Key == "." ? '.' : '\0');
        return new TrackerKeyMeaning("", -1, chord.Key.Length == 1 && chord.Key[0] > ' ' ? chord.Key[0] : '\0');
    }

    /// <summary>Whether the grid keeps a key for itself while it has the focus: the shortcuts of the window skip it then.</summary>
    /// <param name="chord">The key.</param>
    /// <param name="scheme">The scheme.</param>
    /// <param name="column">The column of the cursor.</param>
    /// <param name="own">The person's own keys by command, or null.</param>
    /// <returns>True when the grid does something with it.</returns>
    public static bool Owns(TrackerChord chord, string scheme, TrackerColumn column, IReadOnlyDictionary<string, string>? own = null)
    {
        TrackerKeyMeaning m = Meaning(chord, scheme, column, own);
        return m.Command.Length > 0 || m.Piano >= 0 || m.Character != '\0';
    }

    /// <summary>Whether a text names a key: the modifiers Ctrl, Alt and Shift, each once, and then a sign, F1 to F12 or a name that the table uses.</summary>
    /// <param name="text">The text, such as <c>Ctrl+Up</c>.</param>
    /// <returns>True when it does.</returns>
    public static bool IsKey(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        HashSet<string> seen = new(StringComparer.Ordinal);
        string rest = text;
        for (int plus = rest.IndexOf('+', StringComparison.Ordinal); plus > 0 && rest.Length > plus + 1; plus = rest.IndexOf('+', StringComparison.Ordinal))
        {
            if (rest[..plus] is not ("Ctrl" or "Alt" or "Shift") || !seen.Add(rest[..plus])) return false;
            rest = rest[(plus + 1)..];
        }

        if (rest.Length == 1) return !char.IsWhiteSpace(rest[0]) && !char.IsControl(rest[0]);
        if (rest.Length is 2 or 3 && rest[0] == 'F' && int.TryParse(rest.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out int f)) return f is >= 1 and <= 12;
        return KeyNames.Contains(rest);
    }

    // the names behind the modifiers in the table; made at the first question, when the table is there
    private static HashSet<string> KeyNames => keyNames ??= [.. Rows.SelectMany(r => r.Keys).SelectMany(k => k.Split(' ',
        StringSplitOptions.RemoveEmptyEntries)).Select(Bare).Where(n => n.Length > 1)];

    private static HashSet<string>? keyNames;

    private static string Bare(string key)
    {
        while (key.StartsWith("Ctrl+", StringComparison.Ordinal) || key.StartsWith("Alt+", StringComparison.Ordinal) || key.StartsWith("Shift+", StringComparison.Ordinal))
        {
            key = key[(key.IndexOf('+', StringComparison.Ordinal) + 1)..];
        }

        return key;
    }

    /// <summary>The keys of a command.</summary>
    /// <param name="row">The row of the table.</param>
    /// <param name="scheme">The scheme; an unknown one is <c>ample</c>.</param>
    /// <param name="own">The person's own keys by command, or null.</param>
    /// <returns>The keys, with spaces between them.</returns>
    public static string KeysOf(TrackerKeyRow row, string scheme, IReadOnlyDictionary<string, string>? own = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        return own is not null && own.TryGetValue(row.Id, out string? keys) ? keys : row.Keys[Math.Max(0, Schemes.IndexOf(scheme))];
    }

    /// <summary>Two commands that one key would start.</summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="own">The person's own keys by command, or null.</param>
    /// <returns>A line per clash: the key and both commands.</returns>
    public static IReadOnlyList<string> Clashes(string scheme, IReadOnlyDictionary<string, string>? own = null)
    {
        List<string> found = [];
        Dictionary<string, TrackerKeyRow> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (TrackerKeyRow row in Rows)
        {
            foreach (string text in KeysOf(row, scheme, own).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!seen.TryAdd(text, row)) found.Add($"{text}: {seen[text].Id} and {row.Id}");
            }
        }

        return found;
    }

    /// <summary>Whether a key is the one that a text names (<c>Ctrl+Shift+V</c>, <c>PageUp</c>, <c>^</c>; <c>[Digit1]</c> is a place on the keyboard).</summary>
    /// <param name="chord">The key.</param>
    /// <param name="text">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool Matches(TrackerChord chord, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool ctrl = false, shift = false, alt = false;
        string main = text;
        for (int plus = main.IndexOf('+', StringComparison.Ordinal); plus > 0 && plus < main.Length - 1; plus = main.IndexOf('+', StringComparison.Ordinal))
        {
            string word = main[..plus];
            if (word == "Ctrl") ctrl = true;
            else if (word == "Shift") shift = true;
            else if (word == "Alt") alt = true;
            else return false;
            main = main[(plus + 1)..];
        }

        // a sign without Ctrl or Alt is the character that comes out, however the layout makes it
        if (main.Length == 1 && !ctrl && !alt && !shift && !char.IsLetter(main[0])) return !chord.Ctrl && !chord.Alt && chord.Key == main;
        if (chord.Ctrl != ctrl || chord.Alt != alt || chord.Shift != shift) return false;
        if (main[0] == '[') return main == "[" + chord.Code + "]";
        if (main.Length > 1) return chord.Key == Named(main);
        if (string.Equals(chord.Key, main, StringComparison.OrdinalIgnoreCase)) return true;
        // with Alt some systems give another character: then the place decides
        return chord.Alt && (chord.Code == "Key" + main || chord.Code == "Digit" + main || (main == "-" && chord.Code == "Minus") || (main == "=" && chord.Code == "Equal"));
    }

    private static string Named(string word) => word switch
    {
        "Up" => "ArrowUp",
        "Down" => "ArrowDown",
        "Left" => "ArrowLeft",
        "Right" => "ArrowRight",
        "Space" => " ",
        "Esc" => "Escape",
        _ => word,
    };
}
