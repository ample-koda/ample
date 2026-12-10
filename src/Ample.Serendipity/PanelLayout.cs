namespace Ample.Serendipity;

/// <summary>
/// What is kept of the window between runs: the place of the window and the layout of the docking panels (the XML of the docking library).
/// It is checked on every load: a value from a file is never trusted.
/// </summary>
public sealed class PanelLayout
{
    /// <summary>
    /// The panels that came to the Studio after its first layouts were saved, in the order they came: a saved layout without one of them gets it as a tab next to
    /// the panel it names, so a new panel shows up after an update without a reset of the layout. Add a row for every panel added after a release.
    /// </summary>
    public static readonly IReadOnlyList<LaterPanel> LaterPanels =
    [
        new("buildlog", "Build Log", "errors"),   // 2026-11-26, plan/native-studio-build-log.md BL1
        new("songlog", "Song Log", "errors"),   // 2026-11-26, plan/native-studio-gaps.md O2
        new("assistant", "Assistant", "errors"),   // 2026-11-26, plan/native-studio-gaps.md R1
        new("templates", "Templates", "explorer"),   // 2026-11-27, the web's Templates tab (agent OS)
        new("outline", "Outline", "explorer"),   // 2026-11-27, the web's Structure tab: branches, tags, blocks (agent OS)
    ];

    /// <summary>The later panels a layout does not have at all (a panel that is there but hidden was closed by the person and is not added again).</summary>
    /// <param name="present">The ids of the panels of the layout, hidden ones too.</param>
    /// <returns>The panels to add, in the order of the table.</returns>
    public static IReadOnlyList<LaterPanel> Missing(IEnumerable<string> present)
    {
        HashSet<string> have = new(present ?? [], StringComparer.Ordinal);
        return [.. LaterPanels.Where(p => !have.Contains(p.Id))];
    }

    /// <summary>The smallest window that is restored.</summary>
    public const double MinWindowWidth = 640, MinWindowHeight = 420;

    /// <summary>The longest layout XML that is kept (a bigger one is not a layout of this window).</summary>
    public const int MaxDockXml = 200_000;

    /// <summary>Gets or sets the layout of the panels as the docking library writes it, or null for the default layout.</summary>
    public string? DockXml { get; set; }

    /// <summary>Gets or sets the height of the lower lane of the piano rolls (the user drags its top edge), or null for the default.</summary>
    public double? RollLaneHeight { get; set; }

    /// <summary>Gets or sets the left edge of the window when it is not maximized, or null for the default place.</summary>
    public double? WindowLeft { get; set; }

    /// <summary>Gets or sets the top edge of the window, or null.</summary>
    public double? WindowTop { get; set; }

    /// <summary>Gets or sets the width of the window, or null.</summary>
    public double? WindowWidth { get; set; }

    /// <summary>Gets or sets the height of the window, or null.</summary>
    public double? WindowHeight { get; set; }

    /// <summary>Gets or sets whether the window was maximized.</summary>
    public bool Maximized { get; set; }

    /// <summary>Forgets the saved panel layout, so the default one is used (the window keeps its place and size).</summary>
    public void ResetPanels() => DockXml = null;

    /// <summary>
    /// Tells whether a window at this place can still be grabbed: at least a piece of its title bar is on a screen that exists now (a monitor
    /// that was unplugged leaves windows at places that are on no screen).
    /// </summary>
    /// <param name="left">The left edge.</param>
    /// <param name="top">The top edge.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="screenLeft">The left edge of the virtual screen.</param>
    /// <param name="screenTop">The top edge of the virtual screen.</param>
    /// <param name="screenWidth">The width of the virtual screen.</param>
    /// <param name="screenHeight">The height of the virtual screen.</param>
    /// <returns>True when the window can be reached.</returns>
    public static bool IsReachable(double left, double top, double width, double height, double screenLeft, double screenTop, double screenWidth, double screenHeight)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height) || width < 100 || height < 50) return false;
        double overlapX = Math.Min(left + width, screenLeft + screenWidth) - Math.Max(left, screenLeft);
        double overlapY = Math.Min(top + 40, screenTop + screenHeight) - Math.Max(top, screenTop);
        return overlapX >= 120 && overlapY >= 20;
    }

    /// <summary>
    /// Makes the layout safe to apply: a window place that is too small or not on a screen that exists is dropped (back to the default place),
    /// and a layout XML that is too long is dropped.
    /// </summary>
    /// <param name="screenLeft">The left edge of the virtual screen.</param>
    /// <param name="screenTop">The top edge of the virtual screen.</param>
    /// <param name="screenWidth">The width of the virtual screen.</param>
    /// <param name="screenHeight">The height of the virtual screen.</param>
    public void Normalize(double screenLeft, double screenTop, double screenWidth, double screenHeight)
    {
        if (RollLaneHeight is { } lane && (double.IsNaN(lane) || lane < 80 || lane > 2000)) RollLaneHeight = null;
        if (DockXml is { Length: > MaxDockXml }) DockXml = null;
        if (string.IsNullOrWhiteSpace(DockXml)) DockXml = null;
        if (WindowLeft is not { } left || WindowTop is not { } top || WindowWidth is not { } width || WindowHeight is not { } height
            || width < MinWindowWidth || height < MinWindowHeight
            || !IsReachable(left, top, width, height, screenLeft, screenTop, screenWidth, screenHeight))
        {
            WindowLeft = WindowTop = WindowWidth = WindowHeight = null;
        }
    }
}

/// <summary>A panel that came to the Studio after its first layouts were saved.</summary>
/// <param name="Id">The id of the panel (its ContentId).</param>
/// <param name="Title">The title of its tab.</param>
/// <param name="NextTo">The panel it goes next to as a tab.</param>
public sealed record LaterPanel(string Id, string Title, string NextTo);
