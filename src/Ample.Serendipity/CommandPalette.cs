using System.Text;

namespace Ample.Serendipity;

/// <summary>One command the palette offers (U1): a menu item or a command of the key map that has no menu item.</summary>
/// <param name="Title">What it is called ("Save all").</param>
/// <param name="Group">Where it lives ("File", "View > Panels", "Keys" for one without a menu item).</param>
/// <param name="Keys">Its shortcut now, or empty.</param>
/// <param name="Target">What runs it (a menu item, or a key map command id).</param>
public sealed record PaletteEntry(string Title, string Group, string Keys, object Target)
{
    /// <summary>Gets the text that is searched and shown: "File > Save all".</summary>
    public string FullTitle => Group.Length > 0 ? Group + " > " + Title : Title;

    /// <summary>Gets what it does, for the hint panel, when its target does not say it.</summary>
    public string Hint { get; init; } = string.Empty;
}

/// <summary>
/// The command palette (U1, Ctrl+Shift+P as in Visual Studio Code): every menu command and every command of the key map, searchable by a few letters, with the
/// shortcut it has now. Pure: the window collects the menu items and runs the chosen one.
/// </summary>
public static class CommandPalette
{
    /// <summary>The most rows the palette shows.</summary>
    public const int MaxRows = 60;

    /// <summary>Turns a menu header into the text people read: the access-key marks go ("_Save" is "Save", "__" is "_"), and a trailing "…" stays.</summary>
    /// <param name="header">The header text.</param>
    /// <returns>The text.</returns>
    public static string Plain(string? header)
    {
        if (string.IsNullOrEmpty(header)) return string.Empty;
        StringBuilder text = new(header.Length);
        for (int i = 0; i < header.Length; i++)
        {
            if (header[i] == '_')
            {
                if (i + 1 < header.Length && header[i + 1] == '_') { text.Append('_'); i++; }
                continue;
            }

            text.Append(header[i]);
        }

        return text.ToString().Trim();
    }

    /// <summary>
    /// Puts the menu entries together with the commands of the key map that no menu item names: the ones that only work in one view or on the board are left out
    /// (they run from their own view), and a command named by a menu item shows once, as that item.
    /// </summary>
    /// <param name="menu">The menu entries, in menu order, with the key map id their item names (or null).</param>
    /// <param name="keysOf">Gives the keys of a command id now.</param>
    /// <param name="off">The commands whose menu item is off now: they are not offered as a key either.</param>
    /// <returns>The entries.</returns>
    public static IReadOnlyList<PaletteEntry> Entries(IReadOnlyList<(PaletteEntry Entry, string? CommandId)> menu, Func<string, string> keysOf, IReadOnlyCollection<string>? off = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(keysOf);
        HashSet<string> named = new(menu.Where(m => m.CommandId is not null).Select(m => m.CommandId!), StringComparer.Ordinal);
        List<PaletteEntry> all = [.. menu.Select(m => m.Entry)];
        foreach (StudioCommand command in KeyMap.Commands)
        {
            if (command.View is not null || command.BoardOnly || named.Contains(command.Id) || off?.Contains(command.Id) == true) continue;
            all.Add(new PaletteEntry(command.Title, "Keys", keysOf(command.Id), command.Id));
        }

        return all;
    }

