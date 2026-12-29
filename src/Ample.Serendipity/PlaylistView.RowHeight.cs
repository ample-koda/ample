namespace Ample.Serendipity;

/// <summary>The height of the lines of the Playlist, which the person makes higher or lower: Ctrl+Shift and the wheel, as in the piano roll, or the keys in the bar of the view.</summary>
public sealed partial class PlaylistView
{
    /// <summary>The largest height of a line.</summary>
    internal const double MostLine = 160;

    /// <summary>The height of a line until the person chooses another.</summary>
    internal const double FirstLine = 36;

    private double builtLine;   // the height the rows were made with
    private double restSteps;   // the small steps of a touchpad that did not make a whole pixel yet

    /// <summary>Gets the smallest height of a line: the names and the keys of a line are whole in it.</summary>
    internal static double LeastLine => StudioMaterials.On ? StudioSizes.PlaylistLine : 36;

    /// <summary>Gets or sets the height that the person chose, for every song; null for <see cref="FirstLine"/>.</summary>
    public static double? LineHeightChoice { get; set; }

    /// <summary>Raised when the person chose another height.</summary>
    public static event Action<double>? LineHeightChosen;

    /// <summary>Gets the height of a line now.</summary>
    internal static double LineHeight => LineHeightChoice is { } chosen && double.IsFinite(chosen) ? Math.Clamp(chosen, LeastLine, Math.Max(LeastLine, MostLine)) : FirstLine;

    /// <summary>Makes the lines higher or lower, around the middle of the view.</summary>
    /// <param name="steps">The steps; a positive number is higher.</param>
    public void ZoomLines(double steps) => ZoomLines(steps, RulerHeight + (RoomForRows / 2));

    /// <summary>Makes the lines higher or lower; what stands at a y stays there.</summary>
    /// <param name="steps">The steps; a positive number is higher.</param>
    /// <param name="anchorY">The y.</param>
    internal void ZoomLines(double steps, double anchorY)
    {
        steps += restSteps;
        double wanted = LineHeight * Math.Pow(ArrangementZoom.Step, steps), next = Math.Clamp(Math.Round(wanted), LeastLine, MostLine);
        restSteps = next == LineHeight && wanted >= LeastLine && wanted <= MostLine ? steps : 0;
        if (next == LineHeight) return;
        LineHeightChoice = next;
        FollowLineHeight(anchorY);
        LineHeightChosen?.Invoke(next);
    }

    // makes the rows again when the height is not the one they were made with: also for a song that was not in view when it changed
    private void FollowLineHeight(double anchorY)
    {
        if (builtLine == LineHeight || rows.Count == 0) return;
        double y = Math.Clamp(anchorY - RulerHeight, 0, Math.Max(0, RoomForRows));
        int at = Math.Max(0, rows.FindLastIndex(r => r.Top <= scrollY + y));
        double part = Math.Clamp((scrollY + y - rows[at].Top) / rows[at].Height, 0, 1);
        BuildRows();
        at = Math.Min(at, rows.Count - 1);
        scrollY = rows[at].Top + (part * rows[at].Height) - y;
        ClampScroll();
        InvalidateVisual();
    }
}
