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
        new("source-control", "Source Control", "explorer", Directly: true),   // 2026-12-22, on the left as in Visual Studio (SideTabs.cs)
        new("sounds", "Sounds", "source-control", Directly: true),   // 2026-12-27, the sounds of the project and the packs
    ];

    /// <summary>
    /// The panels that are not shown until the person opens them from the View menu (M25): they are in no default layout, and a saved layout holds the ones that were
    /// opened. They come as a tab beside the Error List.
    /// </summary>
    public static readonly IReadOnlyList<LaterPanel> OnDemand =
    [
        new("keyboard", "Keyboard", "errors"),
        new("midi-devices", "MIDI Devices", "errors"),
        new("pad-mapping", "Pad Mapping", "errors"),
        new("midi-mappings", "MIDI Mappings", "errors"),
        new("midi-monitor", "MIDI Monitor", "errors"),
        new("patterns", "Patterns", "mixer", Directly: true),   // 2026-12-28, the strum of a guitar (StrumPanel.cs)
    ];

    /// <summary>
    /// The title a panel shows, by its id: a saved layout holds the title of the time it was saved, so a panel that was renamed gets its current title on load.
    /// The ids ("explorer") and every other saved value stay as they were.
    /// </summary>
    /// <param name="id">The panel id (content id) of the layout.</param>
    /// <param name="saved">The title the saved layout holds.</param>
    /// <returns>The title to show.</returns>
    public static string TitleOf(string? id, string? saved) => id switch
    {
        "explorer" => "Project",
        "source-control" => SourceControlTitle,   // a layout saved while the tab had another name
        _ => saved ?? string.Empty,
    };

    /// <summary>The title of the source control panel: the neutral one, because the panel serves every system.</summary>
    public const string SourceControlTitle = "Source Control";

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

    /// <summary>Gets or sets the layout of the panels in the Nectar layout, or null for its default one. Each layout keeps its own, so trying the other changes nothing here.</summary>
    public string? NectarDockXml { get; set; }

    /// <summary>Gets or sets the layout of the panels in AMPLE Metal, or null for its default one.</summary>
    public string? MetalDockXml { get; set; }

    /// <summary>Gets or sets whether <see cref="MetalDockXml"/> had its Assistant put under the song, its default place since 2026-12-27.</summary>
    public bool AssistantBelow { get; set; }

    /// <summary>The name of the panel layout of AMPLE Metal, for <see cref="DockOf"/> and <see cref="KeepDock"/>.</summary>
    public const string OfMetal = "metal";

    /// <summary>Gets or sets the parts of the lanes view of a song.</summary>
    public LanesLayout Lanes { get; set; } = new();

    /// <summary>The panels that are closed in the default Nectar layout, until the person asks for them.</summary>
    public static readonly IReadOnlyList<string> ClosedInNectar = ["errors", "buildlog", "songlog", "assistant", "templates", "outline", "source-control", "properties"];

    /// <summary>Gives the panel layout that is kept for a layout.</summary>
    /// <param name="layout">The value of the behaviour <c>layout</c>.</param>
    /// <returns>The XML, or null for the default.</returns>
    public string? DockOf(string layout) => layout == OfMetal ? MetalDockXml : layout == Workflow.Nectar ? NectarDockXml : DockXml;

    /// <summary>Keeps the panel layout of a layout.</summary>
    /// <param name="layout">The value of the behaviour <c>layout</c>.</param>
    /// <param name="xml">The XML, or null for the default.</param>
    public void KeepDock(string layout, string? xml)
    {
        if (layout == OfMetal) MetalDockXml = xml;
        else if (layout == Workflow.Nectar) NectarDockXml = xml;
        else DockXml = xml;
    }

    /// <summary>Gets or sets the height of the lower lane of the piano rolls (the user drags its top edge), or null for the default.</summary>
    public double? RollLaneHeight { get; set; }

    /// <summary>Gets or sets the height of a line of the Playlist, or null for the first one.</summary>
    public double? PlaylistLineHeight { get; set; }

    /// <summary>Gets or sets the height of a row of the channel rack, or null for the first one.</summary>
    public double? RackRowHeight { get; set; }

    /// <summary>Gets or sets how many bars the drawings in the channel rack have, or null for the first number.</summary>
    public int? RackBars { get; set; }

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

    /// <summary>Forgets the saved panel layout of a layout, so its default one is used (the window keeps its place and size).</summary>
    /// <param name="layout">The value of the behaviour <c>layout</c>.</param>
    public void ResetPanels(string layout = Workflow.Ample)
    {
        KeepDock(layout, null);
        if (layout is Workflow.Nectar or OfMetal) Lanes = new LanesLayout();
    }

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
        if (PlaylistLineHeight is { } line && (double.IsNaN(line) || line < 16 || line > PlaylistView.MostLine)) PlaylistLineHeight = null;
        if (RackRowHeight is { } row && (double.IsNaN(row) || row < 16 || row > SongRackView.MostRow)) RackRowHeight = null;
        if (RackBars is < 1 or > SongRackView.MostBars) RackBars = null;
        if (DockXml is { Length: > MaxDockXml }) DockXml = null;
        if (string.IsNullOrWhiteSpace(DockXml)) DockXml = null;
        if (NectarDockXml is { Length: > MaxDockXml } || string.IsNullOrWhiteSpace(NectarDockXml)) NectarDockXml = null;
        if (MetalDockXml is { Length: > MaxDockXml } || string.IsNullOrWhiteSpace(MetalDockXml)) MetalDockXml = null;
        Lanes ??= new LanesLayout();
        Lanes.Normalize();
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
/// <param name="Directly">Whether its tab comes right after that panel's; false: after the last tab.</param>
public sealed record LaterPanel(string Id, string Title, string NextTo, bool Directly = false);
