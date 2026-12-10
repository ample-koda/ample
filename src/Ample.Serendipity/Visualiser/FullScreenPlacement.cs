namespace Ample.Serendipity;

/// <summary>A rectangle in physical pixels (the edges as Windows gives them: right and bottom are outside).</summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The top edge.</param>
/// <param name="Right">The right edge (outside).</param>
/// <param name="Bottom">The bottom edge (outside).</param>
internal readonly record struct PxRect(int Left, int Top, int Right, int Bottom)
{
    /// <summary>Gets the width in pixels.</summary>
    public int Width => Right - Left;

    /// <summary>Gets the height in pixels.</summary>
    public int Height => Bottom - Top;

    /// <summary>The area that this rectangle shares with another.</summary>
    /// <param name="other">The other rectangle.</param>
    /// <returns>The shared area in pixels, 0 when they do not touch.</returns>
    public long Overlap(PxRect other)
    {
        long w = Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
        long h = Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top);
        return w <= 0 || h <= 0 ? 0 : w * h;
    }
}

/// <summary>A rectangle in device independent units (what WPF uses for Left, Top, Width and Height).</summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
internal readonly record struct DipRect(double Left, double Top, double Width, double Height);

/// <summary>The decisions of the true full screen, apart from the window system: which monitor, what to convert, when to fit again, where to go back to.</summary>
internal static class FullScreenPlacement
{
    /// <summary>Picks the monitor that holds most of the window (the largest shared area; a window on none is given to the nearest one).</summary>
    /// <param name="window">The window in physical pixels.</param>
    /// <param name="monitors">The full rectangles of the monitors (not the work areas).</param>
    /// <returns>The index of the monitor, or -1 when there is none.</returns>
    public static int Largest(PxRect window, IReadOnlyList<PxRect> monitors)
    {
        int best = -1;
        long bestArea = 0;
        for (int i = 0; i < monitors.Count; i++)
        {
            long area = window.Overlap(monitors[i]);
            if (area > bestArea)
            {
                best = i;
                bestArea = area;
            }
        }

        if (best >= 0) return best;
        double cx = (window.Left + window.Right) / 2.0, cy = (window.Top + window.Bottom) / 2.0, nearest = double.MaxValue;
        for (int i = 0; i < monitors.Count; i++)
        {
            double dx = ((monitors[i].Left + monitors[i].Right) / 2.0) - cx, dy = ((monitors[i].Top + monitors[i].Bottom) / 2.0) - cy;
            double d = (dx * dx) + (dy * dy);
            if (d < nearest)
            {
                nearest = d;
                best = i;
            }
        }

        return best;
    }

    /// <summary>Turns physical pixels into device independent units with the dpi of a monitor (96 dpi is one to one).</summary>
    /// <param name="rect">The rectangle in pixels.</param>
    /// <param name="dpiX">The horizontal dpi of the monitor.</param>
    /// <param name="dpiY">The vertical dpi of the monitor.</param>
    /// <returns>The rectangle in units.</returns>
    public static DipRect ToDips(PxRect rect, double dpiX, double dpiY)
    {
        double sx = 96.0 / (dpiX > 0 ? dpiX : 96.0), sy = 96.0 / (dpiY > 0 ? dpiY : 96.0);
        return new DipRect(rect.Left * sx, rect.Top * sy, rect.Width * sx, rect.Height * sy);
    }

    /// <summary>Whether the window must be fitted to the monitor again: it is not exactly on it, and the change was not our own.</summary>
    /// <param name="window">The window in physical pixels.</param>
    /// <param name="monitor">The full rectangle of the monitor it belongs on.</param>
    /// <param name="ownChange">True while the window is being fitted by us (a message of our own call).</param>
    /// <returns>True to fit it again.</returns>
    public static bool NeedsRefit(PxRect window, PxRect monitor, bool ownChange) => !ownChange && window != monitor;

    /// <summary>Where the normal window goes when it leaves full screen: the place it had on its monitor, now on the monitor it is on, and kept inside it.</summary>
    /// <param name="saved">The normal bounds that were saved.</param>
    /// <param name="savedMonitor">The monitor they were on, in units.</param>
    /// <param name="nowMonitor">The monitor the window is on now, in units.</param>
    /// <returns>The bounds to restore.</returns>
    public static DipRect RestoreOnto(DipRect saved, DipRect savedMonitor, DipRect nowMonitor)
    {
        double width = Math.Min(saved.Width, nowMonitor.Width), height = Math.Min(saved.Height, nowMonitor.Height);
        double left = nowMonitor.Left + (saved.Left - savedMonitor.Left), top = nowMonitor.Top + (saved.Top - savedMonitor.Top);
        left = Math.Clamp(left, nowMonitor.Left, nowMonitor.Left + nowMonitor.Width - width);
        top = Math.Clamp(top, nowMonitor.Top, nowMonitor.Top + nowMonitor.Height - height);
        return new DipRect(left, top, width, height);
    }
}
