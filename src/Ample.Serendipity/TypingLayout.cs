namespace Ample.Serendipity;

/// <summary>
/// The notes on the keys of the computer keyboard, by the place of the key (its scan code) and not by its letter, so the piano has the same shape on a qwerty,
/// azerty and qwertz keyboard. The web Studio has the same tables (web/lib/typing-layout.mjs); spec-tests/nectar/typing-layout.json holds what both must say, with the
/// names the browser gives the places (<c>KeyZ</c>). No WPF here.
/// </summary>
public static class TypingLayout
{
    /// <summary>The lower row from Z, and the row of Q an octave higher.</summary>
    public const string TwoRows = "two-rows";

    /// <summary>One row: A is the first C, on to P.</summary>
    public const string OneRow = "one-row";

    // the place of a key: its name in a browser, its scan code (set 1) and the letter on a qwerty keyboard
    private static readonly (string Name, int Scan, char Letter)[] Places =
    [
        ("KeyZ", 0x2C, 'Z'), ("KeyX", 0x2D, 'X'), ("KeyC", 0x2E, 'C'), ("KeyV", 0x2F, 'V'), ("KeyB", 0x30, 'B'), ("KeyN", 0x31, 'N'), ("KeyM", 0x32, 'M'),
        ("KeyA", 0x1E, 'A'), ("KeyS", 0x1F, 'S'), ("KeyD", 0x20, 'D'), ("KeyF", 0x21, 'F'), ("KeyG", 0x22, 'G'), ("KeyH", 0x23, 'H'), ("KeyJ", 0x24, 'J'),
        ("KeyK", 0x25, 'K'), ("KeyL", 0x26, 'L'),
        ("KeyQ", 0x10, 'Q'), ("KeyW", 0x11, 'W'), ("KeyE", 0x12, 'E'), ("KeyR", 0x13, 'R'), ("KeyT", 0x14, 'T'), ("KeyY", 0x15, 'Y'), ("KeyU", 0x16, 'U'),
        ("KeyI", 0x17, 'I'), ("KeyO", 0x18, 'O'), ("KeyP", 0x19, 'P'),
        ("Digit2", 0x03, '2'), ("Digit3", 0x04, '3'), ("Digit5", 0x06, '5'), ("Digit6", 0x07, '6'), ("Digit7", 0x08, '7'), ("Digit9", 0x0A, '9'), ("Digit0", 0x0B, '0'),
    ];

    private static readonly string[] Lower = ["KeyZ", "KeyS", "KeyX", "KeyD", "KeyC", "KeyV", "KeyG", "KeyB", "KeyH", "KeyN", "KeyJ", "KeyM"];

    private static readonly string[] Upper =
        ["KeyQ", "Digit2", "KeyW", "Digit3", "KeyE", "KeyR", "Digit5", "KeyT", "Digit6", "KeyY", "Digit7", "KeyU", "KeyI", "Digit9", "KeyO", "Digit0", "KeyP"];

    private static readonly string[] Single =
        ["KeyA", "KeyW", "KeyS", "KeyE", "KeyD", "KeyF", "KeyT", "KeyG", "KeyY", "KeyH", "KeyU", "KeyJ", "KeyK", "KeyO", "KeyL", "KeyP"];

    private const int BracketLeft = 0x1A, BracketRight = 0x1B;

    /// <summary>One key of a layout.</summary>
    /// <param name="Place">The name of the place.</param>
    /// <param name="Offset">The semitones above the first C.</param>
    /// <param name="Scan">The scan code.</param>
    /// <param name="Letter">The letter of a qwerty keyboard.</param>
    public readonly record struct TypingKey(string Place, int Offset, int Scan, char Letter)
    {
        /// <summary>Gets a value indicating whether the key is of the row that begins an octave higher.</summary>
        public bool High => Offset >= 12;
    }

    /// <summary>The keys of a layout; an unknown name is two rows.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The keys, from low to high.</returns>
    public static IReadOnlyList<TypingKey> Keys(string? layout) => layout == OneRow ? OneRowKeys : TwoRowKeys;

    private static readonly IReadOnlyList<TypingKey> TwoRowKeys = [.. Row(Lower, 0), .. Row(Upper, 12)];
    private static readonly IReadOnlyList<TypingKey> OneRowKeys = [.. Row(Single, 0)];

    /// <summary>The first C at or above a pitch: where the letters begin on a keyboard that shows its keys from there.</summary>
    /// <param name="first">The first pitch shown.</param>
    /// <returns>The pitch.</returns>
    public static int FirstC(int first) => (int)Math.Ceiling(first / 12.0) * 12;

    /// <summary>The pitch a key plays.</summary>
    /// <param name="scan">The scan code of the key.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="first">The first pitch shown.</param>
    /// <returns>The pitch, or null for a key that plays nothing or lies above 127.</returns>
    public static int? Pitch(int scan, string? layout, int first)
    {
        foreach (TypingKey key in Keys(layout))
        {
            if (key.Scan == scan) return FirstC(first) + key.Offset is var pitch and <= 127 ? pitch : null;
        }

        return null;
    }

    /// <summary>Whether a key moves the keyboard an octave: the two keys right of P.</summary>
    /// <param name="scan">The scan code.</param>
    /// <returns>-1, 1 or 0.</returns>
    public static int OctaveStep(int scan) => scan == BracketLeft ? -1 : scan == BracketRight ? 1 : 0;

    /// <summary>Which keys play, in the letters of the keyboard of now: "Z to M and Q to P" on a qwerty keyboard, "W to comma and A to P" on a Belgian one.</summary>
    /// <param name="layout">The layout.</param>
    /// <param name="letterAt">Gives the letter at a scan code, with that of a qwerty keyboard for a key without one.</param>
    /// <returns>The words.</returns>
    public static string RowsText(string? layout, Func<int, char, char> letterAt)
    {
        ArgumentNullException.ThrowIfNull(letterAt);
        string Of(string[] row) => $"{At(row[0])} to {At(row[^1])}";
        string At(string place) => Places.Where(p => p.Name == place).Select(p => Word(letterAt(p.Scan, p.Letter))).First();
        return layout == OneRow ? Of(Single) : $"{Of(Lower)} and {Of(Upper)}";
    }

    /// <summary>The two keys that move the octave, in the letters of the keyboard of now: "[ or ]", "^ or $" on a Belgian one.</summary>
    /// <param name="letterAt">Gives the letter at a scan code, with that of a qwerty keyboard for a key without one.</param>
    /// <returns>The words.</returns>
    public static string OctaveKeysText(Func<int, char, char> letterAt)
    {
        ArgumentNullException.ThrowIfNull(letterAt);
        return $"{Word(letterAt(BracketLeft, '['))} or {Word(letterAt(BracketRight, ']'))}";
    }

    // a mark that reads as one of the sentence gets its name
    private static string Word(char letter) => letter switch
    {
        ',' => "comma",
        '.' => "period",
        ';' => "semicolon",
        ':' => "colon",
        _ => letter.ToString(),
    };

    /// <summary>The scan code of a place, or null for a place no layout has.</summary>
    /// <param name="place">The name the browser gives it (<c>KeyZ</c>).</param>
    /// <returns>The scan code.</returns>
    public static int? ScanOf(string place) => Places.Where(p => p.Name == place).Select(p => (int?)p.Scan).FirstOrDefault();

    private static IEnumerable<TypingKey> Row(string[] names, int from) => names.Select((name, i) =>
    {
        (_, int scan, char letter) = Places.First(p => p.Name == name);
        return new TypingKey(name, from + i, scan, letter);
    });
}
