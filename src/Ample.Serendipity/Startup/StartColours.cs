using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Startup;

/// <summary>
/// The colours of the start as plain values. The window of the start has a thread of its own and shares nothing with the resources of the App; it makes its own brushes from these.
/// </summary>
internal sealed record StartColours
{
    /// <summary>Gets the ground: colour and place, from the top left down.</summary>
    internal required (Color Colour, double At)[] Ground { get; init; }

    /// <summary>Gets the ground of a list.</summary>
    internal required Color Back { get; init; }

    /// <summary>Gets the ground of a block.</summary>
    internal required Color Panel { get; init; }

    /// <summary>Gets the ground of a button.</summary>
    internal required Color Chrome { get; init; }

    /// <summary>Gets a line.</summary>
    internal required Color Line { get; init; }

    /// <summary>Gets the edge of a button.</summary>
    internal required Color Edge { get; init; }

    /// <summary>Gets the text.</summary>
    internal required Color Text { get; init; }

    /// <summary>Gets the text that matters less.</summary>
    internal required Color Muted { get; init; }

    /// <summary>Gets the accent.</summary>
    internal required Color Accent { get; init; }

    /// <summary>Gets the text on the accent.</summary>
    internal Color OnAccent { get; init; } = Colors.White;

    /// <summary>Gets a link, and the ring of the keyboard.</summary>
    internal required Color Link { get; init; }

    /// <summary>Gets the row that is chosen.</summary>
    internal required Color Chosen { get; init; }

    /// <summary>The colours of a theme.</summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The colours.</returns>
    internal static StartColours Of(string theme) => theme switch
    {
        StudioTheme.Neon => Make([(0x1C1033, 0), (0x140B26, 0.6), (0x2A1140, 1)], 0x140B26, 0x1A1030, 0x221338, 0x3D2867, 0x54416F, 0xF4ECFF, 0xAB9DCF, 0xD6228C, 0x2DE2FF),
        StudioTheme.Dark => Make([(0x252526, 0), (0x252526, 1)], 0x1E1E1E, 0x252526, 0x2D2D30, 0x3F3F46, 0x3F3F46, 0xF1F1F1, 0x9D9D9D, 0x007ACC, 0x5FB3FF),
        _ => Make([(0x37323F, 0), (0x211E26, 0.55), (0x17141B, 1)], 0x131016, 0x211E26, 0x27232D, 0x443F4C, 0x7A7488, 0xF1EEF6, 0xBCB6C8, 0xC23069, 0x6FE3F7),
    };

    /// <summary>The colours of the high contrast of Windows.</summary>
    /// <returns>The colours.</returns>
    internal static StartColours OfWindows() => new()
    {
        Ground = [(SystemColors.WindowColor, 0), (SystemColors.WindowColor, 1)],
        Back = SystemColors.WindowColor,
        Panel = SystemColors.WindowColor,
        Chrome = SystemColors.WindowColor,
        Line = SystemColors.WindowTextColor,
        Edge = SystemColors.WindowTextColor,
        Text = SystemColors.WindowTextColor,
        Muted = SystemColors.WindowTextColor,
        Accent = SystemColors.HighlightColor,
        OnAccent = SystemColors.HighlightTextColor,
        Link = SystemColors.HighlightColor,
        Chosen = Color.FromArgb(0x55, SystemColors.HighlightColor.R, SystemColors.HighlightColor.G, SystemColors.HighlightColor.B),
    };

    private static StartColours Make(
        (uint Rgb, double At)[] ground, uint back, uint panel, uint chrome, uint line, uint edge, uint text, uint muted, uint accent, uint link) => new()
        {
            Ground = [.. ground.Select(g => (Rgb(g.Rgb), g.At))],
            Back = Rgb(back),
            Panel = Rgb(panel),
            Chrome = Rgb(chrome),
            Line = Rgb(line),
            Edge = Rgb(edge),
            Text = Rgb(text),
            Muted = Rgb(muted),
            Accent = Rgb(accent),
            Link = Rgb(link),
            Chosen = Mix(Rgb(accent), Rgb(back), 0.34),
        };

    private static Color Rgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Mix(Color a, Color b, double part) =>
        Color.FromRgb((byte)((a.R * part) + (b.R * (1 - part))), (byte)((a.G * part) + (b.G * (1 - part))), (byte)((a.B * part) + (b.B * (1 - part))));
}
