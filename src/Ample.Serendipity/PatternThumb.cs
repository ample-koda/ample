using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A note of a pattern thumbnail, everything from 0 to 1: where it starts, its height (low notes at the bottom), its length and its strength.</summary>
/// <param name="X">The start, as a part of the pattern.</param>
/// <param name="Y">The height, 0 at the top (the highest note) to 1 at the bottom.</param>
/// <param name="Width">The length, as a part of the pattern.</param>
/// <param name="Strength">The velocity from 0 to 1.</param>
public readonly record struct ThumbNote(double X, double Y, double Width, double Strength);

/// <summary>The small picture of a pattern's notes on its tab, as the web sequencer draws it (thumbOf): every notes row of the pattern, drum steps and
/// formulas left out.</summary>
public static class PatternThumb
{
    /// <summary>The most notes a thumbnail draws.</summary>
    public const int MostNotes = 512;

    /// <summary>Gives the notes of a thumbnail.</summary>
    /// <param name="rows">The row texts of the pattern.</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The notes (none when the pattern has no notes).</returns>
    public static IReadOnlyList<ThumbNote> Notes(IEnumerable<string> rows, int bars, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<RowNote> notes = [.. rows.Where(r => !string.IsNullOrWhiteSpace(r) && RowRollWindow.Playable(r)).SelectMany(RowRoll.Read).Take(MostNotes)];
        if (notes.Count == 0) return [];
        double span = Math.Max(1, bars) * Math.Max(1, beatsPerBar);
        int high = notes.Max(n => n.Pitch), low = notes.Min(n => n.Pitch);
        double range = Math.Max(1, high - low);
        return
        [
            .. notes.Select(n => new ThumbNote(
                Math.Clamp(RowRoll.StartOf(n, beatsPerBar) / span, 0, 1),
                high == low ? 0.5 : (high - n.Pitch) / range,
                Math.Clamp(n.Length / span, 0, 1),
                Math.Clamp(n.Velocity / 127.0, 0, 1))),
        ];
    }

    /// <summary>Draws a thumbnail as a frozen picture.</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="colour">The colour of the pattern.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The picture, or null when there are no notes.</returns>
    public static DrawingImage? Picture(IReadOnlyList<ThumbNote> notes, Color colour, double width = 48, double height = 12)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Count == 0) return null;
        DrawingGroup group = new();
        using (DrawingContext dc = group.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));   // keeps the size when the notes do not reach the edges
            foreach (ThumbNote n in notes)
            {
                SolidColorBrush fill = new(colour) { Opacity = 0.4 + (0.6 * n.Strength) };
                fill.Freeze();
                dc.DrawRectangle(fill, null, new Rect(n.X * width, n.Y * (height - 2), Math.Max(0.8, n.Width * width), 2));
            }
        }

        DrawingImage image = new(group);
        image.Freeze();
        return image;
    }
}
