using System.Windows;

namespace Ample.Serendipity;

/// <summary>Finds a place on the board for a card that a person did not put anywhere: the one nearest to where it was asked for that lies on no other card.</summary>
public static class BoardSpots
{
    /// <summary>The room that stays free around a card.</summary>
    public const double Gap = 20;

    private const double Step = 40;
    private const int Rings = 60;   // 60 rings of 40: a board that is full for 2400 in every direction gives the place that was asked for

    /// <summary>The top left corner of the free place nearest to the one that is asked for.</summary>
    /// <param name="cards">The cards that are there.</param>
    /// <param name="wanted">The top left corner that is asked for.</param>
    /// <param name="size">The size of the card.</param>
    /// <returns>The corner, on the grid of 10.</returns>
    public static Point Free(IReadOnlyList<Rect> cards, Point wanted, Size size)
    {
        ArgumentNullException.ThrowIfNull(cards);
        Point start = new(Math.Round(wanted.X / 10) * 10, Math.Round(wanted.Y / 10) * 10);
        bool Fits(Point at)
        {
            Rect room = new(at.X - Gap, at.Y - Gap, size.Width + (2 * Gap), size.Height + (2 * Gap));
            return cards.All(c => c.Right <= room.Left || c.Left >= room.Right || c.Bottom <= room.Top || c.Top >= room.Bottom);
        }

        if (Fits(start)) return start;
        for (int ring = 1; ring <= Rings; ring++)
        {
            Point? best = null;
            double near = double.PositiveInfinity;
            for (int i = -ring; i <= ring; i++)
            {
                foreach ((int x, int y) in new[] { (i, ring), (ring, i), (i, -ring), (-ring, i) })   // below comes before above: a board reads downwards
                {
                    Point at = new(start.X + (x * Step), start.Y + (y * Step));
                    double far = (x * x) + (y * y);
                    if (far >= near || !Fits(at)) continue;
                    (best, near) = (at, far);
                }
            }

            if (best is { } found) return found;
        }

        return start;
    }
}
