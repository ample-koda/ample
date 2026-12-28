using System.Windows;
using System.Windows.Media;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// How the cards of the board show the waveform of a block: behind the name, over the whole card in one of three styles, or in a row of its own with a play button. The
/// open project chooses (<see cref="ProjectBlockWaves"/>). It is a matter of the view: the song and its sound stay as they are.
/// </summary>
internal static class BlockWaves
{
    /// <summary>Raised when the choice of the open project changed.</summary>
    public static event Action? Changed;

    /// <summary>Gets the choices with their words, the default first.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } =
    [
        (ProjectBlockWaves.Head, "Behind the name"),
        (ProjectBlockWaves.Bars, "Bars"),
        (ProjectBlockWaves.Hills, "Hills"),
        (ProjectBlockWaves.Leds, "LEDs"),
        (ProjectBlockWaves.Row, "Row below"),
    ];

    /// <summary>Gets the choice of the open project.</summary>
    public static string Choice { get; private set; } = ProjectBlockWaves.Head;

    /// <summary>Gets a value indicating whether a card has a row for its waveform.</summary>
    public static bool InRow => Choice == ProjectBlockWaves.Row;

    /// <summary>Takes the choice of the project that is open.</summary>
    /// <param name="choice">The choice; null for the default.</param>
    public static void Use(string? choice)
    {
        string known = ProjectBlockWaves.Known(choice);
        if (known == Choice) return;
        Choice = known;
        Changed?.Invoke();
    }

    /// <summary>The place of the waveform on a card without a row for it: its head between the play button and the power light, or all that is under the head.</summary>
    /// <param name="choice">The choice.</param>
    /// <param name="card">The card.</param>
    /// <returns>The place.</returns>
    public static Rect Area(string choice, Rect card) => choice == ProjectBlockWaves.Head
        ? new Rect(card.X + 26, card.Y, Math.Max(0, card.Width - 52), BlockGraph.HeadHeight)
        : new Rect(card.X, card.Y + BlockGraph.HeadHeight, card.Width, Math.Max(0, card.Height - BlockGraph.HeadHeight));

    /// <summary>The shape of a waveform, standing on the lower edge of its place. The loudest moment of the block has the full height.</summary>
    /// <param name="choice">The choice.</param>
    /// <param name="peaks">The waveform.</param>
    /// <param name="size">The size of the place.</param>
    /// <returns>The shape, from the left top of the place.</returns>
    public static Geometry Shape(string choice, WavePeaks peaks, Size size)
    {
        const double Side = 4, Foot = 3;   // clear of the frame and its round corners
        double high = size.Height - Foot - 3, wide = size.Width - (2 * Side), floor = size.Height - Foot;
        StreamGeometry shape = new();
        if (high <= 0 || wide <= 0 || peaks.Columns == 0) { shape.Freeze(); return shape; }
        double step = choice switch { ProjectBlockWaves.Head => 4, ProjectBlockWaves.Hills => 3, ProjectBlockWaves.Leds => 8, _ => 6 };
        int count = (int)(wide / step);
        double[] levels = Levels(peaks, count);
        using (StreamGeometryContext g = shape.Open())
        {
            if (choice == ProjectBlockWaves.Hills)
            {
                g.BeginFigure(new Point(Side, floor), true, true);
                for (int i = 0; i < count; i++) g.LineTo(new Point(Side + ((i + 0.5) * step), floor - (levels[i] * high)), true, true);
                g.LineTo(new Point(Side + (count * step), floor), true, false);
            }
            else if (choice == ProjectBlockWaves.Leds)
            {
                const double Row = 7;
                int rows = (int)(high / Row);
                for (int i = 0; i < count; i++)
                    for (int lit = (int)Math.Round(levels[i] * rows), r = 0; r < lit; r++) Box(g, Side + (i * step), floor - (r * Row) - 4, step - 2, 4);
            }
            else
            {
                for (int i = 0; i < count; i++) if (levels[i] > 0) Box(g, Side + (i * step), floor - Math.Max(1, levels[i] * high), step - 2, Math.Max(1, levels[i] * high));
            }
        }

        shape.Freeze();
        return shape;
    }

    /// <summary>The level of each column, from 0 to 1, against the loudest one.</summary>
    /// <param name="peaks">The waveform.</param>
    /// <param name="count">The number of columns.</param>
    /// <returns>The levels.</returns>
    internal static double[] Levels(WavePeaks peaks, int count)
    {
        double[] levels = new double[count];
        double most = 0;
        for (int i = 0; i < count; i++)
        {
            int from = (int)((long)i * peaks.Columns / count), to = Math.Max(from + 1, (int)((long)(i + 1) * peaks.Columns / count));
            for (int c = from; c < to; c++) levels[i] = Math.Max(levels[i], Math.Max(Math.Abs(peaks.Min[c]), Math.Abs(peaks.Max[c])));
            most = Math.Max(most, levels[i]);
        }

        if (most < 0.0005) return new double[count];   // silence is no waveform
        for (int i = 0; i < count; i++) levels[i] /= most;
        return levels;
    }

    private static void Box(StreamGeometryContext g, double x, double y, double width, double height)
    {
        g.BeginFigure(new Point(x, y), true, true);
        g.LineTo(new Point(x + width, y), false, false);
        g.LineTo(new Point(x + width, y + height), false, false);
        g.LineTo(new Point(x, y + height), false, false);
    }
}
