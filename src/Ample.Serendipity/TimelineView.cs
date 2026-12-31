using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The native arrangement: one lane per block that has parts (blocks without parts are not shown), a bar ruler on top and the parts as clips,
/// drawn with WPF's drawing context in Visual Studio 2022 dark colours. Dragging a clip moves it in whole bars, dragging its left or right edge
/// changes its start or length (at least one bar); <see cref="PartChanged"/> is raised once when the button is let go. A click on the ruler asks
/// to play from that bar, the wheel scrolls the lanes, Ctrl+wheel zooms the bars, Shift+wheel scrolls the time, Escape cancels a drag, a double
/// click on a clip opens its block. Delete does nothing here (no removal from the timeline).
/// </summary>
public sealed partial class TimelineView : FrameworkElement
{
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Brush HeaderBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush HeaderSelected = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x37, 0x3D)));
    private static readonly Brush RulerBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
    private static readonly Brush LaneAlt = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x23, 0x23, 0x24)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Brush Muted = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush LoopBand = Frozen(new SolidColorBrush(StudioTheme.Argb(0x1E, 0xFF, 0xB9, 0x00)));
    private static readonly Brush LoopBar = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xE5, 0xA0, 0x00)));
    private static readonly Brush SliceBand = Frozen(new SolidColorBrush(StudioTheme.Argb(0x1C, 0x5F, 0xB3, 0xFF)));   // the master slice: the accent blue of the web
    private static readonly Brush SliceBar = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)));
    private static readonly Pen SliceEdgePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)), 1));
    private static readonly Brush Played = Frozen(new SolidColorBrush(StudioTheme.Argb(0x22, 0x00, 0x7A, 0xCC)));
    private static readonly Pen BarLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen BeatLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2B, 0x2B, 0x2E)), 1));
    private static readonly Pen Divider = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen SelectedPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 2));
    private static readonly Pen Playhead = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 1.5));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface SmallFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    // clip colours per type family: notes, audio, voice, generated, effects, other
    private static readonly (Brush Fill, Pen Edge)[] Families =
    [
        Family(0x3A, 0x6E, 0xA5),
        Family(0x4A, 0x85, 0x4A),
        Family(0x7B, 0x5C, 0xA8),
        Family(0xA8, 0x6B, 0x32),
        Family(0x2F, 0x86, 0x86),
        Family(0x68, 0x68, 0x70),
    ];

    /// <summary>Gets or sets the colours of the groups of the song (AMPLE Metal).</summary>
    internal GroupColours Groups
    {
        get => groupColours;
        set
        {
            if (ReferenceEquals(value, groupColours)) return;
            groupColours = value;
            InvalidateVisual();
        }
    }

    private GroupColours groupColours = GroupColours.None;

    /// <summary>Gets or sets what gives the notes of a block as a small drawing (AMPLE Metal).</summary>
    internal Func<string, NoteArt?>? NoteArtOf { get; set; }

    private readonly ClipNotes clipNotes = new();

    private const double HeaderWidth = 180;
    private const double RulerHeight = 40;   // the strip of the sections (SectionHeight) and the ruler under it; the lanes start here
    private const double LaneHeight = 36;


    private readonly Dictionary<string, WavePyramid> clipWaves = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Block, double From, double To, Rect Box, int Level), StreamGeometry> clipShapes = [];
    private double waveTempo = 120;
    private bool showWaves = true;
    private List<Lane> lanes = [];

    /// <summary>
    /// Gets or sets whether the web mouse scheme is on (the setting "Mouse in the editors"): a drag on an empty spot of the lanes moves the view.
    /// In the Studio scheme a click there clears the selection. The middle and the right button move the view in both.
    /// </summary>
    public bool WebControls { get; set; }

    private Point? panFrom;
    private double panBars0, panY0;
    private MouseButton panButton;
    private BarAxis axis = new(null);
    private double barWidth = 28;
    private double scrollBars;   // first visible place in measures (BarAxis), which are bars in a song with one meter; 0 = bar 1
    private double scrollY;      // pixels
    private double? playBar;
    private LoopRange? loop;
    private LoopRange? loopDraft;      // the range while the ruler is dragged
    private SliceRange? slice;         // the master slice of the song (plan C2), or null
    private bool hasMaster;            // whether the song has a master block (the slice can be set)
    private (bool Left, SliceRange Start, int From, int To)? sliceDrag;   // an edge of the slice that is being dragged
    private double? rulerPress;        // where a press on the ruler started (x), until it is a click or a loop drag
    private int selectedPart = -1;
    private Drag? dragging;
    private long heldRevision;         // the text at the press of the drag (TextRevision)
    private AmpleDocument? shownSong;   // the song the lanes were made from
    private (string Block, int At)? gap;   // where the chosen clip was that was deleted: none is chosen, the arrows begin there

    /// <summary>Initializes a new instance of the <see cref="TimelineView"/> class.</summary>
    public TimelineView()
    {
        AddVisualChild(band);   // a layer without a parent is drawn, but a click on it reaches nobody
        AddVisualChild(above);
        AddVisualChild(head);
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
    }

    /// <summary>Delete was pressed on a selected clip: the block and the index of its part (the song removes it as one edit).</summary>
    public event Action<string, int>? PartRemoveRequested;

    /// <summary>
    /// A part was moved or resized: block, part index, new start bar (1-based), new length in bars and whether it was moved (else an edge was dragged).
    /// Raised once, when a drag ends.
    /// </summary>
    public event Action<string, int, int, int, bool>? PartChanged;

    /// <summary>The ruler was clicked: play from this bar (1-based, with a fraction).</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Raised when the loop range is set by dragging on the ruler, or cleared (null) by a right click on it.</summary>
    public event Action<LoopRange?>? LoopChanged;

    /// <summary>Gets the loop range that is set, or null.</summary>
    public LoopRange? Loop => loop;

    /// <summary>Sets or clears the loop range without raising <see cref="LoopChanged"/>.</summary>
    /// <param name="range">The range, or null.</param>
    public void SetLoop(LoopRange? range)
    {
        loop = range;
        InvalidateVisual();
    }

    /// <summary>Raised with a line for the person, for the status line of the window.</summary>
    public event Action<string>? Said;

    /// <summary>Gets or sets what counts the changes of the text: it tells whether the song is still that of the press of a drag.</summary>
    internal Func<long> TextRevision { get; set; } = () => 0;

    /// <summary>Gets or sets what shows the song as its text is now: the view gets a change a moment later.</summary>
    internal Action? ReadNow { get; set; }

    /// <summary>Gets or sets the song as its text is now; a key counts from it, see <see cref="ReadBeforeKey"/>.</summary>
    internal Func<AmpleDocument?>? SongNow { get; set; }

    /// <summary>A clip was double-clicked: the block's name.</summary>
    public event Action<string>? BlockOpened;

    /// <summary>Raised when the line of a block in the source is asked for (the menu of a clip and its key).</summary>
    public event Action<string>? SourceRequested;

    /// <summary>The selection changed (a block name, or null).</summary>
    public event Action<string?>? SelectionChanged;

    private enum DragMode
    {
        Move,
        Start,
        End,
    }

    /// <summary>Gets the selected block, or null.</summary>
    public string? SelectedBlock { get; private set; }

    /// <summary>Shows the parts of a song (after an edit or another song); the zoom, the scroll and the selection stay when the block is still there.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="controlBlocks">The blocks that make a control (they get a lane with their curve), or null for none.</param>
    public void Show(AmpleDocument doc, IReadOnlyList<string>? controlBlocks = null)
    {
        shownSong = doc;
        lanes = [.. doc.Blocks.Where(b => b.Parts.Count > 0).Select(b => new Lane(b.Name, b.Type, [.. b.Parts], TakeStart(doc, b), ClipPlaces.Flows(b)))];
        controls = [.. (controlBlocks ?? []).Where(c => lanes.All(l => l.Name != c))];
        slice = MasterSlice.Read(doc);
        hasMaster = MasterSlice.MasterOf(doc) is not null;
        sliceDrag = null;
        sections = SongSections.Read(doc.Lines);
        if (!Equals(axis.Project, doc.Project))
        {
            axis = new BarAxis(doc.Project);
            clipShapes.Clear();   // the same clip can lie on other times now
        }

        // a clip is held by its lane and its number, which can be another clip in this song
        if (dragging is { } d && (d.Lane >= lanes.Count || lanes[d.Lane].Name != d.Block || d.Part >= lanes[d.Lane].Parts.Count
            || lanes[d.Lane].Parts[d.Part].At != d.OrigAt || lanes[d.Lane].Parts[d.Part].Length != d.OrigLength))
        {
            dragging = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            Said?.Invoke(PlaylistView.SongChanged);
        }

        if (SelectedBlock is { } block)
        {
            if (lanes.Find(l => l.Name == block) is { } lane)
            {
                if (lane.Parts.Count <= selectedPart) selectedPart = -1;
            }
            else if (controls.Contains(block)) selectedPart = -1;   // the lane of a control has no clips
            else Select(null, -1);
        }

        ClampScroll();
        InvalidateVisual();
    }

    // where the take of a block starts on the song (BuildEngine.TakeStartBar); 1 when it cannot be told
    private static int TakeStart(AmpleDocument doc, BlockNode block)
    {
        try
        {
            return Ample.Engine.Engine.BuildEngine.TakeStartBar(doc, block);
        }
        catch (InvalidOperationException)
        {
            return 1;
        }
    }

    /// <summary>Gives the clips the waveforms of the blocks of the song that was built (a placed block's take starts at its first part,
    /// <see cref="ClipWaveSpan"/>).</summary>
    /// <param name="peaks">The waveform by block name (the master, with the empty name, is left out).</param>
    /// <param name="tempo">The tempo of the song that was built.</param>
    public void SetWaveforms(IReadOnlyDictionary<string, WavePeaks> peaks, double tempo)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        clipWaves.Clear();
        clipShapes.Clear();
        foreach ((string block, WavePeaks p) in peaks)
        {
            if (block.Length > 0 && p.Columns >= 2) clipWaves[block] = new WavePyramid(p);
        }

        waveTempo = tempo > 0 && double.IsFinite(tempo) ? tempo : 120;
        InvalidateVisual();
    }

    // plan C1: the controls of the song (a follow, curve or map block) get a lane below the clips with the curve of their latest take
    private IReadOnlyList<string> controls = [];
    private Dictionary<string, ControlLine> controlCurves = new(StringComparer.Ordinal);
    private double controlTempo = 120;
    private static readonly Brush ControlBack = Frozen(StudioTheme.Argb(0x14, 0x2E, 0xE6, 0xD6));
    private static readonly Pen ControlPen = FrozenPen(StudioTheme.Rgb(0x2E, 0xE6, 0xD6), 1.5);

    /// <summary>Gives the control lanes the curves of the song that was built.</summary>
    /// <param name="curves">The curve by block name.</param>
    /// <param name="tempo">The tempo of the song that was built.</param>
    public void SetControlCurves(IReadOnlyDictionary<string, ControlLine> curves, double tempo)
    {
        ArgumentNullException.ThrowIfNull(curves);
        controlCurves = new(curves, StringComparer.Ordinal);
        controlTempo = tempo > 0 && double.IsFinite(tempo) ? tempo : 120;
        InvalidateVisual();
    }

    private static Brush Frozen(Color c)
    {
        SolidColorBrush b = new(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c, double width)
    {
        Pen p = new(Frozen(c), width) { LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    // the control lanes: a band, the curve of the visible bars (one point a pixel column) and the name in the header
    private void DrawControlLanes(DrawingContext dc, double w, double h)
    {
        double secondsPerBar = axis.BeatsIn(0) * 60 / controlTempo;
        for (int k = 0; k < controls.Count; k++)
        {
            double y = LaneTop(lanes.Count + k);
            if (y > h || y + LaneHeight < RulerHeight) continue;
            dc.DrawRectangle(ControlBack, null, new Rect(HeaderWidth, y, Math.Max(0, w - HeaderWidth), LaneHeight));
            if (!controlCurves.TryGetValue(controls[k], out ControlLine? line)) continue;
            IReadOnlyList<Point> points = axis.Changes
                ? line.Points(axis, BarX, BarAt, HeaderWidth, w, y + 3, LaneHeight - 6)
                : line.Points(BarX(0), barWidth, secondsPerBar, HeaderWidth, w, y + 3, LaneHeight - 6);
            if (points.Count < 2) continue;
            StreamGeometry curve = new();
            using (StreamGeometryContext g = curve.Open())
            {
                g.BeginFigure(points[0], false, false);
                g.PolyLineTo([.. points.Skip(1)], true, true);
            }

            curve.Freeze();
            dc.DrawGeometry(null, ControlPen, curve);
        }
    }

    private void DrawControlHeaders(DrawingContext dc, double h, double dpi)
    {
        for (int k = 0; k < controls.Count; k++)
        {
            double y = LaneTop(lanes.Count + k);
            if (y > h || y + LaneHeight < RulerHeight) continue;
            if (controls[k] == SelectedBlock) dc.DrawRectangle(HeaderSelected, null, new Rect(0, y, HeaderWidth, LaneHeight));
            dc.DrawText(Text("⌇ " + controls[k], Face, 12, TextBrush, dpi, HeaderWidth - 16), new Point(8, y + 3));
            string kind = controlCurves.TryGetValue(controls[k], out ControlLine? line) && !string.IsNullOrEmpty(line.Unit) ? $"control in {line.Unit}" : "control";
            dc.DrawText(Text(kind, SmallFace, 10.5, Muted, dpi, HeaderWidth - 16), new Point(8, y + 19));
            dc.DrawLine(Divider, new Point(0, Math.Round(y + LaneHeight) - 0.5), new Point(HeaderWidth, Math.Round(y + LaneHeight) - 0.5));
        }
    }

    // the control lane under a y, or null
    private string? ControlAt(double y)
    {
        if (y < RulerHeight) return null;
        int row = (int)Math.Floor((y - RulerHeight + scrollY) / LaneHeight) - lanes.Count;
        return row >= 0 && row < controls.Count ? controls[row] : null;
    }

    /// <summary>Shows or hides the waveforms on the clips.</summary>
    /// <param name="shown">True to show them.</param>
    public void ShowWaveforms(bool shown)
    {
        showWaves = shown;
        InvalidateVisual();
    }

    /// <summary>Sets the bar that plays now (1-based, with a fraction), or null when nothing plays.</summary>
    public void SetPlayBar(double? bar)
    {
        if (playBar is null && bar is null) return;
        playBar = bar;
        DrawBand();   // only the two play layers: a full render of every lane, clip name and curve on each frame made playing lag (perf review #12)
        DrawHead();
    }

    /// <summary>How often the whole view was drawn (OnRender), for the test that playing moves only the play layers.</summary>
    internal int FullRenders { get; private set; }

    // three layers over what OnRender draws itself (the backgrounds, the grid lines, the loop and the slice): the played band, the clips and everything over them,
    // and the playhead. The band stays under the clips as it always was, and playing redraws only the band and the playhead.
    private readonly DrawingVisual band = new();
    private readonly DrawingVisual above = new();
    private readonly DrawingVisual head = new();

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 3;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => band,
        1 => above,
        2 => head,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <summary>The played part of the lanes, from the start to the playhead, under the clips.</summary>
    private void DrawBand()
    {
        using DrawingContext dc = band.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if (playBar is not { } now || now <= 1 || w <= 0 || h <= 0) return;
        double end = Math.Min(w, BarX(now - 1));
        if (end > HeaderWidth) dc.DrawRectangle(Played, null, new Rect(HeaderWidth, RulerHeight, end - HeaderWidth, Math.Max(0, h - RulerHeight)));
    }

    private readonly HeadGrab grab = new();

    private double? HeadX => playBar is { } now ? BarX(now - 1) : null;

    private bool OnHead(Point at) => HeadGrab.Over(at, HeadX, HeaderWidth, SectionHeight, RulerHeight);

    /// <summary>The playhead line over the lanes and its mark on the ruler, over everything.</summary>
    private void DrawHead()
    {
        using DrawingContext dc = head.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if ((grab.Bar ?? playBar) is not { } now || w <= 0 || h <= 0) return;
        double x = BarX(now - 1);
        if (x < HeaderWidth || x > w) return;
        dc.DrawLine(Playhead, new Point(x, RulerHeight), new Point(x, h));
        HeadGrab.DrawMark(dc, TextBrush, x, RulerHeight);
    }

    /// <summary>Selects a block by name (null: none) without raising <see cref="SelectionChanged"/>.</summary>
    public void SelectBlock(string? block)
    {
        if (SelectedBlock == block) return;
        SelectedBlock = block is not null && lanes.Any(l => l.Name == block) ? block : null;
        selectedPart = -1;
        gap = null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        FullRenders++;
        TellBars();
        TellRows();
        DrawBand();   // the scroll, zoom or size may have changed: the play layers follow
        DrawHead();
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            using DrawingContext none = above.RenderOpen();
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        double areaWidth = Math.Max(0, w - HeaderWidth);
        double areaHeight = Math.Max(0, h - RulerHeight);

        // lanes area: alternating lane backgrounds, beat and bar lines, played region, clips
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, RulerHeight, areaWidth, areaHeight)));
        for (int i = 0; i < lanes.Count; i++)
        {
            double y = LaneTop(i);
            if (y > h || y + LaneHeight < RulerHeight) continue;
            if (i % 2 == 1) dc.DrawRectangle(LaneAlt, null, new Rect(HeaderWidth, y, areaWidth, LaneHeight));
        }

        int label = LabelStep();
        int lineStep = barWidth >= 6 ? 1 : label;
        int firstBar = Math.Max(0, (int)Math.Floor(BarAt(HeaderWidth)));
        int lastBar = (int)Math.Ceiling(BarAt(w)) + 1;
        double beatWidth = barWidth / axis.BeatsIn(0);
        for (int bar = firstBar; bar <= lastBar; bar++)
        {
            double x = BarX(bar);
            if (beatWidth >= 8)
            {
                for (int beat = 1; beat < axis.BeatsIn(bar) - 1e-9; beat++)
                {
                    double bx = Math.Round(x + (beat * beatWidth)) + 0.5;
                    dc.DrawLine(BeatLine, new Point(bx, RulerHeight), new Point(bx, h));
                }
            }

            if (bar % lineStep != 0) continue;
            double lx = Math.Round(x) + 0.5;
            dc.DrawLine(BarLine, new Point(lx, RulerHeight), new Point(lx, h));
        }

        if ((loopDraft ?? loop) is { } shown)
        {
            LoopRange r = shown;
            double x1 = Math.Max(HeaderWidth, BarX(r.Start - 1)), x2 = Math.Min(w, BarX(r.End));
            if (x2 > x1) dc.DrawRectangle(LoopBand, null, new Rect(x1, RulerHeight, x2 - x1, areaHeight));
        }

        if (SliceShown() is { } sliced)
        {
            double x1 = Math.Max(HeaderWidth, BarX(sliced.From - 1)), x2 = Math.Min(w, BarX(sliced.To));
            if (x2 > x1) dc.DrawRectangle(SliceBand, null, new Rect(x1, RulerHeight, x2 - x1, areaHeight));
        }

        // the played band (its own layer) goes here; the clips and everything after them are drawn into the layer above it
        dc.Pop();
        using DrawingContext over = above.RenderOpen();
        dc = over;
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, RulerHeight, areaWidth, areaHeight)));
        for (int i = 0; i < lanes.Count; i++)
        {
            Lane lane = lanes[i];
            double y = LaneTop(i);
            if (y > h || y + LaneHeight < RulerHeight) continue;
            (Brush fill, Pen edge) = Families[FamilyOf(lane.Type)];
            for (int j = 0; j < lane.Parts.Count; j++)
            {
                (int at, int length) = Placement(i, j);
                Rect box = ClipRect(i, at, length);
                if (box.Right < HeaderWidth || box.Left > w) continue;
                bool chosen = lane.Name == SelectedBlock && (selectedPart < 0 || selectedPart == j);
                bool metal = StudioMaterials.On;
                if (metal) StudioMaterials.Clip(dc, box, Groups.OfBlock(lane.Name) ?? ((SolidColorBrush)fill).Color, chosen ? StudioMaterials.Chosen : null, false);
                else dc.DrawRoundedRectangle(fill, chosen ? SelectedPen : edge, box, 4, 4);
                Part part = lane.Parts[j];
                NoteArt? art = metal ? NoteArtOf?.Invoke(lane.Name) : null;
                if (art is not null) clipNotes.Draw(dc, lane.Name, art, (at, length), box, (HeaderWidth, w), barWidth, BarX, Groups.OfBlock(lane.Name) ?? ((SolidColorBrush)fill).Color);
                bool waved = art is null && showWaves && clipWaves.TryGetValue(lane.Name, out WavePyramid? wave)
                    && DrawClipWave(dc, lane.Name, ClipWaveSeconds(i, j), ClipWaveMap(i, j), new Rect(box.Left, box.Top + 11, box.Width, Math.Max(4, box.Height - 11)), wave, w);
                string name = part.Name.Length > 0 ? part.Name : lane.Name;
                if (part.Auto && length == part.Length) name += " (auto)";   // a resize writes a number instead of auto
                double textLeft = Math.Max(box.Left, HeaderWidth) + 6;
                double room = box.Right - 6 - textLeft;
                double textTop = waved || metal ? box.Top - 1 : box.Top + ((box.Height - 16) / 2);   // with a waveform the name goes to the top, the sound below it
                if (room >= 14) dc.DrawText(Text(name, SmallFace, waved || metal ? 10.5 : 11.5, metal ? StudioMaterials.DarkInkBrush : TextBrush, dpi, room), new Point(textLeft, textTop));
            }
        }

        DrawControlLanes(dc, w, h);
        dc.Pop();

        if (ShotFocus.Shows(this) && keyboardUsed) dc.DrawRectangle(null, SelectedPen, new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2)));   // the keyboard focus

        // ruler
        if (StudioMaterials.On) StudioMaterials.Plate(dc, new Rect(0, 0, w, RulerHeight), StudioMaterials.StripFace(null));
        else dc.DrawRectangle(RulerBack, null, new Rect(0, 0, w, RulerHeight));
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, areaWidth, RulerHeight)));
        foreach ((double at, double room, string text) in axis.Ruler(this, firstBar - (firstBar % label), lastBar, label))
        {
            double x = Math.Round(at) + 0.5;
            dc.DrawLine(BarLine, new Point(x, RulerHeight - 8), new Point(x, RulerHeight));
            if (room >= 10) dc.DrawText(Text(text, SmallFace, 11, Muted, dpi, room), new Point(x + 3, SectionHeight + 4));
        }

        if (SliceShown() is { } cut)
        {
            double x1 = Math.Max(HeaderWidth, BarX(cut.From - 1)), x2 = Math.Min(w, BarX(cut.To));
            if (x2 > x1) dc.DrawRectangle(SliceBar, null, new Rect(x1, SectionHeight, x2 - x1, 4));
            foreach (double edge in new[] { BarX(cut.From - 1), BarX(cut.To) })
            {
                if (edge >= HeaderWidth && edge <= w) dc.DrawRectangle(SliceBar, null, new Rect(edge - 2, SectionHeight, 4, RulerHeight - SectionHeight - 8));   // a handle to drag
            }
        }

        if ((loopDraft ?? loop) is { } looped)
        {
            LoopRange r = looped;
            double x1 = Math.Max(HeaderWidth, BarX(r.Start - 1)), x2 = Math.Min(w, BarX(r.End));
            if (x2 > x1) dc.DrawRectangle(LoopBar, null, new Rect(x1, RulerHeight - 6, x2 - x1, 6));
        }

        dc.Pop();

        // track headers: block name and type
        dc.DrawRectangle(HeaderBack, null, new Rect(0, RulerHeight, HeaderWidth, areaHeight));
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, HeaderWidth, areaHeight)));
        for (int i = 0; i < lanes.Count; i++)
        {
            double y = LaneTop(i);
            if (y > h || y + LaneHeight < RulerHeight) continue;
            if (lanes[i].Name == SelectedBlock) dc.DrawRectangle(HeaderSelected, null, new Rect(0, y, HeaderWidth, LaneHeight));
            dc.DrawText(Text(lanes[i].Name, Face, 12, TextBrush, dpi, HeaderWidth - 40), new Point(8, y + 3));
            dc.DrawText(Text(lanes[i].Type, SmallFace, 10.5, Muted, dpi, HeaderWidth - 40), new Point(8, y + 19));
            dc.DrawLine(Divider, new Point(0, Math.Round(y + LaneHeight) - 0.5), new Point(HeaderWidth, Math.Round(y + LaneHeight) - 0.5));
        }

        DrawControlHeaders(dc, h, dpi);
        dc.Pop();
        DrawHeaderButtons(dc, dpi);
        dc.DrawLine(Divider, new Point(HeaderWidth - 0.5, 0), new Point(HeaderWidth - 0.5, h));
        DrawArrangementExtras(dc, w, dpi);
        dc.DrawLine(Divider, new Point(0, RulerHeight - 0.5), new Point(w, RulerHeight - 0.5));
        if (lanes.Count == 0 && controls.Count == 0)
        {
            FormattedText empty = Text("No block has a placement (at <bar> for <bars>).", SmallFace, 12, Muted, dpi, Math.Max(20, areaWidth - 24));
            dc.DrawText(empty, new Point(HeaderWidth + 12, RulerHeight + 12));
        }
    }

    /// <summary>Raised when the master slice is set (the first and last bar; the last null for the end of the song) or cleared (null, null).</summary>
    public event Action<int?, int?>? SliceChanged;

    /// <summary>Gets the master slice of the song as the arrangement shows it, or null.</summary>
    public SliceRange? Slice => slice;

    // the number of bars of the song: the end of its last part
    private int SongBars() => Math.Max(1, lanes.SelectMany(l => l.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(1).Max());

    // the slice as it is drawn: the edge that is being dragged, else the slice of the song (to the end of the song when it has no last bar)
    private (int From, int To)? SliceShown() =>
        sliceDrag is { } d ? (d.From, d.To) : slice is { } s ? (s.From, Math.Max(s.From, s.To ?? SongBars())) : null;

    // an edge of the slice under an x on the ruler: true for the left edge, false for the right one, null for none
    private bool? SliceEdgeAt(double x)
    {
        if (slice is not { } s) return null;
        double left = BarX(s.From - 1), right = BarX(Math.Max(s.From, s.To ?? SongBars()));
        if (Math.Abs(x - left) <= 5) return true;
        if (Math.Abs(x - right) <= 5) return false;
        return null;
    }

    /// <summary>Gets the width of a bar in pixels.</summary>
    public double BarWidth => barWidth;

    /// <summary>Makes the bars wider (positive steps) or narrower around the middle of the lanes (plan C6, web "Wider bars" and "Narrower bars").</summary>
    /// <param name="steps">The steps (one is a factor of 1.2).</param>
    public void ZoomBars(double steps)
    {
        double middle = Math.Max(0, (ActualWidth - HeaderWidth) / 2);
        (barWidth, scrollBars) = ArrangementZoom.Zoom(barWidth, scrollBars, middle, steps);
        ClampScroll();
        InvalidateVisual();
    }

    // the buttons in the corner above the lane names: narrower, the width of a bar, wider, and the master slice (set from the chosen bars, clear); a slice button shows only
    // when it can do something
    private string? hoverHeaderButton;

    private IEnumerable<string> HeaderButtons()
    {
        yield return "narrower";
        yield return "wider";
        if (hasMaster && loop is not null) yield return "slice-set";
        if (slice is not null) yield return "slice-clear";
    }

    private static Rect HeaderButtonRect(string button) => button switch
    {
        "narrower" => new Rect(6, SectionHeight + 3, 20, RulerHeight - SectionHeight - 6),
        "wider" => new Rect(82, SectionHeight + 3, 20, RulerHeight - SectionHeight - 6),
        "slice-set" => new Rect(112, SectionHeight + 3, 26, RulerHeight - SectionHeight - 6),
        _ => new Rect(142, SectionHeight + 3, 26, RulerHeight - SectionHeight - 6),
    };

    private string? HeaderButtonAt(Point at) => HeaderButtons().FirstOrDefault(b => HeaderButtonRect(b).Contains(at));

    private void RunHeaderButton(string button)
    {
        switch (button)
        {
            case "slice-set" when loop is { } chosen: SliceChanged?.Invoke(chosen.Start, chosen.End); break;   // only these bars come out of the master
            case "slice-clear": SliceChanged?.Invoke(null, null); break;   // the whole song comes out of the master again
            case "wider": ZoomBars(1); break;
            case "narrower": ZoomBars(-1); break;
        }
    }

    private static string HeaderGlyph(string button) => button switch
    {
        "wider" => "+",
        "narrower" => "-",
        "slice-set" => "\u2702",
        _ => "\u2715",
    };

    private static string HeaderTip(string button) => button switch
    {
        "wider" => "Wider bars",
        "narrower" => "Narrower bars",
        "slice-set" => "Master slice = these bars: only the chosen bars come out of the master",
        _ => "Clear the master slice: the whole song comes out of the master again",
    };

    private void DrawHeaderButtons(DrawingContext dc, double dpi)
    {
        foreach (string button in HeaderButtons())
        {
            Rect box = HeaderButtonRect(button);
            dc.DrawRoundedRectangle(button == hoverHeaderButton ? HeaderSelected : null, button.StartsWith("slice", StringComparison.Ordinal) ? SliceEdgePen : Divider, box, 3, 3);
            FormattedText glyph = Text(HeaderGlyph(button), Face, 12, TextBrush, dpi, box.Width);
            dc.DrawText(glyph, new Point(box.X + ((box.Width - glyph.WidthIncludingTrailingWhitespace) / 2), box.Y + ((box.Height - glyph.Height) / 2)));
        }

        FormattedText width = Text(ArrangementZoom.Label(barWidth), SmallFace, 10.5, Muted, dpi, 52);
        dc.DrawText(width, new Point(54 - (width.WidthIncludingTrailingWhitespace / 2), SectionHeight + ((RulerHeight - SectionHeight - width.Height) / 2)));
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Point at = e.GetPosition(this);
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            // zoom around the bar under the mouse
            double anchor = at.X > HeaderWidth ? at.X : HeaderWidth;
            (barWidth, scrollBars) = ArrangementZoom.Zoom(barWidth, scrollBars, anchor - HeaderWidth, notches);
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            scrollBars -= notches * 60 / barWidth;
        }
        else
        {
            scrollY -= notches * LaneHeight;
        }

        ClampScroll();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        keyboardUsed = false;
        Point at = e.GetPosition(this);
        if (rulerFocused) SetRulerFocus(false);   // a click ends the keyboard stop of the ruler
        if (ArrangementMouseDown(e, at)) return;
        if (e.ChangedButton == MouseButton.Right && at.Y < RulerHeight && at.X > HeaderWidth && loop is not null)
        {
            loop = null;   // a right click on the ruler clears the loop range
            LoopChanged?.Invoke(null);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right && at.Y >= RulerHeight && at.X > HeaderWidth)
        {
            StartPan(at, e.ChangedButton);   // the middle or the right button moves the view in both schemes
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        if (at.Y < RulerHeight)
        {
            if (at.X <= HeaderWidth)
            {
                if (HeaderButtonAt(at) is { } button) RunHeaderButton(button);   // the buttons in the corner above the lane names
                return;
            }

            if (SliceEdgeAt(at.X) is { } left && slice is { } current)
            {
                (int from, int to) = MasterSlice.Drag(current, left, left ? current.From : current.To ?? SongBars(), SongBars());
                sliceDrag = (left, current, from, to);   // an edge of the master slice: dragged by whole bars
                CaptureMouse();
                return;
            }

            if (OnHead(at))
            {
                grab.Take(at.X, HeadX!.Value, playBar!.Value);
                CaptureMouse();
                return;
            }

            // a click seeks, a drag along the ruler sets the loop range (whole bars); the choice is made when the mouse moves or is released
            rulerPress = at.X;
            CaptureMouse();
            return;
        }

        int lane = LaneAt(at.Y);
        if (at.X < HeaderWidth)
        {
            PressHeader(at.Y);
            return;
        }

        if (ClipAt(at) is not { } hit)
        {
            Select(null, -1);
            if (WebControls && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) StartPan(at, MouseButton.Left);   // the web scheme: the empty lanes are dragged along
            InvalidateVisual();
            return;
        }

        Lane chosen = lanes[hit.Lane];
        if (e.ClickCount == 2)
        {
            dragging = null;
            TimingRequested?.Invoke(chosen.Name, hit.Part);   // a double click opens the exact timing of the clip, as on the web
            return;
        }

        Select(chosen.Name, hit.Part);
        HoldClip(at);
        CaptureMouse();
        InvalidateVisual();
    }

    // the clip under the mouse is held from here on
    internal void HoldClip(Point at)
    {
        if (ClipAt(at) is not { } hit) return;
        Part part = lanes[hit.Lane].Parts[hit.Part];
        heldRevision = TextRevision();
        dragging = new Drag(hit.Lane, hit.Part, lanes[hit.Lane].Name, hit.Mode, BarAt(at.X), part.At, part.Length, part.At, part.Length);
    }

    internal void DragClip(Point at)
    {
        if (dragging is not { } d) return;
        int delta = (int)Math.Round(BarAt(at.X) - d.GrabBar);
        (int nextAt, int nextLength) = d.Mode switch
        {
            DragMode.Move => ArrangementKeys.Moved(d.OrigAt, d.OrigLength, delta),
            DragMode.Start => StartDrag(d, delta),
            _ => ArrangementKeys.Resized(d.OrigAt, d.OrigLength, delta),
        };
        (nextAt, nextLength) = InRoom(lanes[d.Lane].Parts, d.Part, (d.OrigAt, d.OrigLength), (nextAt, nextLength), lanes[d.Lane].Flows);
        if (nextAt == d.At && nextLength == d.Length) return;
        dragging = d with { At = nextAt, Length = nextLength };
        InvalidateVisual();
    }

    internal void DropClip()
    {
        if (dragging is not null && TextRevision() != heldRevision) ReadNow?.Invoke();   // ends the drag when the clip is another one now
        Drag? done = dragging;
        dragging = null;   // cleared before the capture is released, so OnLostMouseCapture does not see a drag
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
        if (done is not { } d || (d.At == d.OrigAt && d.Length == d.OrigLength)) return;
        long before = TextRevision();
        Lane lane = lanes[d.Lane];
        PartChanged?.Invoke(d.Block, d.Part, d.At, d.Length, d.Mode == DragMode.Move);
        // the clip stands where it was put until the song is read again, so a next drag that begins before that holds the right place
        if (TextRevision() != before) lane.Parts[d.Part] = lane.Parts[d.Part] with { At = d.At, Length = d.Length };
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        string? overButton = HeaderButtonAt(at);
        if (overButton != hoverHeaderButton)
        {
            hoverHeaderButton = overButton;   // only the corner changes: a redraw when the button under the mouse changes, not per move
            Cursor = overButton is null ? null : Cursors.Hand;
            ToolTip = overButton is null ? null : HeaderTip(overButton);
            InvalidateVisual();
        }

        if (sliceDrag is { } sd)
        {
            int bar = (int)Math.Round(BarAt(at.X)) + (sd.Left ? 1 : 0);
            (int from, int to) = MasterSlice.Drag(sd.Start, sd.Left, bar, SongBars());
            if (from != sd.From || to != sd.To)
            {
                sliceDrag = (sd.Left, sd.Start, from, to);
                InvalidateVisual();
            }

            return;
        }

        if (panFrom is { } panStart)
        {
            scrollBars = panBars0 - ((at.X - panStart.X) / barWidth);
            scrollY = panY0 - (at.Y - panStart.Y);
            ClampScroll();
            InvalidateVisual();
            return;
        }

        if (grab.Held)
        {
            grab.MoveTo(at.X, HeaderWidth, ActualWidth, BarAt);
            DrawHead();
            return;
        }

        if (rulerPress is { } pressedAt)
        {
            if (Math.Abs(at.X - pressedAt) >= 4 || loopDraft is not null)
            {
                int from = (int)Math.Floor(BarAt(pressedAt)) + 1, to = (int)Math.Floor(BarAt(Math.Max(HeaderWidth, at.X))) + 1;
                LoopRange next = LoopRange.Of(from, to);
                if (loopDraft != next) { loopDraft = next; InvalidateVisual(); }
            }

            return;
        }

        if (dragging is not null)
        {
            DragClip(at);
            return;
        }

        Cursor = OnHead(at) ? Cursors.SizeWE : at.Y < RulerHeight && at.X > HeaderWidth
            ? Cursors.Hand
            : ClipAt(at) is { } hit ? (hit.Mode == DragMode.Move ? Cursors.SizeAll : Cursors.SizeWE) : null;
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (panFrom is not null)
        {
            if (e.ChangedButton != panButton) return;
            Point panStart = panFrom.Value;
            panFrom = null;   // cleared before the capture is released
            if (IsMouseCaptured) ReleaseMouseCapture();
            e.Handled = true;
            if (panButton == MouseButton.Right && (e.GetPosition(this) - panStart).Length < 4) ClipMenuAt(panStart);   // a right click without a drag: the clip menu
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        if (sliceDrag is { } edged)
        {
            sliceDrag = null;
            ReleaseMouseCapture();
            if (edged.From != edged.Start.From || edged.To != (edged.Start.To ?? SongBars()))
            {
                SliceChanged?.Invoke(edged.From, MasterSlice.StoredTo(edged.Start, edged.To, SongBars()));   // one edit when the edge is let go
            }

            InvalidateVisual();
            return;
        }

        if (grab.Held)
        {
            double? place = grab.Drop();
            ReleaseMouseCapture();
            if (place is { } to)
            {
                playBar = to;   // the line stays there until the playback says where it is
                SeekRequested?.Invoke(to);
            }

            DrawHead();
            return;
        }

        if (rulerPress is { } pressed)
        {
            rulerPress = null;
            LoopRange? made = loopDraft;
            loopDraft = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (made is { } range) { loop = range; LoopChanged?.Invoke(range); }
            else SeekRequested?.Invoke(Math.Max(1, BarAt(pressed) + 1));   // no drag: a click on the ruler seeks
            InvalidateVisual();
            return;
        }

        DropClip();
    }

    /// <inheritdoc/>
    private void StartPan(Point at, MouseButton button)
    {
        panFrom = at;
        panBars0 = scrollBars;
        panY0 = scrollY;
        panButton = button;
        CaptureMouse();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        panFrom = null;
        if (grab.Cancel()) DrawHead();   // Esc, or another window: the line goes on with the playback
        if (rulerPress is not null)
        {
            rulerPress = null;   // capture taken away: the ruler drag is cancelled
            loopDraft = null;
            InvalidateVisual();
        }

        if (dragging is null) return;
        dragging = null;   // capture taken away (another window, Alt+Tab): the drag is cancelled
        InvalidateVisual();
    }

    // A key counts from the song as its text is now. The view gets the song after the check, so a second key soon after the first would ask for the same goal again.
    private void ReadBeforeKey()
    {
        if (SongNow?.Invoke() is { } now && !ReferenceEquals(now, shownSong)) ReadNow?.Invoke();
    }

    internal void DeleteChosen()
    {
        ReadBeforeKey();
        if (SelectedBlock is { } block && selectedPart >= 0) RemovePart(block, selectedPart);
    }

    // the chosen clip that goes is let go, so a second Delete does nothing
    private void RemovePart(string block, int part)
    {
        int? at = lanes.Find(l => l.Name == block) is { } lane && part < lane.Parts.Count ? lane.Parts[part].At : null;
        long before = TextRevision();
        PartRemoveRequested?.Invoke(block, part);
        if (TextRevision() == before || SelectedBlock != block || selectedPart < part) return;
        if (selectedPart > part)
        {
            selectedPart--;
            return;
        }

        Select(block, -1);
        gap = at is { } was ? (block, was) : null;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && grab.Held)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
        else if (dragging is null && ArrangementKey(e))
        {
            keyboardUsed = true;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && dragging is not null)
        {
            dragging = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
        }
        else if (e.Key is Key.Delete or Key.Back)
        {
            // the selected clip is removed (one edit, through the song; the last clip of a block is refused there); handled so a window-wide Delete does not remove the block
            DeleteChosen();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SelectedBlock is { } opened)
        {
            BlockOpened?.Invoke(opened);
            e.Handled = true;
        }
        else if (KeyboardSelect(e.Key, Keyboard.Modifiers))
        {
            keyboardUsed = true;
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ClampScroll();
    }

    // a clip stays clear of the other clips of its block
    internal static (int At, int Length) InRoom(IReadOnlyList<Part> parts, int part, (int At, int Length) old, (int At, int Length) wish, bool flows)
    {
        List<(double At, double End)> others = [.. parts.Where((_, i) => i != part).Select(p => ((double)p.At, (double)p.At + p.Length))];
        int end = old.At + old.Length;
        if (flows && Ample.Language.ClipPlaces.InTurn(others.Append((old.At, end))))
        {
            (double to, double stop) = ClipRoom.Flowing(others, (old.At, end), (wish.At, wish.At + wish.Length), Math.Max(TimelineEdits.MaxBar + 1, end));
            return ((int)to, (int)(stop - to));
        }

        if (wish.Length == old.Length) return ((int)ClipRoom.Moved(others, old.At, old.Length, wish.At, Math.Max(TimelineEdits.MaxBar + 1, end)), old.Length);
        if (wish.At == old.At) return (old.At, (int)ClipRoom.End(others, old.At, end, wish.At + wish.Length) - old.At);
        int start = (int)ClipRoom.Start(others, old.At, end, wish.At);
        return (start, end - start);
    }

    private static (int At, int Length) StartDrag(Drag d, int delta)
    {
        int end = d.OrigAt + d.OrigLength - 1;   // the last bar stays where it is
        int start = Math.Clamp(d.OrigAt + delta, 1, end);
        return (start, end - start + 1);
    }

    private void Select(string? block, int part)
    {
        selectedPart = part;
        gap = null;
        System.Windows.Automation.AutomationProperties.SetItemStatus(this,
            block is null ? string.Empty : part >= 0 ? $"clip {block} {part + 1}" : "block " + block);   // what UI Automation reads as the state
        if (SelectedBlock == block) return;
        SelectedBlock = block;
        SelectionChanged?.Invoke(block);
    }

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "TimelineView", Places);

    /// <summary>Where the bars and the lanes stand now, for a UI test, in the words of <see cref="PlaylistView.Places"/>.</summary>
    internal string Places() => string.Join('\n', lanes.Select((lane, i) => string.Create(CultureInfo.InvariantCulture, $"line|{LaneTop(i)}|{LaneHeight}|{lane.Name}"))
        .Prepend(string.Create(CultureInfo.InvariantCulture, $"bars|{HeaderWidth}|{barWidth}|{scrollBars}")));

    private bool keyboardUsed;   // the focus ring shows after a key, not after a click

    // every clip as (lane, part) with its box in bars and lanes (x: start bar, y: lane)
    private IEnumerable<((int Lane, int Part) Item, Rect Box)> ClipBoxes()
    {
        for (int i = 0; i < lanes.Count; i++)
        {
            for (int j = 0; j < lanes[i].Parts.Count; j++)
            {
                Part p = lanes[i].Parts[j];
                yield return ((i, j), new Rect(p.At, i * 10, Math.Max(0.5, p.Length), 1));   // a lane is far apart in y, so up and down change the lane first
            }
        }
    }

    // keyboard: Tab and Shift+Tab go through the clips lane by lane (past the last one the focus leaves), Left and Right go to the clip before or after in the lane,
    // Up and Down to the nearest clip of the lane above or below
    internal bool KeyboardSelect(Key key, ModifierKeys mods)
    {
        ReadBeforeKey();
        List<((int Lane, int Part) Item, Rect Box)> boxes = [.. ClipBoxes()];
        if (boxes.Count == 0) return false;
        int lane = SelectedBlock is null ? -1 : lanes.FindIndex(l => l.Name == SelectedBlock);
        (int Lane, int Part)? current = lane >= 0 && selectedPart >= 0 ? (lane, selectedPart) : null;
        if (key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            List<(int Lane, int Part)?> order = [.. boxes.OrderBy(b => b.Item.Lane).ThenBy(b => b.Box.X).Select(b => ((int Lane, int Part)?)b.Item)];
            (int Lane, int Part)? next = KeyboardNav.Step(order, current, (mods & ModifierKeys.Shift) != 0);
            ChooseClip(next);
            return next is not null;
        }

        if (mods != ModifierKeys.None || key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        if (current is not { } now)
        {
            if (gap is { } left && left.Block == SelectedBlock && lane >= 0)
            {
                ChooseFrom(key, boxes, lane, left.At);
                return true;
            }

            ChooseClip(boxes.OrderBy(b => b.Item.Lane).ThenBy(b => b.Box.X).First().Item);
            return true;
        }

        Rect from = boxes.First(b => b.Item == now).Box;
        NavDirection direction = key switch { Key.Left => NavDirection.Left, Key.Right => NavDirection.Right, Key.Up => NavDirection.Up, _ => NavDirection.Down };
        IEnumerable<((int Lane, int Part) Item, Rect Box)> candidates = direction is NavDirection.Left or NavDirection.Right ? boxes.Where(b => b.Item.Lane == now.Lane) : boxes;
        if (KeyboardNav.Nearest(candidates.Select(b => (((int Lane, int Part)?)b.Item, b.Box)), from, direction) is { } target) ChooseClip(target);
        return true;
    }

    // the arrows after a Delete: in the lane the clip behind that place or before it, up and down the nearest of another lane
    private void ChooseFrom(Key key, List<((int Lane, int Part) Item, Rect Box)> boxes, int lane, int at)
    {
        if (key is Key.Left or Key.Right)
        {
            List<((int Lane, int Part) Item, Rect Box)> side = [.. boxes.Where(b => b.Item.Lane == lane && (key == Key.Right ? b.Box.X >= at : b.Box.X < at)).OrderBy(b => b.Box.X)];
            if (side.Count > 0) ChooseClip(side[key == Key.Right ? 0 : side.Count - 1].Item);
            return;
        }

        NavDirection direction = key == Key.Up ? NavDirection.Up : NavDirection.Down;
        if (KeyboardNav.Nearest(boxes.Select(b => (((int Lane, int Part)?)b.Item, b.Box)), new Rect(at, lane * 10, 0.5, 1), direction) is { } target) ChooseClip(target);
    }

    /// <summary>Chooses the block of the lane whose name was pressed; the lane of a control too.</summary>
    /// <param name="y">Where it was pressed.</param>
    internal void PressHeader(double y)
    {
        int lane = LaneAt(y);
        Select(lane >= 0 ? lanes[lane].Name : ControlAt(y), -1);
        InvalidateVisual();
    }

    internal void ChooseClip((int Lane, int Part)? clip)
    {
        if (clip is not { } c)
        {
            Select(null, -1);
            InvalidateVisual();
            return;
        }

        Select(lanes[c.Lane].Name, c.Part);
        // scroll the clip into view
        Part p = lanes[c.Lane].Parts[c.Part];
        double area = Math.Max(1, (ActualWidth - HeaderWidth) / barWidth), from = axis.Measures(p.At - 1), wide = axis.Measures(p.At - 1 + p.Length) - from;
        if (from < scrollBars || from + Math.Min(wide, area) > scrollBars + area) scrollBars = Math.Max(0, from - (area / 4));
        double top = c.Lane * LaneHeight, visible = Math.Max(LaneHeight, ActualHeight - RulerHeight);
        if (top < scrollY) scrollY = top;
        else if (top + LaneHeight > scrollY + visible) scrollY = top + LaneHeight - visible;
        ClampScroll();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        keyboardUsed = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private (int At, int Length) Placement(int lane, int part)
    {
        if (dragging is { } d && d.Lane == lane && d.Part == part) return (d.At, d.Length);
        Part p = lanes[lane].Parts[part];
        return (p.At, p.Length);
    }

    private double LaneTop(int lane) => RulerHeight + (lane * LaneHeight) - scrollY;

    private int LaneAt(double y)
    {
        if (y < RulerHeight) return -1;
        int lane = (int)Math.Floor((y - RulerHeight + scrollY) / LaneHeight);
        return lane >= 0 && lane < lanes.Count ? lane : -1;
    }

    // x of the left edge of a 0-based bar position (bar 1 starts at 0)
    internal double BarX(double bar0) => HeaderWidth + ((axis.Measures(bar0) - scrollBars) * barWidth);

    // the 0-based bar position under an x
    private double BarAt(double x) => axis.BarAt(scrollBars + ((x - HeaderWidth) / barWidth));

    // the bar of the take's sound that the left edge of a clip shows: the part's own start in the text, so the sound moves with the clip while it is
    // moved; while its start is dragged, the sound stays where it is in the song and the edge moves over it
    private int SoundAt(int lane, int part, int at) =>
        dragging is { Mode: DragMode.Start } d && d.Lane == lane && d.Part == part ? at : lanes[lane].Parts[part].At;

    /// <summary>
    /// The seconds of a block's take that a clip shows: a take starts at <paramref name="takeStart"/> (<c>BuildEngine.TakeStartBar</c>: the first part of a
    /// placed block, bar 1 for a block on the song's time), so the sound of bar <paramref name="soundAt"/> is <c>soundAt - takeStart</c> bars into it.
    /// Before the take starts the span is negative (nothing is drawn there).
    /// </summary>
    /// <param name="soundAt">The bar of the song whose sound the left edge of the clip shows.</param>
    /// <param name="length">The bars of the clip.</param>
    /// <param name="takeStart">The bar of the song where the take starts.</param>
    /// <param name="barSeconds">The seconds of a bar at the tempo of the build.</param>
    /// <returns>The start and the end in seconds of the take.</returns>
    internal static (double From, double To) ClipWaveSpan(double soundAt, double length, int takeStart, double barSeconds)
    {
        double from = (soundAt - takeStart) * barSeconds;
        return (from, from + (length * barSeconds));
    }

    /// <summary>The seconds of its block's take that a clip shows now (<see cref="ClipWaveSpan"/>, as long as the clip is now, also while it is dragged).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="part">The part of the lane.</param>
    /// <returns>The start and the end in seconds of the take.</returns>
    internal (double From, double To) ClipWaveSeconds(int lane, int part)
    {
        (int at, int length) = Placement(lane, part);
        int sound = SoundAt(lane, part, at), start = lanes[lane].TakeStart;
        return axis.Changes ? axis.TakeSpan(sound, length, start) : ClipWaveSpan(sound, length, start, axis.BeatsIn(0) * 60 / waveTempo);
    }

    // where the sound of the clip lies when the tempo or the meter changes: it moves with the clip
    private WaveMap? ClipWaveMap(int lane, int part)
    {
        int at = Placement(lane, part).At;
        return axis.MapOf(this, lanes[lane].TakeStart, at - SoundAt(lane, part, at));
    }

    // the sound of the clip (ClipWaveSeconds) drawn into the box;
    // only the visible part of the box, about one column per pixel, and the shape is kept until the box, the zoom or the waveforms change
    private bool DrawClipWave(DrawingContext dc, string block, (double From, double To) span, WaveMap? map, Rect box, WavePyramid wave, double width)
    {
        (double from, double to) = span;
        double left = Math.Max(box.Left, HeaderWidth), right = Math.Min(box.Right, width);
        if (right - left < 2 || to <= from || to <= 0 || from >= wave.Seconds) return false;
        int level = wave.LevelFor(to - from, box.Width);
        (string, double, double, Rect, int) key = (block, from, to, box, level);
        if (!clipShapes.TryGetValue(key, out StreamGeometry? shape))
        {
            if (clipShapes.Count > 512) clipShapes.Clear();   // zooming and scrolling make new boxes: start again instead of growing
            shape = ClipShape(wave, level, from, to, box, left, right, map);
            clipShapes[key] = shape;
        }

        (Brush fill, Pen outline) = WaveColors.For(block);   // every block its own colour, as in FL and the web app
        dc.DrawGeometry(fill, outline, shape);
        return true;
    }

    internal static StreamGeometry ClipShape(WavePyramid wave, int level, double from, double to, Rect box, double left, double right, WaveMap? map = null)
    {
        StreamGeometry shape = new();
        (float[] min, float[] max) = wave.Level(level);
        double span = to - from, visibleFrom = from + ((left - box.Left) / box.Width * span), visibleTo = from + ((right - box.Left) / box.Width * span);
        if (map is not null) (visibleFrom, visibleTo) = (map.TimeAt(left), map.TimeAt(right));
        if (WaveGeometry.ColumnRange(min.Length, wave.Seconds, visibleFrom, visibleTo) is { } range)
        {
            double perColumn = wave.Seconds / min.Length, middle = box.Top + (box.Height / 2), half = (box.Height / 2) - 1;
            double Across(double at) => map is null ? box.Left + (((at - from) / span) * box.Width) : map.XOf(at);
            double X(int i) => Math.Clamp(Across((i + 0.5) * perColumn), left, right);
            using StreamGeometryContext g = shape.Open();
            g.BeginFigure(new Point(X(range.First), middle - (max[range.First] * half)), true, true);
            for (int i = range.First + 1; i <= range.Last; i++) g.LineTo(new Point(X(i), middle - (max[i] * half)), true, false);
            for (int i = range.Last; i >= range.First; i--) g.LineTo(new Point(X(i), middle - (min[i] * half)), true, false);
        }

        shape.Freeze();
        return shape;
    }

    /// <summary>The block of a lane, or null past the last lane, for tests.</summary>
    internal string? LaneName(int lane) => lane >= 0 && lane < lanes.Count ? lanes[lane].Name : null;

    /// <summary>The box of a clip (a part of a lane) on the view, for tests.</summary>
    internal Rect ClipBox(int lane, int part)
    {
        (int at, int length) = Placement(lane, part);
        return ClipRect(lane, at, length);
    }

    private Rect ClipRect(int lane, int at, int length)
    {
        double left = BarX(at - 1), right = BarX(at - 1 + length);
        return new Rect(left + 1, LaneTop(lane) + 4, Math.Max(2, right - left - 2), LaneHeight - 8);
    }

    private (int Lane, int Part, DragMode Mode)? ClipAt(Point p)
    {
        if (p.X < HeaderWidth) return null;
        int lane = LaneAt(p.Y);
        if (lane < 0) return null;
        for (int j = lanes[lane].Parts.Count - 1; j >= 0; j--)
        {
            (int at, int length) = Placement(lane, j);
            Rect box = ClipRect(lane, at, length);
            if (!box.Contains(p)) continue;
            double edge = Math.Min(6, box.Width / 3);
            DragMode mode = p.X <= box.Left + edge ? DragMode.Start : p.X >= box.Right - edge ? DragMode.End : DragMode.Move;
            return (lane, j, mode);
        }

        return null;
    }

    // ruler labels at least about 36 px apart: every 1, 2, 4, 8, ... bars
    private int LabelStep()
    {
        int step = 1;
        while (step * barWidth < 36 && step < 4096) step *= 2;
        return step;
    }

    private double RowsHeight => (lanes.Count + controls.Count) * LaneHeight;

    private double RoomForRows => Math.Max(0, ActualHeight - RulerHeight);

    private void ClampScroll()
    {
        scrollY = Math.Clamp(scrollY, 0, Math.Max(0, RowsHeight - RoomForRows));
        scrollBars = Math.Clamp(scrollBars, 0, axis.Measures(TimelineEdits.MaxBar));
        if (double.IsNaN(scrollBars)) scrollBars = 0;
        if (double.IsNaN(scrollY)) scrollY = 0;
    }

    /// <summary>Gives the fill and the edge of a clip of a block type (the Playlist colours its clips the same way).</summary>
    internal static (Brush Fill, Pen Edge) ClipColours(string type) => Families[FamilyOf(type)];

    internal static int FamilyOf(string type)
    {
        string t = type.ToLowerInvariant();
        if (Has(t, "voice", "speech", "sing", "vocal", "choir", "tts", "flite")) return 2;
        if (Has(t, "midi", "sequencer", "tracker", "melody", "chord", "arp", "drum", "beat", "note", "bass", "pad", "synth", "piano")) return 0;
        if (Has(t, "ace", "musicgen", "gen")) return 3;
        if (Has(t, "sample", "audio", "wav", "loop", "stem", "record", "clip")) return 1;
        if (Has(t, "reverb", "delay", "eq", "compress", "duck", "filter", "gain", "mix", "bus", "autotune", "shift", "join", "fx", "chorus", "limit")) return 4;
        return 5;
    }

    private static bool Has(string text, params string[] words) => words.Any(word => text.Contains(word, StringComparison.Ordinal));

    private static FormattedText Text(string text, Typeface face, double size, Brush brush, double dpi, double width) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi)
        {
            MaxTextWidth = Math.Max(1, width),
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1,
        };

    private static (Brush Fill, Pen Edge) Family(byte r, byte g, byte b) =>
        (Frozen(new SolidColorBrush(StudioTheme.Rgb(r, g, b))), Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb((byte)(r * 0.7), (byte)(g * 0.7), (byte)(b * 0.7))), 1)));

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private sealed record Lane(string Name, string Type, List<Part> Parts, int TakeStart = 1, bool Flows = false);

    private readonly record struct Drag(int Lane, int Part, string Block, DragMode Mode, double GrabBar, int OrigAt, int OrigLength, int At, int Length);
}
