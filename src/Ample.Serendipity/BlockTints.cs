using System.Globalization;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The tint of a block (the tint parameter, any block type): only a colour of its card, never part of the sound. The names and colours are the ones of the web
/// (web/lib/tint.mjs) and the names the language accepts (AMP2022). The first eight have the colours AMPLE always gave them; the others are HTML names with the colour HTML gives them,
/// so a colour of one's own, <c>"#rrggbb"</c>, stands beside them.
/// </summary>
public static class BlockTints
{
    /// <summary>Gets the tint names in the order the dots show them, with their colour.</summary>
    public static IReadOnlyList<(string Name, Color Colour)> All { get; } =
    [
        ("red", Rgb(0xE5484D)), ("orange", Rgb(0xF08A24)), ("yellow", Rgb(0xE2C744)), ("green", Rgb(0x46C28E)),
        ("teal", Rgb(0x2BB5B0)), ("blue", Rgb(0x4C9BFF)), ("purple", Rgb(0xA07CF0)), ("pink", Rgb(0xEC6AB2)),
        ("lightcoral", Rgb(0xF08080)), ("sandybrown", Rgb(0xF4A460)), ("khaki", Rgb(0xF0E68C)), ("lightgreen", Rgb(0x90EE90)),
        ("paleturquoise", Rgb(0xAFEEEE)), ("lightskyblue", Rgb(0x87CEFA)), ("plum", Rgb(0xDDA0DD)), ("lightpink", Rgb(0xFFB6C1)),
        ("firebrick", Rgb(0xB22222)), ("saddlebrown", Rgb(0x8B4513)), ("darkgoldenrod", Rgb(0xB8860B)), ("seagreen", Rgb(0x2E8B57)),
        ("darkcyan", Rgb(0x008B8B)), ("royalblue", Rgb(0x4169E1)), ("rebeccapurple", Rgb(0x663399)), ("mediumvioletred", Rgb(0xC71585)),
    ];

    /// <summary>The tint name of a written value, or an empty text when there is none or it is not a known colour.</summary>
    /// <param name="value">The value of the tint parameter (quoted or not), or null.</param>
    /// <returns>The name, or the colour of one's own as <c>#rrggbb</c>.</returns>
    public static string NameOf(string? value)
    {
        string name = Parser.TintWord(value);
        return All.Any(t => t.Name == name) ? name : name.StartsWith('#') && Parser.IsTint(name) ? name.ToLowerInvariant() : string.Empty;
    }

    /// <summary>The colour of a tint name, or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The colour.</returns>
    public static Color? ColourOf(string? name)
    {
        string known = NameOf(name);
        if (known.StartsWith('#')) return Rgb(int.Parse(known.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));   // NameOf lets six digits through, no more
        return All.FirstOrDefault(t => t.Name == known) is { Name: not null } hit ? hit.Colour : null;
    }

    /// <summary>A colour as the song keeps it.</summary>
    /// <param name="colour">The colour.</param>
    /// <returns><c>#rrggbb</c>.</returns>
    public static string Hex(Color colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";

    /// <summary>A tint as it is written in a block: a colour of one's own stands in quotes, because a # begins a comment.</summary>
    /// <param name="tint">The tint.</param>
    /// <returns>The value.</returns>
    public static string Written(string tint)
    {
        ArgumentNullException.ThrowIfNull(tint);
        return tint.StartsWith('#') ? $"\"{tint}\"" : tint;
    }

    /// <summary>The blocks of a song that have a tint, with its colour.</summary>
    /// <param name="song">The song.</param>
    /// <returns>The colour by the name of the block.</returns>
    public static IReadOnlyDictionary<string, Color> Of(AmpleDocument song)
    {
        ArgumentNullException.ThrowIfNull(song);
        Dictionary<string, Color> found = new(StringComparer.Ordinal);
        foreach (BlockNode block in song.Blocks)
        {
            if (ColourOf(block.Parameters.LastOrDefault(p => p.Name == "tint")?.Value) is { } colour) found[block.Name] = colour;
        }

        return found;
    }

    /// <summary>The name of a tint for the person: <c>Light coral</c>.</summary>
    /// <param name="tint">The name in the song.</param>
    /// <returns>The label.</returns>
    public static string LabelOf(string tint)
    {
        ArgumentException.ThrowIfNullOrEmpty(tint);
        return tint[0] == '#' ? tint.ToUpperInvariant() : Words.TryGetValue(tint, out string? words) ? words : char.ToUpperInvariant(tint[0]) + tint[1..];
    }

    // the HTML names that are more than one word
    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["lightcoral"] = "Light coral",
        ["sandybrown"] = "Sandy brown",
        ["lightgreen"] = "Light green",
        ["paleturquoise"] = "Pale turquoise",
        ["lightskyblue"] = "Light sky blue",
        ["lightpink"] = "Light pink",
        ["saddlebrown"] = "Saddle brown",
        ["darkgoldenrod"] = "Dark goldenrod",
        ["seagreen"] = "Sea green",
        ["darkcyan"] = "Dark cyan",
        ["royalblue"] = "Royal blue",
        ["rebeccapurple"] = "Rebecca purple",
        ["mediumvioletred"] = "Medium violet red",
    };

    /// <summary>What a click on a dot does, as on the web: the tint in use is taken away, another one is set.</summary>
    /// <param name="current">The tint now (a name or empty).</param>
    /// <param name="clicked">The dot that was clicked.</param>
    /// <returns>The new tint, or null to remove the parameter.</returns>
    public static string? Toggle(string current, string clicked) => NameOf(current) == clicked ? null : clicked;

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
