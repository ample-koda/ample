using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The tint of a block (the tint parameter, any block type): only a colour of its card, never part of the sound. The names and colours are the ones of the web
/// (web/lib/tint.mjs) and the names the language accepts (AMP2022).
/// </summary>
public static class BlockTints
{
    /// <summary>Gets the tint names in the order the dots show them, with their colour.</summary>
    public static IReadOnlyList<(string Name, Color Colour)> All { get; } =
    [
        ("red", Rgb(0xE5484D)), ("orange", Rgb(0xF08A24)), ("yellow", Rgb(0xE2C744)), ("green", Rgb(0x46C28E)),
        ("teal", Rgb(0x2BB5B0)), ("blue", Rgb(0x4C9BFF)), ("purple", Rgb(0xA07CF0)), ("pink", Rgb(0xEC6AB2)),
    ];

    /// <summary>The tint name of a written value, or an empty text when there is none or it is not a known colour.</summary>
    /// <param name="value">The value of the tint parameter (quoted or not), or null.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string? value)
    {
        string name = (value ?? string.Empty).Trim().Trim('"').Trim();
        return All.Any(t => t.Name == name) ? name : string.Empty;
    }

    /// <summary>The colour of a tint name, or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The colour.</returns>
    public static Color? ColourOf(string? name) => All.FirstOrDefault(t => t.Name == NameOf(name)) is { Name: not null } hit ? hit.Colour : null;

    /// <summary>What a click on a dot does, as on the web: the tint in use is taken away, another one is set.</summary>
    /// <param name="current">The tint now (a name or empty).</param>
    /// <param name="clicked">The dot that was clicked.</param>
    /// <returns>The new tint, or null to remove the parameter.</returns>
    public static string? Toggle(string current, string clicked) => NameOf(current) == clicked ? null : clicked;

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
