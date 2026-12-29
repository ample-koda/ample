using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>Draws the notes of a clip small under its head in AMPLE Metal, for the Playlist and the Arrangement. The shapes are kept, so a clip that only scrolls is not made again.</summary>
internal sealed class ClipNotes
{
    private readonly Dictionary<(string Block, NoteArt Art, double Bar, double From, double Length, double Height), StreamGeometry> shapes = [];

    /// <summary>Draws the notes in the colour of the clip on its darker ground.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="block">The block.</param>
    /// <param name="art">Its notes.</param>
    /// <param name="at">The first bar of the clip, and its length in bars.</param>
    /// <param name="box">The clip.</param>
    /// <param name="view">The left and the right edge of the bars in view.</param>
    /// <param name="barWidth">The width of a bar.</param>
    /// <param name="barX">The place of a bar, counted from 0.</param>
    /// <param name="colour">The colour of the clip.</param>
    public void Draw(DrawingContext dc, string block, NoteArt art, (double Start, double Length) at, Rect box, (double Left, double Right) view, double barWidth, Func<double, double> barX, Color colour)
    {
        double head = StudioSizes.ClipHead + 1, high = box.Height - head - 2;
        if (high < 3) return;
        Brush ink = StudioMaterials.Solid(StudioMaterials.Mix(colour, Colors.White, 0.35));
        dc.PushClip(new RectangleGeometry(new Rect(box.Left + 1, box.Top + head, Math.Max(1, box.Width - 2), high)));
        IReadOnlyList<(double At, double Length)> places = art.Placed.Count > 0 ? art.Placed : [at];
        foreach ((double start, double bars) in places)
        {
            double left = barX(start - 1);
            if (left > view.Right || barX(start - 1 + bars) < view.Left) continue;
            (string, NoteArt, double, double, double, double) key = (block, art, barWidth, start, bars, high);
            if (!shapes.TryGetValue(key, out StreamGeometry? shape))
            {
                if (shapes.Count > 256) shapes.Clear();   // zooming makes new ones: start again instead of growing
                shapes[key] = shape = Shape(art, start, bars, high, barX);
            }

            dc.PushTransform(new TranslateTransform(left, box.Top + head));
            dc.DrawGeometry(ink, null, shape);
            dc.Pop();
        }

        dc.Pop();
    }

    private static StreamGeometry Shape(NoteArt art, double start, double bars, double high, Func<double, double> barX)
    {
        StreamGeometry shape = new() { FillRule = FillRule.Nonzero };
        double left = barX(start - 1), thick = Math.Max(1, Math.Min(2, high / 4));
        using (StreamGeometryContext g = shape.Open())
        {
            double lastEnd = double.NegativeInfinity, lastTop = -1;
            foreach (NoteMark mark in art.Over(bars, skip: start - (art.First ?? start)))
            {
                double x1 = barX(start - 1 + (mark.At / art.BeatsPerBar)) - left, x2 = Math.Max(x1 + 1, barX(start - 1 + ((mark.At + mark.Length) / art.BeatsPerBar)) - left), top = mark.Row * (high - thick);
                if (x2 <= lastEnd + 0.5 && Math.Abs(top - lastTop) < 0.5) continue;   // far out: it would lie on the one before it
                lastEnd = x2;
                lastTop = top;
                g.BeginFigure(new Point(x1, top), true, true);
                g.PolyLineTo([new Point(x2, top), new Point(x2, top + thick), new Point(x1, top + thick)], false, false);
            }
        }

        shape.Freeze();
        return shape;
    }
}
