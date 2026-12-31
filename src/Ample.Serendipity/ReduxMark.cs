using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// The mark of AMPLE Redux, the journal that records every edit by itself: an R drawn as a history, of one family with <see cref="FluxMark"/>.
/// The work goes up from the dot where the idea starts, the bowl comes back to the line, and the leg goes on to now (docs/brand/redux).
/// </summary>
internal static class ReduxMark
{
    /// <summary>The lines of the small mark on a grid of 64.</summary>
    public const string SmallLines = "M18 50 V15 H32 A10 10 0 0 1 32 35 H18 M31 35 L45 51";

    /// <summary>The small mark in the colours of AMPLE, for a menu.</summary>
    /// <param name="size">The width and the height, in units.</param>
    /// <returns>The picture; it takes no clicks and has no name of its own.</returns>
    public static FrameworkElement SmallColour(double size) => FluxMark.SmallColour(size, SmallLines);
}
