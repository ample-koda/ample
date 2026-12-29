using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>What a line of a plan is.</summary>
internal enum PlanKind
{
    /// <summary>One item.</summary>
    Item,

    /// <summary>A line between two groups.</summary>
    Line,

    /// <summary>A submenu made of items of the menu.</summary>
    Submenu,

    /// <summary>A row of icon buttons.</summary>
    Icons,

    /// <summary>The colour of the thing, with a button that puts it back.</summary>
    Colour,

    /// <summary>What the menu is about; it cannot be chosen.</summary>
    Caption,
}

/// <summary>One line of the plan of a right-click menu.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="From">The name the item has in the code (<c>*</c> for any text, <c>a/b</c> for an item in a submenu), or the label of an icon row.</param>
/// <param name="To">The name it gets.</param>
/// <param name="Alone">The name it gets when its submenu would hold nothing else.</param>
/// <param name="Icon">Its icon in a row, or a short text between quotes.</param>
/// <param name="Inside">The lines of a submenu, or the buttons of a row.</param>
internal sealed record PlanLine(PlanKind Kind, string From = "", string To = "", string? Alone = null, string? Icon = null, IReadOnlyList<PlanLine>? Inside = null);

/// <summary>
/// The order, the names, the submenus and the icon rows of the right-click menus. The text is <c>Menus/ThingMenus.txt</c>; the code of a view makes the items
/// and what they do, in any order. An item that no line names is never lost: <see cref="ThingMenu"/> puts it before the help.
/// </summary>
internal static partial class MenuPlan
{
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<PlanLine>>> Read = new(() => Parse(Text("ThingMenus.txt")));
    private static readonly Lazy<IReadOnlyList<(string Name, string Hint)>> Said = new(() =>
        [.. Text("MenuHints.txt").ReplaceLineEndings("\n").Split('\n').Where(l => l.Contains(" = ", StringComparison.Ordinal)).Select(l => l.Split(" = ", 2)).Select(p => (p[0], p[1]))]);

    /// <summary>Gets the menus with a plan.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<PlanLine>> All => Read.Value;

    /// <summary>The help in the info line for an item, or null.</summary>
    /// <param name="name">Its name in the menu.</param>
    /// <returns>The help.</returns>
    public static string? HintOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string plain = name.TrimEnd('…');
        return Said.Value.FirstOrDefault(h => h.Name == plain).Hint ?? Said.Value.FirstOrDefault(h => h.Name.Contains('*', StringComparison.Ordinal) && Match(h.Name, plain) is not null).Hint;
    }

    /// <summary>Takes the keys out of a name, and writes its dots as one sign.</summary>
    /// <param name="header">What the code calls the item.</param>
    /// <returns>The name and the keys (empty for none).</returns>
    public static (string Name, string Keys) Tidy(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        string name = header.Replace("...", "…", StringComparison.Ordinal);
        Match keys = KeysAtEnd().Match(name);
        return keys.Success ? (name[..keys.Index], keys.Groups[1].Value) : (name, string.Empty);
    }

    /// <summary>What the stars of a pattern stand for in a name.</summary>
    /// <param name="pattern">The name in the plan.</param>
    /// <param name="name">The name of an item.</param>
    /// <returns>The texts, or null when the name is another one.</returns>
    public static IReadOnlyList<string>? Match(string pattern, string name)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (!pattern.Contains('*', StringComparison.Ordinal)) return pattern == name ? [] : null;
        Match m = Regex.Match(name, "\\A" + string.Join("(.*?)", pattern.Split('*').Select(Regex.Escape)) + "\\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return m.Success ? [.. m.Groups.Values.Skip(1).Select(g => g.Value)] : null;
    }

    /// <summary>The name an item gets: every star is what the star of the old name stood for.</summary>
    /// <param name="to">The new name.</param>
    /// <param name="stars">What the stars stand for.</param>
    /// <returns>The name.</returns>
    public static string Named(string to, IReadOnlyList<string> stars)
    {
        ArgumentNullException.ThrowIfNull(to);
        string[] parts = to.Split('*');
        StringBuilder made = new(parts[0]);
        for (int i = 1; i < parts.Length; i++) made.Append(i <= stars.Count ? stars[i - 1] : string.Empty).Append(parts[i]);
        return made.ToString();
    }

    /// <summary>Reads the plans.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The lines of each menu.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<PlanLine>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Dictionary<string, IReadOnlyList<PlanLine>> made = new(StringComparer.Ordinal);
        List<PlanLine>? at = null, inside = null;
        foreach (string raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                at = [];
                inside = null;
                foreach (string id in line.Trim('[', ']').Split(' ', StringSplitOptions.RemoveEmptyEntries)) made.Add(id, at);
                continue;
            }

            if (at is null) throw new FormatException($"A line before the first menu: {line}");
            bool deep = raw.StartsWith("  ", StringComparison.Ordinal);
            if (deep && inside is null) throw new FormatException($"No submenu above: {line}");
            PlanLine one = One(line);
            (deep ? inside! : at).Add(one);
            if (!deep) inside = one.Kind == PlanKind.Submenu ? (List<PlanLine>)one.Inside! : null;
        }

        return made;
    }

    private static PlanLine One(string line)
    {
        if (line == "-") return new(PlanKind.Line);
        if (line == "colour") return new(PlanKind.Colour);
        if (line.StartsWith("= ", StringComparison.Ordinal)) return new(PlanKind.Caption, line[2..], line[2..]);
        if (line.StartsWith("> ", StringComparison.Ordinal)) return new(PlanKind.Submenu, line[2..], line[2..], Inside: new List<PlanLine>());
        if (!line.StartsWith(':')) return Item(line);
        string[] parts = [.. line[1..].Split('|').Select(p => p.Trim())];
        return new(PlanKind.Icons, parts[0], parts[0], Inside: [.. parts.Skip(1).Select(Item)]);
    }

    private static PlanLine Item(string text)
    {
        string? icon = null, alone = null;
        if (text.LastIndexOf(" @", StringComparison.Ordinal) is > 0 and int i) (text, icon) = (text[..i].Trim(), text[(i + 2)..].Trim());
        if (text.IndexOf(" ~ ", StringComparison.Ordinal) is > 0 and int a) (text, alone) = (text[..a].Trim(), text[(a + 3)..].Trim());
        string[] names = text.Split(" => ", 2);
        return new(PlanKind.Item, names[0].Trim(), names[^1].Trim(), alone, icon);
    }

    private static string Text(string file)
    {
        using Stream from = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ample.Serendipity.Menus." + file) ?? throw new FileNotFoundException(file);
        using StreamReader reader = new(from);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@" \(((?:Ctrl|Alt|Shift|F\d|Del|Enter|Esc)[^)]*)\)\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeysAtEnd();
}
