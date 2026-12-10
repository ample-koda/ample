using System.Windows;

namespace Ample.Serendipity;

/// <summary>A direction of an arrow key.</summary>
public enum NavDirection
{
    /// <summary>Left.</summary>
    Left,

    /// <summary>Right.</summary>
    Right,

    /// <summary>Up.</summary>
    Up,

    /// <summary>Down.</summary>
    Down,
}

/// <summary>
/// Moving the selection with the keyboard in the views that draw themselves (the board, the arrangement, the mixer): the Tab order and the nearest item in the
/// direction of an arrow key. No window is needed.
/// </summary>
public static class KeyboardNav
{
    /// <summary>Gets the Tab order of boxes: in rows from the top (boxes whose tops are within half a box of each other are one row), each row from the left.</summary>
    /// <typeparam name="T">The kind of item.</typeparam>
    /// <param name="items">The items and their boxes.</param>
    /// <returns>The items in Tab order.</returns>
    public static List<T> TabOrder<T>(IEnumerable<(T Item, Rect Box)> items)
    {
        List<(T Item, Rect Box)> list = [.. items.OrderBy(i => i.Box.Top).ThenBy(i => i.Box.Left)];
        List<List<(T Item, Rect Box)>> rows = [];
        foreach ((T Item, Rect Box) entry in list)
        {
            if (rows.Count > 0 && entry.Box.Top - rows[^1][0].Box.Top < Math.Max(1, rows[^1][0].Box.Height / 2)) rows[^1].Add(entry);
            else rows.Add([entry]);
        }

        return [.. rows.SelectMany(r => r.OrderBy(e => e.Box.Left)).Select(e => e.Item)];
    }

    /// <summary>Gets the next item in an order (Shift+Tab: the one before), or default when the end is passed so the focus can leave the view.</summary>
    /// <typeparam name="T">The kind of item.</typeparam>
    /// <param name="order">The order.</param>
    /// <param name="current">The item now, or default for none.</param>
    /// <param name="back">True for Shift+Tab.</param>
    /// <returns>The next item, or default after the last (or before the first).</returns>
    public static T? Step<T>(IReadOnlyList<T> order, T? current, bool back)
    {
        if (order.Count == 0) return default;
        int at = current is null ? -1 : IndexOf(order, current);
        if (at < 0) return back ? order[^1] : order[0];
        int next = at + (back ? -1 : 1);
        return next >= 0 && next < order.Count ? order[next] : default;
    }

    /// <summary>
    /// Gets the nearest item in the direction of an arrow from the item now: only items whose centre lies that way count, and an item straight ahead wins over one
    /// that is nearer but off to the side (the distance across counts twice). Null when there is none that way.
    /// </summary>
    /// <typeparam name="T">The kind of item.</typeparam>
    /// <param name="items">The items and their boxes.</param>
    /// <param name="from">The box of the item now.</param>
    /// <param name="direction">The arrow.</param>
    /// <returns>The item, or default.</returns>
    public static T? Nearest<T>(IEnumerable<(T Item, Rect Box)> items, Rect from, NavDirection direction)
    {
        Point c = Centre(from);
        T? best = default;
        double bestScore = double.MaxValue;
        foreach ((T item, Rect box) in items)
        {
            Point p = Centre(box);
            double dx = p.X - c.X, dy = p.Y - c.Y;
            (double along, double across) = direction switch
            {
                NavDirection.Left => (-dx, Math.Abs(dy)),
                NavDirection.Right => (dx, Math.Abs(dy)),
                NavDirection.Up => (-dy, Math.Abs(dx)),
                _ => (dy, Math.Abs(dx)),
            };
            if (along <= 0.5) continue;   // not that way (or the item itself)
            double score = along + (2 * across);
            if (score < bestScore)
            {
                bestScore = score;
                best = item;
            }
        }

        return best;
    }

    private static Point Centre(Rect r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));

    private static int IndexOf<T>(IReadOnlyList<T> order, T item)
    {
        for (int i = 0; i < order.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(order[i], item)) return i;
        }

        return -1;
    }
}

/// <summary>The keys the block board handles itself while it has the focus; a shortcut on the same keys waits for focus elsewhere (K is free; L stays the play mode).</summary>
public static class BoardKeys
{
    /// <summary>Tells whether the board keeps a key: K and Shift+K go through the links of the chosen block.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <returns>True when the board handles it.</returns>
    public static bool Owns(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers) =>
        key == System.Windows.Input.Key.K && (modifiers & ~System.Windows.Input.ModifierKeys.Shift) == 0;
}
