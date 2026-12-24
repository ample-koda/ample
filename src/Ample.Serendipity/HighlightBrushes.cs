using System.Windows.Media;
using Ample.Language.Highlighting;

namespace Ample.Serendipity;

/// <summary>
/// The brushes of the code editor: the colours of the web editor's dark theme (spec/highlighting.json), the same in AMPLE Neon and AMPLE Dark
/// (owner, 2026-12-22), so they do not go through <see cref="StudioTheme.Rgb(byte, byte, byte)"/>.
/// </summary>
internal static class HighlightBrushes
{
    private static readonly SolidColorBrush[] Brushes = [.. Enum.GetValues<HighlightKind>().Select(k => Make(HighlightTable.Look(k).Rgb))];

    /// <summary>The brush of a kind of token.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>A frozen brush.</returns>
    internal static SolidColorBrush Of(HighlightKind kind) => Brushes[(int)kind];

    private static SolidColorBrush Make(int rgb)
    {
        SolidColorBrush brush = new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