    /// <summary>The entries that match what was typed, best first (the file switcher's rule on "Group > Title" and the keys); with nothing typed, all in menu order.</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="query">What was typed.</param>
    /// <returns>The rows to show.</returns>
    public static IReadOnlyList<PaletteEntry> Rank(IReadOnlyList<PaletteEntry> entries, string? query)
    {
        ArgumentNullException.ThrowIfNull(entries);
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0) return [.. entries.Take(MaxRows)];
        return
        [
            .. entries.Select((e, i) => (Entry: e, Index: i, Score: ScoreOf(q, e)))
                .Where(x => x.Score >= 0 || (x.Entry.Keys.Length > 0 && x.Entry.Keys.Equals(q, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Index)
                .Take(MaxRows)
                .Select(x => x.Entry),
        ];
    }

    /// <summary>The names a command had before it was renamed, by its full title: the old name still finds it.</summary>
    private static readonly Dictionary<string, string> OldNames = new(StringComparer.Ordinal)
    {
        ["View > Panels > Project"] = "View > Solution Explorer",
        ["Keys > Show Project"] = "Keys > Show Solution Explorer",
    };

    // a match in the title alone counts more than one that needs the group ("save" finds Save before File > Save a copy); an old name counts like a match of the group
    private static double ScoreOf(string query, PaletteEntry entry)
    {
        double title = FileSwitcher.Score(query, entry.Title);
        double best = Math.Max(FileSwitcher.Score(query, entry.FullTitle), title >= 0 ? title + 5 : -1);
        return OldNames.TryGetValue(entry.FullTitle, out string? old) ? Math.Max(best, FileSwitcher.Score(query, old)) : best;
    }
}

/// <summary>One line of the shortcut overview (U2).</summary>
/// <param name="Title">The command.</param>
/// <param name="Keys">Its keys.</param>
/// <param name="Where">Where the keys work ("Everywhere", "Code editor", "Piano roll").</param>
/// <param name="Own">Whether the person set these keys (else they come from the profile).</param>
public sealed record ShortcutLine(string Title, string Keys, string Where, bool Own);

/// <summary>
/// The shortcut overview (U2, Options > Keyboard shortcuts): every command that has keys in the active profile with the person's own keys on top, searchable, and as
/// plain text to copy, save or print. Pure: the window shows what this lists.
/// </summary>
public static class ShortcutSheet
{
    /// <summary>Lists every command that has keys now, in the order of the key map.</summary>
    /// <param name="own">The person's own keys by command id.</param>
    /// <param name="profile">The key profile (null: the active one).</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<ShortcutLine> Lines(IReadOnlyDictionary<string, string>? own, string? profile = null)
    {
        List<ShortcutLine> lines = [];
        foreach (StudioCommand command in KeyMap.Commands)
        {
            string keys = KeyMap.KeysOf(own, command.Id, profile);
            if (!KeyMap.TryParse(keys, out KeyChord chord)) continue;   // no keys (or keys that do not read): nothing to show
            bool mine = own is not null && own.ContainsKey(command.Id);
            lines.Add(new ShortcutLine(command.Title, chord.ToString(), WhereOf(command), mine));
        }

        return lines;
    }

    /// <summary>Gives where the keys of a command work.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The text.</returns>
    public static string WhereOf(StudioCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.View switch
        {
            "roll" => "Piano roll",
            "arrangement" => "Arrangement",
            "playlist" => "Playlist",
            "rack" => "Channel rack",
            { } other => other,
            null when command.BoardOnly => "Block board",
            null when command.EditorOnly => "Code editor",
            null when !command.InEditor => "Outside the code editor",
            _ => "Everywhere",
        };
    }

    /// <summary>The lines whose command, keys or place contain every word typed (case ignored).</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="query">What was typed.</param>
    /// <returns>The lines that match.</returns>
    public static IReadOnlyList<ShortcutLine> Filter(IReadOnlyList<ShortcutLine> lines, string? query)
    {
        ArgumentNullException.ThrowIfNull(lines);
        string[] words = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return lines;
        return [.. lines.Where(l => words.All(w => (l.Title + " " + l.Keys + " " + l.Where).Contains(w, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>Writes the lines as plain text in columns (to copy, save as a .txt or print).</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="profileTitle">The name of the key profile, for the heading.</param>
    /// <returns>The text, with LF line ends.</returns>
    public static string Text(IReadOnlyList<ShortcutLine> lines, string profileTitle)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int keysWidth = Math.Max(4, lines.Count == 0 ? 0 : lines.Max(l => l.Keys.Length));
        int whereWidth = Math.Max(5, lines.Count == 0 ? 0 : lines.Max(l => l.Where.Length));
        StringBuilder text = new();
        text.Append("AMPLE Studio keyboard shortcuts (").Append(profileTitle).Append(")\n\n");
        text.Append("Keys".PadRight(keysWidth)).Append("  ").Append("Where".PadRight(whereWidth)).Append("  Command\n");
        foreach (ShortcutLine line in lines)
        {
            text.Append(line.Keys.PadRight(keysWidth)).Append("  ").Append(line.Where.PadRight(whereWidth)).Append("  ").Append(line.Title);
            if (line.Own) text.Append(" (own keys)");
            text.Append('\n');
        }

        return text.ToString();
    }
}
