using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The native piano roll: draws the notes of one notes text with WPF's drawing context (no element per note). A click on an empty spot adds a note as long as the
/// last one that was touched (first: one grid step), a drag moves the notes (time snapped to the grid, pitch by row), Shift and a drag copies them, a drag on the
/// right edge resizes, the right button wipes every note it passes, Delete removes, a drag on an empty spot selects with a rubber band. Ctrl+A selects all, the
/// arrows move the selection, the wheel scrolls (Shift: time, Ctrl: zoom time). The length of the last note, the copy and the wipe need <see cref="FullGestures"/>.
/// A lane under the grid shows the velocity of every note as a bar; dragging a bar changes it (of all selected notes together when the bar's note is selected).
/// The text stays the truth: after each finished gesture <see cref="NotesChanged"/> carries the new text and the host writes it (and undoes it).
/// A note may go over a bar line: it is one note here and tied pieces in the text (<see cref="RollTies"/>).
/// </summary>
public sealed partial class PianoRollView : FrameworkElement
{
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Brush BlackRow = RowBrush(0x16, 0x30);
    private static readonly Brush WhiteRow = RowBrush(0x26, 0x00);
    private static readonly Brush KeyHover = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5A, 0x8C, 0xB8)));
    private static readonly Brush OutsideBars = Frozen(new SolidColorBrush(StudioTheme.Argb(0x60, 0x00, 0x00, 0x00)));
    private static readonly Brush KeysBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush WhiteKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3C, 0x3C, 0x3F)));
    private static readonly Brush BlackKey = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x16, 0x16, 0x17)));
    private static readonly Brush KeyLit = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)));
    private static readonly Brush LabelBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush RulerText = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xCC, 0xCC, 0xCC)));
    private static readonly Brush BandFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x30, 0x37, 0x94, 0xFF)));
    private static readonly Pen BandPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)), 1));
    private static readonly Pen BarPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen BeatPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
    private static readonly Pen StepPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x26, 0x26, 0x28)), 1));
    private static readonly Pen OctavePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)), 1));

    // the lines of the grid: four strengths that stay apart in every theme and in high contrast (there a grey of the palette would all become one colour)
    private static readonly Pen GridStep = GridLine(0x30, 0.22, 1, true);
    private static readonly Pen GridBeat = GridLine(0x50, 0.42, 1);
    private static readonly Pen GridOctave = GridLine(0x5C, 0.62, 1);
    private static readonly Pen GridBar = GridLine(0x70, 0.85, 1.5);
    private static readonly Pen KeySplit = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
    private static readonly Pen NoteBorder = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5C, 0xB8, 0xFF)), 1));
    private static readonly Pen SelectedBorder = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xE0, 0xF0, 0xFF)), 1.5));
    private static readonly Pen PlayPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71)), 1.5));
    private static readonly Brush LaneBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush[] NoteFill = Fills(0x00, 0x7A, 0xCC);
    private static readonly Brush[] SelectedFill = Fills(0x37, 0x94, 0xFF);
    private static readonly Pen MetalNoteBorder = StudioMaterials.Edge;
    private static readonly Dictionary<Color, (Brush[] Fill, Brush[] Selected)> TintedFills = [];
    private Brush[] noteFill = NoteFill, selectedFill = SelectedFill;
    private Color? tint;

    /// <summary>Gets or sets the colour of the notes: that of the group of the block (AMPLE Metal), or null for the colour of the view.</summary>
    internal Color? Tint
    {
        get => tint;
        set
        {
            if (tint == value) return;
            tint = value;
            (noteFill, selectedFill) = value is { } c ? FillsOf(c) : (NoteFill, SelectedFill);
            InvalidateVisual();
        }
    }

    private static (Brush[] Fill, Brush[] Selected) FillsOf(Color c)
    {
        if (TintedFills.TryGetValue(c, out (Brush[], Brush[]) made)) return made;
        Color light = StudioMaterials.Mix(c, Colors.White, 0.45);
        return TintedFills[c] = (Fills(c.R, c.G, c.B), Fills(light.R, light.G, light.B));
    }

    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface BoldFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static Color ContrastLine(double part)
    {
        ContrastPalette palette = ContrastPalette.OfWindows();
        return StudioMaterials.Mix(palette.Window, palette.Text, part);
    }

    private static Brush RowBrush(byte grey, byte contrastAlpha) => Frozen(new SolidColorBrush(StudioTheme.HighContrast ? Color.FromArgb(contrastAlpha, ContrastLine(1).R, ContrastLine(1).G, ContrastLine(1).B) : StudioTheme.Rgb(grey, grey, grey)));

    private static Pen GridLine(byte grey, double contrast, double width, bool dotted = false)
    {
        Pen pen = new(new SolidColorBrush(StudioTheme.HighContrast ? ContrastLine(contrast) : StudioTheme.Rgb(grey, grey, grey)), width);
        if (dotted && StudioTheme.HighContrast) pen.DashStyle = DashStyles.Dot;
        return Frozen(pen);
    }

    /// <summary>The width of the column of keys at the left of the roll.</summary>
    internal const double KeysWidth = 68;
    private const double RulerHeight = 22;
    private double RowHeight => rowHeight;
    private const double MinLaneHeight = 80;
    private double laneHeight = LaneHeightDefault;
    private double LaneTabHeight => SecondRow().Length > 0 ? 40 : 22;   // two rows of tabs for a field with a curve, one for the others
    private const double CurveGrab = 7;
    private const double LaneGrab = 4;
    private const double EdgeGrab = 6;
    private const double DragStart = 4;
    private const int DefaultVelocity = 96;

    private readonly List<EditNote> notes = [];
    private List<string> unread = [];
    private RollBars grid = RollBars.Of(4);
    private int bars = 1;
    private double pixelsPerBeat = 40;
    private double scrollX, scrollY;
    private bool scrolledOnce;
    private double gridBeats = 0.25;
    private double? playBar;
    private int lastVelocity = DefaultVelocity;
    private int? litKey;
    private string? lastText;

    private Mode mode = Mode.None;
    private Point downAt, mouseAt;
    private EditNote? grabbed;
    private Dictionary<EditNote, (double Start, double Length, int Pitch)> origin = [];
    private Dictionary<EditNote, int> velocityOrigin = [];
    private LaneField laneField = LaneField.Velocity;
    private bool curveMode;
    private bool pitchZoom;
    private (EditNote Note, int Index)? curveGrab;
    private Dictionary<EditNote, string> markOrigin = [];
    private static readonly Brush CurveSpan = Frozen(new SolidColorBrush(StudioTheme.Argb(0x28, 0x5F, 0xB3, 0xFF)));
    private static readonly Brush DimBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5A, 0x5A, 0x5A)));
    private static readonly Pen CurvePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x9F, 0xD3, 0xFF)), 1.5));
    private HashSet<EditNote> bandBase = [];
    private int lastPreviewPitch = -1;

    private enum Mode { None, Pending, Band, Move, Resize, Key, Velocity, Pan, Ruler, Ramp, Curve, LaneSize, Erase, ResizeLeft, Paint, Slice, ZoomBox, Scrub, RowZoom }

    /// <summary>
    /// Gets or sets whether the web mouse scheme is on (the setting "Mouse in the editors"): a drag on an empty spot moves the view and Shift and a drag selects.
    /// In the Studio scheme a drag on an empty spot selects. The middle button moves the view in both.
    /// </summary>
    public bool WebControls { get; set; } = WebControlsDefault;

    /// <summary>Gets or sets the mouse scheme a new roll begins with (the Studio sets the one of the settings).</summary>
    public static bool WebControlsDefault { get; set; }

    /// <summary>Gets or sets the strength of Quantize a new roll begins with (the Studio sets the one of the settings).</summary>
    public static double QuantizeStrengthDefault { get; set; } = 1;

    private bool pressShift;          // Shift was held when the empty spot was pressed
    private double panX0, panY0;      // the scroll when a pan started
    private MouseButton panButton;

    private static List<RollItem> clipboard = [];   // copied notes, shared by every roll (the main view and the roll window), so a copy can go to another clip
    private static readonly Brush LoopFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x30, 0x5F, 0xB3, 0xFF)));
    private static readonly Brush LoopShade = Frozen(new SolidColorBrush(StudioTheme.Argb(0x12, 0x5F, 0xB3, 0xFF)));
    private static readonly Pen LoopPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)), 2));
    private LoopRange? loop;
    private LoopRange? rulerDraft;
    private double rulerFrom;
    private (double Beat, int Velocity) rampFrom;
    private System.Windows.Threading.DispatcherTimer? wheelCommit;
    private double quantizeStrength = Math.Clamp(QuantizeStrengthDefault, 0.1, 1);

    /// <summary>Gets or sets the person's own keys (the window sets it): the roll runs its keys (copy, paste, duplicate, quantize, split) from the key map with them.</summary>
    /// <summary>Gets or sets the height a new roll gives its lower lane (the Studio sets the saved one).</summary>
    public static double LaneHeightDefault { get; set; } = 80;

    /// <summary>Raised when the user has dragged the lane to a new height (the Studio saves it in its layout).</summary>
    public static event Action<double>? LaneHeightChanged;

    /// <summary>Gets or sets the height of the lower lane, kept between 80 and half of the roll.</summary>
    public double LaneHeight
    {
        get => laneHeight;
        set
        {
            double max = Math.Max(MinLaneHeight, (ActualHeight - RulerHeight) / 2);
            double next = Math.Clamp(value, MinLaneHeight, ActualHeight > 0 ? max : 2000);
            if (next == laneHeight) return;
            laneHeight = next;
            InvalidateVisual();
        }
    }

    public static Func<IReadOnlyDictionary<string, string>?> OwnKeys { get; set; } = () => null;

    /// <summary>Gets or sets how far Quantize moves a note towards the grid (0.1 to 1; the setting "Quantize strength").</summary>
    public double QuantizeStrength
    {
        get => quantizeStrength;
        set => quantizeStrength = double.IsFinite(value) ? Math.Clamp(value, 0.1, 1) : 1;
    }

    /// <summary>Raised when the ruler is dragged (the bars to loop) or right-clicked (null: no loop); the song loops those bars, as the arrangement's loop does.</summary>
    public event Action<LoopRange?>? LoopRequested;

    /// <summary>Raised with a bar (1-based, with a fraction) when the ruler is clicked: the song plays from there.</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Raised when a right click with the Play tool asks to stop playing.</summary>
    public event Action? StopRequested;

    /// <summary>Shows the loop of the song as a bracket on the ruler (null: none).</summary>
    /// <param name="range">The bars.</param>
    public void SetLoop(LoopRange? range)
    {
        if (loop == range) return;
        loop = range;
        InvalidateVisual();
    }

    /// <summary>Raised with the formatted notes text after each finished gesture (never during a drag).</summary>
    public event Action<string>? NotesChanged;

    /// <summary>Raised when a read-only roll took an edit back (the host says why).</summary>
    public event Action? EditRefused;

    /// <summary>Gets or sets whether the roll only shows its notes (what a pipeline makes): a note can be selected, an edit is taken back.</summary>
    public bool ReadOnly { get; set; }

    private string? shownFormatted;   // the shown notes as this roll writes them (see RaiseChanged)

    /// <summary>Raised with a MIDI pitch when a key is clicked or a note is added or grabbed, so the host can play it.</summary>
    public event Action<int>? NotePreviewRequested;

    /// <summary>Creates the view.</summary>
    public PianoRollView()
    {
        AddVisualChild(head);
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    /// <summary>Gets or sets the grid step in beats (1, 0.5, 0.25, 1/3 ...): the time snap and the length of the first note. <see cref="UseSnap"/> sets it by name.</summary>
    public double GridBeats
    {
        get => gridBeats;
        set
        {
            double next = double.IsFinite(value) && value > 0 ? Math.Clamp(value, 1.0 / 64, 16) : 0.25;
            if (next == gridBeats) return;
            gridBeats = next;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets how many bars at the start of the notes the clip hides (<see cref="ClipWindow"/>): they are shown in the shade, as those behind the end, and can be edited.</summary>
    public int HiddenBars
    {
        get => hiddenBars;
        set
        {
            if (hiddenBars == value) return;
            hiddenBars = value;
            InvalidateVisual();
        }
    }

    private int hiddenBars;

    /// <summary>Gets where the shade over the hidden bars ends, the left side of the grid when none is hidden.</summary>
    internal double ShadeEnd => hiddenBars > 0 ? XOf(grid.Start(hiddenBars + 1)) : GridLeft;

    /// <summary>Shows a notes text in bars of a length (a number of beats) or in the bars of a clip (<paramref name="meter"/>), over at least <paramref name="bars"/> bars.
    /// The scroll position stays; the selection stays when the text is the one this view raised last.</summary>
    public void Show(string notesText, RollBars meter, int bars)
    {
        ArgumentNullException.ThrowIfNull(meter);
        int shownBars = Math.Max(1, bars);
        if (mode != Mode.None) CancelGesture();
        if (lastText is not null && string.Equals(notesText, lastText, StringComparison.Ordinal) && meter.Identity == grid.Identity)
        {
            this.bars = shownBars;
            ClampScroll();
            InvalidateVisual();
            return;
        }

        grid = meter;
        this.bars = shownBars;
        (List<RollNote> parsed, List<string> rest) = NotesText.Parse(notesText ?? string.Empty);
        notes.Clear();
        notes.AddRange(RollTies.Read(parsed, meter));   // the pieces of a note over a bar line are one note here
        unread = rest;
        lastText = notesText;
        shownFormatted = NotesText.Format(RollTies.Write(notes, meter), unread);
        RefreshSnap();
        hoverSpot = null;
        if (!scrolledOnce && ActualHeight > 0)
        {
            ScrollToNotes();
            scrolledOnce = true;
        }

        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Sets the bar that plays now (1-based, with a fraction), or null when nothing plays.</summary>
    public void SetPlayBar(double? bar)
    {
        if (playBar is null && bar is null) return;
        playBar = bar;
        DrawHead();   // only the playhead layer: a full render of every row, note, key label and lane on each frame made playing lag (perf review #12)
    }

    /// <summary>How often the whole roll was drawn (OnRender), for the test that playing moves only the playhead layer.</summary>
    internal int FullRenders { get; private set; }

    private readonly DrawingVisual head = new();

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? head : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>The layer over the roll that moves while a song plays: the playhead line over the grid and on the ruler.</summary>
    private void DrawHead()
    {
        using DrawingContext dc = head.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if (playBar is not { } now || w <= KeysWidth || h <= RulerHeight + laneHeight) return;
        double x = XOf(grid.At(now));
        if (x < GridLeft || x > w) return;
        dc.DrawLine(PlayPen, new Point(x, 0), new Point(x, RulerHeight));
        dc.DrawLine(PlayPen, new Point(x, GridTop), new Point(x, GridBottom));
    }

    // ---------- geometry ----------

    private double GridLeft => KeysWidth;

    /// <summary>Gets or sets the step of every note of a pipeline the roll shows (NT18), in the order of the text, or null: a note then says on hover which step
    /// made it.</summary>
    public IReadOnlyList<string>? Steps { get; set; }

    // NT18: the hover tip of a note of a pipeline. The roll is one element, so a ToolTip property set while the mouse is already over it never opens (seen on the
    // test VM, 2026-12-01): the tip is a ToolTip of its own, opened and closed here, at the mouse
    private readonly System.Windows.Controls.ToolTip whyTip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    /// <summary>Gets the text of the hover tip that is open now, or null (tests).</summary>
    public string? OpenWhyTip => whyTip.IsOpen ? whyTip.Content as string : null;

    /// <summary>Opens the hover tip of a note with this text at the mouse, moves it when the text changes, or closes it for null.</summary>
    /// <param name="tip">The text, or null.</param>
    public void ShowWhyTip(string? tip)
    {
        if (tip is null)
        {
            whyTip.IsOpen = false;
            return;
        }

        if (whyTip.IsOpen && Equals(whyTip.Content, tip)) return;
        whyTip.IsOpen = false;   // closed and opened again, so it moves to the note under the mouse
        whyTip.Content = tip;
        whyTip.PlacementTarget = this;
        whyTip.IsOpen = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        whyTip.IsOpen = false;
        ShowSpot(null);
        if (hoverKey is not null)
        {
            hoverKey = null;
            InvalidateVisual();
        }

        if (mode == Mode.None) Say(null);
        base.OnMouseLeave(e);
    }

    /// <summary>Gets every note of the roll, in beats from the start of the clip (the roll's own Play).</summary>
    public IReadOnlyList<ToolNote> AllNotes => [.. notes.Select(n => new ToolNote(n.Start, n.Length, n.Pitch, n.Velocity))];

    /// <summary>Gets the length the roll shows, in beats (its bars).</summary>
    public double LengthBeats => grid.Start(bars + 1);

    /// <summary>Gets the places of the selected notes in the order of the shown text (NT18: the steps of a pipeline are in that order); a tied note is its first piece.</summary>
    public IReadOnlyList<int> SelectedIndexes => Steps is null ? SelectedPlaces : [.. notes.Where(n => n.Selected && n.TextIndex >= 0).Select(n => n.TextIndex)];

    private int[] SelectedPlaces => [.. notes.Select((n, i) => (n, i)).Where(x => x.n.Selected).Select(x => x.i)];

    /// <summary>Gets the notes that are selected, in beats from the start of the clip (for the tools of the roll: arpeggiate, the riff machine).</summary>
    public IReadOnlyList<ToolNote> SelectedNotes => [.. notes.Where(n => n.Selected).Select(n => new ToolNote(n.Start, n.Length, n.Pitch, n.Velocity))];

    /// <summary>
    /// Gets or sets what a click on an empty place of the grid does instead of drawing a note (the chord stamp): it gets the beat (snapped to the grid) and the pitch, and
    /// returns true when it took the click.
    /// </summary>
    public Func<double, int, bool>? StampAt { get; set; }

    /// <summary>Gets the notes text the roll shows now (also a change not yet checked into the song), without quotes.</summary>
    public string CurrentText => lastText ?? string.Empty;

    /// <summary>Gets the beats of a bar the roll shows.</summary>
    public double BeatsPerBar => grid.First;

    /// <summary>Gets the bars the roll shows.</summary>
    public RollBars Grid => grid;

    /// <summary>Gets where the grid starts on the left (the width of the keys), in pixels.</summary>
    public double GridLeftEdge => GridLeft;

    /// <summary>Gets the pixels of one beat (the horizontal zoom).</summary>
    public double PixelsPerBeat => pixelsPerBeat;

    /// <summary>Gets how far the grid is scrolled to the right, in pixels.</summary>
    public double HorizontalOffset => scrollX;

    /// <summary>Raised after a draw when the horizontal zoom or scroll changed (the lanes under the roll follow it).</summary>
    public event Action? ViewChanged;

    private (double Zoom, double Scroll) lastView = (-1, -1);

    private double GridTop => RulerHeight;

    private double GridWidth => Math.Max(0, ActualWidth - KeysWidth);

    private double GridHeight => Math.Max(0, ActualHeight - RulerHeight - laneHeight);

    private double GridBottom => GridTop + GridHeight;

    /// <summary>The y of velocity 0 in the lane (a bar of velocity 127 reaches <see cref="LaneValueHeight"/> above it).</summary>
    private double LaneValueBottom => ActualHeight - 3;

    private double LaneValueHeight => Math.Max(1, laneHeight - 9 - LaneTabHeight);

    private double ShownBeats
    {
        get
        {
            double end = notes.Count == 0 ? 0 : notes.Max(n => n.Start + n.Length);
            int lastBar = Math.Max(bars, grid.Count(end));
            return grid.Start(lastBar + 2);   // one spare bar to write into
        }
    }

    private double XOf(double beat) => GridLeft + (beat * pixelsPerBeat) - scrollX;

    /// <summary>Where a bar (1-based) starts on the roll, in its own pixels.</summary>
    internal double XOfBar(double bar) => XOf(grid.At(bar));

    private double BeatAt(double x) => (x - GridLeft + scrollX) / pixelsPerBeat;

    private double YOf(int pitch) => GridTop + ((127 - pitch) * RowHeight) - scrollY;

    private int PitchAt(double y) => Math.Clamp(127 - (int)Math.Floor((y - GridTop + scrollY) / RowHeight), 0, 127);

    private Rect NoteRect(EditNote n) =>
        new(XOf(n.Start), YOf(n.Pitch), Math.Max(3, (n.Length * pixelsPerBeat) - 1), RowHeight - 1);

    private static bool IsBlack(int pitch) => (pitch % 12) is 1 or 3 or 6 or 8 or 10;

    private void ClampScroll()
    {
        double maxY = Math.Max(0, (128 * RowHeight) - GridHeight);
        scrollY = Math.Clamp(scrollY, 0, maxY);
        double maxX = Math.Max(0, (ShownBeats * pixelsPerBeat) - GridWidth);
        scrollX = Math.Clamp(scrollX, 0, maxX);
    }

    private void ScrollToNotes()
    {
        double middle = notes.Count == 0 ? 66 : notes.Average(n => n.Pitch);
        scrollY = ((127 - middle) * RowHeight) - (GridHeight / 2);
        scrollX = hiddenBars > 0 ? grid.Start(hiddenBars + 1) * pixelsPerBeat : 0;   // the clip begins there; the bars it hides are to the left
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (!scrolledOnce && ActualHeight > 0)
        {
            ScrollToNotes();
            scrolledOnce = true;
        }

        ClampScroll();
        InvalidateVisual();
    }

    // ---------- drawing ----------

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        FullRenders++;
        TellRows();
        DrawHead();   // the scroll, zoom or size may have changed: the playhead layer follows
        if (lastView != (pixelsPerBeat, scrollX))
        {
            lastView = (pixelsPerBeat, scrollX);
            Dispatcher.BeginInvoke(() => ViewChanged?.Invoke());   // after this draw: the lanes draw again with the new zoom or scroll
        }

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Rendered?.Invoke());
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        if (w <= KeysWidth || h <= RulerHeight + laneHeight) return;
        double gb = GridBottom;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect gridArea = new(GridLeft, GridTop, GridWidth, GridHeight);
        int top = PitchAt(GridTop), bottom = PitchAt(gb - 0.01);

        dc.PushClip(new RectangleGeometry(gridArea));
        dc.DrawRectangle(WhiteRow, null, gridArea);
        for (int p = bottom; p <= top; p++)
        {
            double y = YOf(p);
            if (IsBlack(p)) dc.DrawRectangle(BlackRow, null, new Rect(GridLeft, y, GridWidth, RowHeight));
            DrawScaleRow(dc, p, y, w);
            if (p % 12 == 0) dc.DrawLine(GridOctave, new Point(GridLeft, y + RowHeight - 0.5), new Point(w, y + RowHeight - 0.5));
        }

        double firstBeat = Math.Max(0, BeatAt(GridLeft)), lastBeat = BeatAt(w);
        double barsEnd = grid.Start(bars + 1);
        if (XOf(barsEnd) < w) dc.DrawRectangle(OutsideBars, null, new Rect(Math.Max(GridLeft, XOf(barsEnd)), GridTop, w, GridHeight));
        double shade = ShadeEnd;
        if (shade > GridLeft) dc.DrawRectangle(OutsideBars, null, new Rect(GridLeft, GridTop, shade - GridLeft, GridHeight));
        DrawTimeLines(dc, firstBeat, lastBeat, GridTop, gb);
        DrawGhosts(dc, w, gb);

        foreach (EditNote n in notes)
        {
            Rect r = NoteRect(n);
            if (r.Right < GridLeft || r.Left > w || r.Bottom < GridTop || r.Top > gb) continue;
            int v = Math.Clamp(n.Velocity, 0, 127);
            dc.DrawRectangle(n.Selected ? selectedFill[v] : noteFill[v], n.Selected ? SelectedBorder : tint is null ? NoteBorder : MetalNoteBorder, r);
            if (RollTools.IsSlide(n.Marks)) DrawSlide(dc, r);
            DrawNoteName(dc, n, r, dpi);
        }

        if (mode == Mode.Band)
        {
            dc.DrawRectangle(BandFill, BandPen, new Rect(downAt, mouseAt));
        }

        DrawGesture(dc, dpi);

        if ((rulerDraft ?? loop) is { } shownLoop)
        {
            double lx = XOf(grid.Start(shownLoop.Start)), rx = XOf(grid.Start(shownLoop.End + 1));
            dc.DrawRectangle(LoopShade, null, new Rect(lx, GridTop, Math.Max(0, rx - lx), GridHeight));
        }

        dc.Pop();
        DrawVelocityLane(dc, firstBeat, lastBeat, w, h, dpi);

        // the keyboard column
        dc.PushClip(new RectangleGeometry(new Rect(0, GridTop, KeysWidth, GridHeight)));
        dc.DrawRectangle(KeysBack, null, new Rect(0, GridTop, KeysWidth, GridHeight));
        for (int p = bottom; p <= top; p++)
        {
            double y = YOf(p);
            bool black = IsBlack(p), lit = litKey == p || soundingKey == p || hoverKey == p;
            Rect whole = new(0, y, KeysWidth - 1, RowHeight - 1);
            // a black key stands on the white one behind it; it is shorter than the white keys
            Rect keyBox = black ? new Rect(0, y + 0.5, KeysWidth * 0.55, Math.Max(1, RowHeight - 2)) : whole;
            if (black && !StudioMaterials.On) dc.DrawRectangle(WhiteKey, null, whole);
            if (StudioMaterials.On)
            {
                if (black) StudioMaterials.PianoKey(dc, whole, false, false);
                StudioMaterials.PianoKey(dc, keyBox, black, lit);
            }
            else dc.DrawRectangle(lit ? (litKey == p || soundingKey == p ? KeyLit : KeyHover) : black ? BlackKey : WhiteKey, null, keyBox);
            if (!black) dc.DrawLine(KeySplit, new Point(0, y + RowHeight - 0.5), new Point(KeysWidth, y + RowHeight - 0.5));
            if (!black && (p % 12 == 0 || RowHeight >= 11))
            {
                bool c = p % 12 == 0;
                FormattedText label = KeyLabel(p, c, lit, dpi);
                dc.DrawText(label, new Point(KeysWidth - label.Width - 5, y + ((RowHeight - label.Height) / 2)));
            }

            DrawScaleRoot(dc, p, y);
        }

        dc.Pop();

        // the bar ruler
        if (StudioMaterials.On) StudioMaterials.Plate(dc, new Rect(0, 0, w, RulerHeight), StudioMaterials.StripFace(null));
        else dc.DrawRectangle(KeysBack, null, new Rect(0, 0, w, RulerHeight));
        dc.PushClip(new RectangleGeometry(new Rect(GridLeft, 0, GridWidth, RulerHeight)));
        int firstBar = Math.Max(0, grid.BarOf(firstBeat) - 1);
        int lastBarShown = grid.BarOf(lastBeat);
        double barPixels = grid.Beats(firstBar + 1) * pixelsPerBeat;
        int every = 1;
        while (barPixels * every < 28) every *= 2;
        for (int b = firstBar; b <= lastBarShown; b++)
        {
            double x = XOf(grid.Start(b + 1));
            dc.DrawLine(BarPen, new Point(x + 0.5, RulerHeight * 0.45), new Point(x + 0.5, RulerHeight));
            if (b % every == 0)
            {
                Brush ink = b >= hiddenBars && b < bars ? RulerText : StudioMaterials.On ? StudioMaterials.DimInkBrush : LabelBrush;
                FormattedText number = Text((b + 1).ToString(CultureInfo.InvariantCulture), 10, ink, dpi);
                dc.DrawText(number, new Point(x + 4, 3));
            }
        }

        if ((rulerDraft ?? loop) is { } bracket)
        {
            // the loop bracket: a band over the bars with a line along its top (drag on the ruler to set it, right-click to clear it)
            double lx = XOf(grid.Start(bracket.Start)), rx = XOf(grid.Start(bracket.End + 1));
            dc.DrawRectangle(LoopFill, null, new Rect(lx, 0, Math.Max(0, rx - lx), RulerHeight));
            dc.DrawLine(LoopPen, new Point(lx, 1), new Point(rx, 1));
            dc.DrawLine(LoopPen, new Point(lx + 1, 1), new Point(lx + 1, RulerHeight * 0.6));
            dc.DrawLine(LoopPen, new Point(rx - 1, 1), new Point(rx - 1, RulerHeight * 0.6));
        }

        dc.Pop();
        dc.DrawLine(BarPen, new Point(0, RulerHeight - 0.5), new Point(w, RulerHeight - 0.5));
        dc.DrawLine(BarPen, new Point(KeysWidth - 0.5, 0), new Point(KeysWidth - 0.5, h));
    }

    /// <summary>The lane under the grid: a bar per note at its start (or, in curve mode, the curve across the note), as high as its value.</summary>
    private void DrawVelocityLane(DrawingContext dc, double firstBeat, double lastBeat, double w, double h, double dpi)
    {
        double laneTop = GridBottom;
        dc.DrawRectangle(LaneBack, null, new Rect(0, laneTop, w, Math.Max(0, h - laneTop)));
        dc.DrawRectangle(KeysBack, null, new Rect(0, laneTop, KeysWidth, Math.Max(0, h - laneTop)));
        double textY = laneTop + 4;
        dc.DrawText(Text(NoteExpressionLane.Info(laneField).Short, 9, LabelBrush, dpi), new Point(4, textY));
        foreach (string line in LaneUnit().Split('\n'))
        {
            textY += 12;
            dc.DrawText(Text(line, 9, LabelBrush, dpi), new Point(4, textY));
        }

        dc.PushClip(new RectangleGeometry(new Rect(GridLeft, laneTop + LaneTabHeight, Math.Max(0, w - GridLeft), Math.Max(0, h - laneTop - LaneTabHeight))));
        DrawTimeLines(dc, firstBeat, lastBeat, laneTop + LaneTabHeight, h);
        (int laneMin, int laneMax) = LaneRange();
        int laneDefault = NoteExpressionLane.Info(laneField).Default;
        bool hasCentre = laneField is LaneField.Velocity or LaneField.Timbre or LaneField.Gain or LaneField.Pitch;
        double half = LaneValueBottom - (LaneValueHeight * (laneField == LaneField.Velocity ? 64 / 127.0 : (laneDefault - laneMin) / (double)(laneMax - laneMin)));
        if (hasCentre) dc.DrawLine(StepPen, new Point(GridLeft, half), new Point(w, half));
        bool curves = CurveActive;
        foreach (EditNote n in notes.Where(x => !x.Selected).Concat(notes.Where(x => x.Selected)))
        {
            if (curves)
            {
                DrawCurve(dc, n, w);
                continue;
            }

            Rect bar = VelocityRect(n);
            if (bar.Right < GridLeft || bar.Left > w || bar.Height < 0.5) continue;
            int v = Math.Clamp((int)Math.Round((LaneValue(n) - laneMin) * 127.0 / (laneMax - laneMin)), 0, 127);
            dc.DrawRectangle(n.Selected ? selectedFill[v] : noteFill[v], n.Selected ? SelectedBorder : tint is null ? NoteBorder : MetalNoteBorder, bar);
        }

        dc.Pop();
        string centre = laneField switch { LaneField.Gain => "0 dB", LaneField.Timbre => "50", LaneField.Pitch => "0", _ => "64" };
        if (hasCentre) dc.DrawText(Text(centre, 9, LabelBrush, dpi), new Point(GridLeft + 2, half - 12));
        dc.DrawLine(BarPen, new Point(0, laneTop + 0.5), new Point(w, laneTop + 0.5));
        foreach ((Rect tab, string id) in LaneTabs())
        {
            bool on = TabIsOn(id), usable = TabIsUsable(id);
            bool metal = StudioMaterials.On;   // the chosen tab has the colour of every switch that is on there
            dc.DrawRectangle(!on ? null : metal ? StudioMaterials.PinkBrush : SelectedBorder.Brush, StepPen, tab);   // the frozen pen: no garbage
            dc.DrawText(Text(TabLabel(id), 9, on ? Brushes.Black : usable ? LabelBrush : DimBrush, dpi), new Point(tab.Left + 4, tab.Top + 2));
        }
    }

    private void DrawCurve(DrawingContext dc, EditNote n, double w)
    {
        double x0 = XOf(n.Start), x1 = XOf(n.Start + n.Length);
        if (x1 < GridLeft || x0 > w) return;
        double top = GridBottom + LaneTabHeight;
        dc.DrawRectangle(CurveSpan, null, new Rect(x0, top, Math.Max(1, x1 - x0), Math.Max(1, LaneValueBottom + 3 - top)));
        Pen pen = n.Selected ? SelectedBorder : CurvePen;
        List<(long Micro, int Value)> points = NoteExpressionLane.ReadCurve(n.Marks, laneField);
        Point? last = null;
        foreach (Point p in CurveLine(n, points))
        {
            if (last is { } from) dc.DrawLine(pen, from, p);
            last = p;
        }

        foreach ((long micro, int value) in points)
        {
            Point c = new(XOf(n.Start + (micro / 1e6)), ValueY(value));
            dc.DrawRectangle(Brushes.White, NoteBorder, new Rect(c.X - 3, c.Y - 3, 6, 6));
        }
    }

    // the line of a curve across its note: the first value is held up to the first point and the last one to the end of the note; a note without a curve is flat at its value
    private List<Point> CurveLine(EditNote n, List<(long Micro, int Value)> points)
    {
        double x0 = XOf(n.Start), x1 = XOf(n.Start + n.Length);
        if (points.Count == 0) return [new Point(x0, ValueY(LaneValue(n))), new Point(x1, ValueY(LaneValue(n)))];
        List<Point> line = [new Point(x0, ValueY(points[0].Value))];
        foreach ((long micro, int value) in points) line.Add(new Point(XOf(n.Start + (micro / 1e6)), ValueY(value)));
        if (line[^1].X < x1) line.Add(new Point(x1, line[^1].Y));
        return line;
    }

    private double ValueY(int value)
    {
        (int min, int max) = LaneRange();
        return LaneValueBottom - (LaneValueHeight * (Math.Clamp(value, min, max) - min) / (max - min));
    }

    /// <summary>The range of the lane: the range of the field (a pitch curve shows 2400 cents either way, or 200 when zoomed).</summary>
    private (int Min, int Max) LaneRange()
    {
        (_, _, _, int min, int max, _) = NoteExpressionLane.Info(laneField);
        return laneField == LaneField.Pitch && pitchZoom ? (-200, 200) : (min, max);
    }

    private string LaneUnit() => laneField == LaneField.Pitch ? (pitchZoom ? "cents, \u00B1200" : "cents, \u00B12400") + "\n" + "0 is mid" : NoteExpressionLane.Info(laneField).Unit;

    /// <summary>Gets a value indicating whether the lane shows curves: the field has one and the curve button is on (the pitch has nothing else).</summary>
    private bool CurveActive => NoteExpressionLane.CurveKey(laneField) is not null && (curveMode || laneField == LaneField.Pitch);

    private Rect VelocityRect(EditNote n)
    {
        double width = Math.Clamp((n.Length * pixelsPerBeat) - 1, 3, 7);
        (int min, int max) = LaneRange();
        if (laneField == LaneField.Gain)
        {
            // a signed field: the bar runs from the zero line, up for plus and down for minus (nothing at zero)
            double zero = ValueY(0), at = ValueY(LaneValue(n));
            return new Rect(XOf(n.Start), Math.Min(zero, at), width, Math.Abs(zero - at));
        }

        double height = Math.Max(1, LaneValueHeight * (Math.Clamp(LaneValue(n), min, max) - min) / (max - min));
        return new Rect(XOf(n.Start), LaneValueBottom - height, width, height);
    }

    private int VelocityAt(double y)
    {
        (int min, int max) = LaneRange();
        return Math.Clamp((int)Math.Round(min + ((LaneValueBottom - y) / LaneValueHeight * (max - min))), min, max);
    }

    /// <summary>Gets or sets what the lane under the grid edits: the velocity or an expression mark of the notes.</summary>
    public LaneField Field
    {
        get => laneField;
        set
        {
            if (laneField == value) return;
            laneField = value;
            if (value == LaneField.Pitch) pitchZoom = notes.All(n => Points(n).All(p => Math.Abs(p.Value) <= 200));   // starts zoomed when every point fits
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets a value indicating whether the lane edits the curves inside the notes instead of one value per note.</summary>
    public bool CurveMode
    {
        get => curveMode;
        set
        {
            if (curveMode == value) return;
            curveMode = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets a value indicating whether the pitch lane shows 200 cents either way instead of 2400.</summary>
    public bool PitchZoom
    {
        get => pitchZoom;
        set
        {
            if (pitchZoom == value) return;
            pitchZoom = value;
            InvalidateVisual();
        }
    }

    /// <summary>Picks the next (1) or the previous (-1) field of the lane; the keys [ and ] do this.</summary>
    /// <param name="direction">1 or -1.</param>
    public void CycleField(int direction)
    {
        IReadOnlyList<LaneField> fields = NoteExpressionLane.Fields;
        Field = fields[(((int)laneField) + (direction >= 0 ? 1 : fields.Count - 1)) % fields.Count];
    }

    private List<(long Micro, int Value)> Points(EditNote n) => NoteExpressionLane.ReadCurve(n.Marks, laneField);

    private bool WritePoints(EditNote n, List<(long Micro, int Value)> points)
    {
        if (NoteExpressionLane.WriteCurve(n.Marks, laneField, points) is not { } marks) return false;
        n.Marks = marks;
        return true;
    }

    /// <summary>Changes the value of the lane for the selected notes (Ctrl+Up and Ctrl+Down: 1, with Shift 10); with curves a curve moves as a whole.</summary>
    /// <param name="delta">The change.</param>
    /// <returns>True when a note changed.</returns>
    public bool NudgeLane(int delta)
    {
        bool moved = false;
        (int min, int max) = LaneRange();
        foreach (EditNote n in notes.Where(x => x.Selected))
        {
            string before = n.Marks;
            int beforeValue = LaneValue(n);
            if (CurveActive)
            {
                List<(long Micro, int Value)> points = Points(n);
                if (points.Count == 0 && laneField == LaneField.Pitch) points = [(0, 0)];
                if (points.Count > 0) WritePoints(n, [.. points.Select(p => (p.Micro, Math.Clamp(p.Value + delta, min, max)))]);
                else SetLaneValue(n, beforeValue + delta);
            }
            else SetLaneValue(n, beforeValue + delta);
            moved |= LaneValue(n) != beforeValue || n.Marks != before;
        }

        if (moved)
        {
            RaiseChanged();
            InvalidateVisual();
        }

        return moved;
    }

    /// <summary>Adds a point to the curve of every selected note (Insert): in the longest gap, at the value the curve has there.</summary>
    /// <returns>True when a note changed.</returns>
    public bool AddCurvePoint()
    {
        if (!CurveActive) return false;
        bool changed = false;
        foreach (EditNote n in notes.Where(x => x.Selected))
        {
            List<(long Micro, int Value)> points = Points(n);
            long length = (long)Math.Round(n.Length * 1e6);
            if (points.Count == 0) points = [(0, LaneValue(n))];
            List<long> marks = [.. points.Select(p => p.Micro), Math.Max(length, points[^1].Micro)];
            int gap = 0;
            for (int i = 1; i < marks.Count; i++) if (marks[i] - marks[i - 1] > marks[gap + 1] - marks[gap]) gap = i - 1;
            long at = (marks[gap] + marks[gap + 1]) / 2 / 1000 * 1000;
            if (points.Any(p => p.Micro == at)) continue;
            points.Add((at, (int)Math.Round(Ample.Language.NoteCurves.At(points.OrderBy(p => p.Micro).ToList(), at))));
            points.Sort((a, b) => a.Micro.CompareTo(b.Micro));
            changed |= WritePoints(n, points);
        }

        if (changed)
        {
            RaiseChanged();
            InvalidateVisual();
        }
        else EditRefused?.Invoke();
        return changed;
    }

    /// <summary>Takes the curve of the field away from the selected notes (Ctrl+Backspace).</summary>
    /// <returns>True when a note changed.</returns>
    public bool ClearCurves()
    {
        bool changed = false;
        foreach (EditNote n in notes.Where(x => x.Selected && Points(x).Count > 0)) changed |= WritePoints(n, []);
        if (changed)
        {
            RaiseChanged();
            InvalidateVisual();
        }

        return changed;
    }

    /// <summary>Selects every note.</summary>
    public void SelectAll()
    {
        foreach (EditNote n in notes) n.Selected = true;
        InvalidateVisual();
    }

    private static string TabLabel(string id) => id switch
    {
        "mode:bars" => "Value",
        "mode:curve" => "Curve",
        "zoom" => "\u00B1200",
        _ => NoteExpressionLane.Info(Enum.Parse<LaneField>(id[6..])).Short,
    };

    private bool TabIsOn(string id) => id switch
    {
        "mode:bars" => !CurveActive,
        "mode:curve" => CurveActive,
        "zoom" => pitchZoom,
        _ => Enum.Parse<LaneField>(id[6..]) == laneField,
    };

    private bool TabIsUsable(string id) => id switch
    {
        "mode:curve" => NoteExpressionLane.CurveKey(laneField) is not null,
        "mode:bars" => laneField != LaneField.Pitch,
        "zoom" => laneField == LaneField.Pitch,
        _ => true,
    };

    /// <summary>The tabs and buttons of the lane, in two rows: the fields, then Value and Curve (and the zoom of the pitch).</summary>
    private List<(Rect Rect, string Id)> LaneTabs()
    {
        List<(Rect, string)> tabs = [];
        double x = GridLeft + 4;
        foreach (LaneField f in NoteExpressionLane.Fields)
        {
            double width = (NoteExpressionLane.Info(f).Short.Length * 6) + 8;
            tabs.Add((new Rect(x, GridBottom + 2, width, 16), "field:" + f));
            x += width + 3;
        }

        x = GridLeft + 4;
        foreach (string id in SecondRow())
        {
            double width = (TabLabel(id).Length * 6) + 8;
            tabs.Add((new Rect(x, GridBottom + 21, width, 16), id));
            x += width + 3;
        }

        return tabs;
    }

    // the buttons of the second row that apply to the field (the others are not there): Value and Curve for a field with a curve, the zoom for the pitch
    private string[] SecondRow() => laneField == LaneField.Pitch ? ["zoom"] : NoteExpressionLane.CurveKey(laneField) is not null ? ["mode:bars", "mode:curve"] : [];

    private int LaneValue(EditNote n)
    {
        if (laneField == LaneField.Velocity) return n.Velocity;
        (string key, string _, string _, int _, int _, int fallback) = NoteExpressionLane.Info(laneField);
        return NoteExpressionLane.Get(n.Marks, key, fallback);
    }

    private void SetLaneValue(EditNote n, int value)
    {
        if (laneField == LaneField.Pitch) return;
        (string key, string _, string _, int min, int max, int fallback) = NoteExpressionLane.Info(laneField);
        int v = Math.Clamp(value, min, max);
        if (laneField == LaneField.Velocity) n.Velocity = v;
        else n.Marks = NoteExpressionLane.Set(n.Marks, key, v, fallback);
    }

    private int LaneReset => laneField == LaneField.Velocity ? DefaultVelocity : NoteExpressionLane.Info(laneField).Default;

    // the first point of the curves of the notes under a point of the lane, within the grab distance: the note and the place of the point
    private (EditNote Note, int Index)? HitCurvePoint(Point at)
    {
        (EditNote, int)? best = null;
        double bestDistance = CurveGrab;
        foreach (EditNote n in notes)
        {
            List<(long Micro, int Value)> points = Points(n);
            for (int i = 0; i < points.Count; i++)
            {
                double d = Math.Abs(XOf(n.Start + (points[i].Micro / 1e6)) - at.X) + Math.Abs(ValueY(points[i].Value) - at.Y);
                if (d < bestDistance || (d == bestDistance && n.Selected))
                {
                    bestDistance = d;
                    best = (n, i);
                }
            }
        }

        return best;
    }

    // the note whose span holds the x of a point and whose line is nearest to its y
    private EditNote? HitCurveNote(Point at)
    {
        EditNote? best = null;
        double bestDistance = double.MaxValue;
        foreach (EditNote n in notes)
        {
            if (at.X < XOf(n.Start) - 2 || at.X > XOf(n.Start + n.Length) + 2) continue;
            double micro = (BeatAt(at.X) - n.Start) * 1e6;
            List<(long Micro, int Value)> points = Points(n);
            double value = points.Count == 0 ? LaneValue(n) : Ample.Language.NoteCurves.At(points, (long)Math.Round(micro));
            double distance = Math.Abs(ValueY((int)Math.Round(value)) - at.Y) - (n.Selected ? 0.5 : 0);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = n;
            }
        }

        return best;
    }

    /// <summary>Presses in the lane (the mouse handler and the tests do this): a tab or button, a ramp, a reset, a bar, or in curve mode a point of a curve.</summary>
    /// <param name="at">The place.</param>
    /// <param name="modifiers">The keys held.</param>
    /// <param name="clicks">The click count.</param>
    internal void LaneDown(Point at, ModifierKeys modifiers, int clicks)
    {
        if (at.Y < GridBottom + 2)
        {
            mode = Mode.LaneSize;   // the top edge of the lane is dragged to give it more or less height
            CaptureMouse();
            return;
        }

        foreach ((Rect tab, string id) in LaneTabs())
        {
            if (!tab.Contains(at)) continue;
            if (!TabIsUsable(id)) return;
            switch (id)
            {
                case "mode:bars": CurveMode = false; break;
                case "mode:curve": CurveMode = true; break;
                case "zoom": PitchZoom = !pitchZoom; break;
                default: Field = Enum.Parse<LaneField>(id[6..]); break;
            }

            return;
        }

        if (at.X < GridLeft || at.Y < GridBottom + LaneTabHeight) return;
        if (CurveActive)
        {
            CurveDown(at, clicks);
            return;
        }

        if ((modifiers & ModifierKeys.Shift) != 0 && notes.Count > 0)
        {
            // Shift+drag in the lane draws a ramp: the notes that start under it (of the selection, else all) get the values along the line
            IEnumerable<EditNote> target = notes.Any(n => n.Selected) ? notes.Where(n => n.Selected) : notes;
            velocityOrigin = target.ToDictionary(x => x, LaneValue);
            rampFrom = (Math.Max(0, BeatAt(at.X)), VelocityAt(at.Y));
            mode = Mode.Ramp;
            CaptureMouse();
            return;
        }

        if (clicks == 2 && HitVelocity(at) is { } reset)
        {
            // a double click on a bar puts the value back (of the selection when the bar's note is selected)
            IEnumerable<EditNote> together = reset.Selected ? notes.Where(x => x.Selected) : new[] { reset };
            bool changed = false;
            foreach (EditNote n in together)
            {
                changed |= LaneValue(n) != LaneReset;
                SetLaneValue(n, LaneReset);
            }

            if (changed) RaiseChanged();
            return;
        }

        if (HitVelocity(at) is { } bar)
        {
            grabbed = bar;
            IEnumerable<EditNote> together = bar.Selected ? notes.Where(x => x.Selected) : new[] { bar };
            velocityOrigin = together.ToDictionary(x => x, LaneValue);
            mode = Mode.Velocity;
            VelocityTo(at);
            CaptureMouse();
            InvalidateVisual();
        }
    }

    // curve mode: a press on a point grabs it (a double click takes it away), a press on a note adds a point there and grabs it
    private void CurveDown(Point at, int clicks)
    {
        if (HitCurvePoint(at) is { } hit)
        {
            if (clicks == 2)
            {
                List<(long Micro, int Value)> points = Points(hit.Note);
                points.RemoveAt(hit.Index);
                if (points.Count == 1 && points[0].Micro == 0 && points[0].Value == LaneValue(hit.Note)) points = [];   // only the base is left: no curve
                if (WritePoints(hit.Note, points)) RaiseChanged();
                InvalidateVisual();
                return;
            }

            markOrigin = new Dictionary<EditNote, string> { [hit.Note] = hit.Note.Marks };
            curveGrab = hit;
            mode = Mode.Curve;
            CaptureMouse();
            return;
        }

        if (clicks == 2 || HitCurveNote(at) is not { } note) return;
        long micro = Math.Clamp((long)Math.Round((BeatAt(at.X) - note.Start) * 1e6 / 1000) * 1000, 0, (long)Math.Round(note.Length * 1e6));
        List<(long Micro, int Value)> list = Points(note);
        int value = VelocityAt(at.Y);
        if (list.Count == 0 && micro > 0) list.Add((0, LaneValue(note)));
        int index = list.FindIndex(p => p.Micro > micro);
        if (index < 0) index = list.Count;
        list.Insert(index, (micro, value));
        markOrigin = new Dictionary<EditNote, string> { [note] = note.Marks };
        if (!WritePoints(note, list))
        {
            EditRefused?.Invoke();
            markOrigin = [];
            return;
        }

        curveGrab = (note, index);
        mode = Mode.Curve;
        CaptureMouse();
        InvalidateVisual();
    }

    // moves the grabbed point to the mouse: along the note between its neighbours, and to the value of the height
    private void CurveTo(Point at)
    {
        if (curveGrab is not { } grab) return;
        List<(long Micro, int Value)> points = Points(grab.Note);
        if (grab.Index >= points.Count) return;
        long low = grab.Index > 0 ? points[grab.Index - 1].Micro : 0;
        long high = grab.Index + 1 < points.Count ? points[grab.Index + 1].Micro : (long)Math.Round(grab.Note.Length * 1e6);
        long micro = Math.Clamp((long)Math.Round((BeatAt(at.X) - grab.Note.Start) * 1e6 / 1000) * 1000, low, Math.Max(low, high));
        points[grab.Index] = (micro, VelocityAt(at.Y));
        WritePoints(grab.Note, points);
    }

    /// <summary>The pixel of a beat (from bar 1) and a value in the lane (for the tests, which press and drag at places of the lane).</summary>
    /// <param name="beat">The beat.</param>
    /// <param name="value">The value.</param>
    /// <returns>The place.</returns>
    internal Point LaneSpot(double beat, int value) => new(XOf(beat), ValueY(value));

    /// <summary>The middle of a tab or button of the lane, or null when there is none of that name.</summary>
    /// <param name="id">The id: field:X, mode:bars, mode:curve, zoom.</param>
    /// <returns>The place.</returns>
    internal Point? TabCenter(string id) => LaneTabs().Where(t => t.Id == id).Select(t => (Point?)new Point(t.Rect.Left + (t.Rect.Width / 2), t.Rect.Top + (t.Rect.Height / 2))).FirstOrDefault();

    /// <summary>The bar of the lane for the note at an index (for the tests).</summary>
    /// <param name="index">The index.</param>
    /// <returns>The rectangle.</returns>
    internal Rect BarOf(int index) => VelocityRect(notes[index]);

    /// <summary>Cancels the gesture that is going on, as the Escape key does.</summary>
    internal void LaneCancel()
    {
        CancelGesture();
        InvalidateVisual();
    }

    /// <summary>Drags the mouse to a place during a gesture (the mouse handler and the tests do this).</summary>
    /// <param name="at">The place.</param>
    internal void LaneDrag(Point at)
    {
        Drag(at);
        InvalidateVisual();
    }

    /// <summary>Lets go of the mouse at a place (the mouse handler and the tests do this).</summary>
    /// <param name="at">The place.</param>
    internal void LaneUp(Point at)
    {
        if (mode == Mode.None) return;
        if (mode is not (Mode.Pending or Mode.Key or Mode.Pan)) Drag(at);
        Finish(at);
    }

    /// <summary>The note whose velocity bar is under a point of the lane (of several at one start: the one whose top is nearest), or null.</summary>
    private EditNote? HitVelocity(Point at)
    {
        EditNote? best = null;
        double bestDistance = double.MaxValue;
        foreach (EditNote n in notes)
        {
            Rect bar = VelocityRect(n);
            if (at.X < bar.Left - LaneGrab || at.X > bar.Right + LaneGrab) continue;
            double distance = Math.Abs(at.Y - bar.Top) + (n.Selected ? 0 : 0.5);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = n;
            }
        }

        return best;
    }

    private void DrawTimeLines(DrawingContext dc, double firstBeat, double lastBeat, double top, double bottom)
    {
        double step = gridBeats;
        while (step * pixelsPerBeat < 6) step = RollSnap.Coarser(step);   // fine steps are left out when zoomed far out (and the loop ends)
        if (grid.Changes)
        {
            DrawBarsOfTheirOwn(dc, firstBeat, lastBeat, step, top, bottom);
            return;
        }

        long first = (long)Math.Floor(firstBeat / step), last = (long)Math.Ceiling(lastBeat / step);
        for (long i = first; i <= last; i++)
        {
            double beat = i * step;
            double x = Math.Round(XOf(beat)) + 0.5;
            Pen pen = grid.IsLine(beat) ? GridBar : IsMultiple(beat, 1) ? GridBeat : GridStep;
            if (pen == GridStep && step >= 1) continue;
            dc.DrawLine(pen, new Point(x, top), new Point(x, bottom));
        }

        if (step > 1)
        {
            // zoomed far out: still draw every bar line
            for (int b = grid.BarOf(firstBeat); grid.Start(b) <= lastBeat; b++)
            {
                double x = Math.Round(XOf(grid.Start(b))) + 0.5;
                dc.DrawLine(GridBar, new Point(x, top), new Point(x, bottom));
            }
        }
    }

    // bars of different lengths: the steps and the beats are counted from each bar line
    private void DrawBarsOfTheirOwn(DrawingContext dc, double firstBeat, double lastBeat, double step, double top, double bottom)
    {
        for (int bar = grid.BarOf(firstBeat); grid.Start(bar) <= lastBeat; bar++)
        {
            double from = grid.Start(bar), length = grid.Beats(bar);
            for (int i = 0; i * step < length - 1e-9; i++)
            {
                double beat = i * step, x = Math.Round(XOf(from + beat)) + 0.5;
                Pen pen = i == 0 ? GridBar : IsMultiple(beat, 1) ? GridBeat : GridStep;
                if (pen == GridStep && step >= 1) continue;
                dc.DrawLine(pen, new Point(x, top), new Point(x, bottom));
            }
        }
    }

    private static bool IsMultiple(double value, double of)
    {
        double q = value / of;
        return Math.Abs(q - Math.Round(q)) < 1e-6;
    }

    // ---------- mouse ----------

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Point at = e.GetPosition(this);
        double notches = e.Delta / 120.0;
        ModifierKeys mods = Mods;
        if ((mods & ModifierKeys.Alt) != 0 && mode == Mode.None && at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom && HitNote(at) is { } over)
        {
            int step = Math.Sign(notches) * ((mods & ModifierKeys.Shift) != 0 ? 5 : 1);
            IEnumerable<EditNote> together = over.Selected ? notes.Where(n => n.Selected) : new[] { over };
            foreach (EditNote n in together) n.Velocity = Math.Clamp(n.Velocity + step, 1, 127);
            lastVelocity = over.Velocity;
            if (wheelCommit is null)
            {
                wheelCommit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                wheelCommit.Tick += (_, _) =>
                {
                    wheelCommit.Stop();
                    RaiseChanged();   // one change for the whole turn of the wheel
                };
            }

            wheelCommit.Stop();
            wheelCommit.Start();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if ((mods & ModifierKeys.Control) != 0 && (mods & ModifierKeys.Shift) != 0)
        {
            // Ctrl+Shift+wheel: the rows get higher or lower, the pitch under the mouse stays where it is
            SetRowHeight(rowHeight * Math.Pow(1.12, notches), at.Y);
            RowHeightKept();
        }
        else if ((mods & ModifierKeys.Control) != 0)
        {
            double beat = BeatAt(Math.Max(at.X, GridLeft));
            pixelsPerBeat = Math.Clamp(pixelsPerBeat * Math.Pow(1.2, notches), 4, 600);
            scrollX = (beat * pixelsPerBeat) - (Math.Max(at.X, GridLeft) - GridLeft);
            RefreshSnap();   // the snap "Line" follows the lines that show
        }
        else if ((mods & ModifierKeys.Shift) != 0)
        {
            scrollX -= notches * 60;
        }
        else
        {
            scrollY -= notches * RowHeight * 3;
        }

        ClampScroll();
        if (mode is not Mode.None and not Mode.Pan) Drag(mouseAt);
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Press(e.GetPosition(this), e.ChangedButton, e.ClickCount)) e.Handled = true;
    }

    /// <summary>Presses a mouse button on the roll (the mouse handler and the tests do this).</summary>
    /// <param name="at">The place.</param>
    /// <param name="button">The button.</param>
    /// <param name="clicks">The click count.</param>
    /// <returns>True when the roll took the press.</returns>
    internal bool Press(Point at, MouseButton button, int clicks)
    {
        if (mode != Mode.None) return true;
        if (clicks == 1) drawn = null;
        ShowSpot(null);
        if (Steps is null) ShowWhyTip(null);
        if (button == MouseButton.Middle && at.Y >= GridTop && at.Y < GridBottom)
        {
            if (at.X < GridLeft)
            {
                // a middle drag on the keys: up makes the rows higher, down lower
                downAt = mouseAt = at;
                rowZoomFrom = rowHeight;
                mode = Mode.RowZoom;
                CaptureMouse();
                return true;
            }

            StartPan(at, MouseButton.Middle);   // the middle button moves the view in both schemes
            return true;
        }

        if (at.Y < GridTop && at.X >= GridLeft)
        {
            if (button == MouseButton.Right)
            {
                LoopRequested?.Invoke(null);   // right-click on the ruler clears the loop
                return true;
            }

            if (button == MouseButton.Left)
            {
                if (tool == RollTool.Play && (Mods & ModifierKeys.Control) == 0)
                {
                    BeginScrub(at);   // the Play tool: a drag on the ruler plays from there and sounds what it passes
                    return true;
                }

                downAt = mouseAt = at;
                rulerFrom = Math.Max(0, BeatAt(at.X));
                rulerDraft = null;
                rulerSelects = (Mods & ModifierKeys.Control) != 0;
                mode = Mode.Ruler;
                CaptureMouse();
                return true;
            }
        }

        if (button == MouseButton.Right)
        {
            if (at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom)
            {
                if (tool == RollTool.Zoom) ZoomWholeOrBack();   // the Zoom tool: the whole clip, and again the view of before
                else if (tool == RollTool.Play) StopRequested?.Invoke();   // the Play tool changes no notes
                else StartErase(at);
            }

            return true;
        }

        if (button != MouseButton.Left || at.Y < GridTop) return false;
        downAt = mouseAt = at;
        if (at.Y >= GridBottom - 3)
        {
            LaneDown(at, Mods, clicks);
            return true;
        }

        if (at.X < GridLeft)
        {
            mode = Mode.Key;
            litKey = PitchAt(at.Y);
            Preview(litKey.Value);
            Say(PitchNames.Tip(litKey.Value));
            CaptureMouse();
            InvalidateVisual();
            return true;
        }

        if (StampAt is { } stamp && at.Y >= GridTop && at.Y < GridBottom && HitNote(at) is null
            && stamp(Math.Max(0, grid.Down(BeatAt(at.X), gridBeats)), PitchAt(at.Y)))
        {
            return true;   // the chord stamp took the click
        }

        bool ctrl = (Mods & ModifierKeys.Control) != 0;
        if (clicks == 2 && OpenGhost(at))
        {
            return true;
        }

        if ((Mods & ModifierKeys.Alt) != 0 && !ctrl && HitNote(at) is { } cut)
        {
            if (ReadOnly)
            {
                AskToEdit();
                return true;
            }

            // Alt+click splits the note at the click (on the grid; the web's slice)
            double atBeat = grid.Snap(BeatAt(at.X), gridBeats);
            if (SplitNote(cut, atBeat)) RaiseChanged();
            return true;
        }

        if (clicks == 2 && !ctrl && tool is RollTool.Draw or RollTool.Select && HitNote(at) is { } twice && !ReferenceEquals(twice, drawn))
        {
            // a double click on a note opens its window (the note that the first click of the two drew does not count)
            OpenNoteWindow(twice);
            return true;
        }

        if (ToolPress(at, ctrl, (Mods & ModifierKeys.Shift) != 0))
        {
            return true;
        }

        if (HitNote(at) is { } hit)
        {
            if (ctrl)
            {
                hit.Selected = !hit.Selected;
                InvalidateVisual();
                return true;
            }

            if (!hit.Selected)
            {
                foreach (EditNote n in notes) n.Selected = false;
                hit.Selected = true;
            }

            if (ReadOnly)
            {
                // a read-only roll selects and starts no drag: the first move of a drag snaps the note to the grid, and that was taken back as an edit,
                // which threw the selection away (seen on the test VM with a trace, 2026-12-01: the click selected, the snap "changed" the notes, Alt+A had nothing)
                Preview(hit.Pitch);
                readOnlyPress = at;   // a drag from here asks whether the notes may be edited (OnMouseMove)
                InvalidateVisual();
                return true;
            }

            grabbed = hit;
            lastVelocity = hit.Velocity;
            lastLength = hit.Length;
            Rect r = NoteRect(hit);
            NoteEdge edge = RollGesture.EdgeAt(at.X, r.Left, r.Right);
            mode = edge == NoteEdge.Right ? Mode.Resize : edge == NoteEdge.Left ? Mode.ResizeLeft : Mode.Move;
            origin = notes.Where(n => n.Selected).ToDictionary(n => n, n => (n.Start, n.Length, n.Pitch));
            copyOnDrag = FullGestures && mode == Mode.Move && (Mods & ModifierKeys.Shift) != 0;
            lastPreviewPitch = hit.Pitch;
            Preview(hit.Pitch);
        }
        else
        {
            mode = Mode.Pending;
            pressShift = (Mods & ModifierKeys.Shift) != 0;
            pendingDraw = !ctrl && tool == RollTool.Draw;
            panX0 = scrollX;
            panY0 = scrollY;
            panButton = MouseButton.Left;
            bandBase = ctrl ? new HashSet<EditNote>(notes.Where(n => n.Selected)) : new HashSet<EditNote>();
        }

        CaptureMouse();
        InvalidateVisual();
        return true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        if (Steps is not null)
        {
            // NT18 (owner): "E3 · made by echo#1" on hover over a note of a pipeline
            EditNote? over = mode == Mode.None ? HitNote(at) : null;
            string? tip = over is null ? null : Ample.Language.NoteBake.WhyTip(Steps, over.TextIndex, PitchNames.Tip(over.Pitch));
            ShowWhyTip(tip);
        }

        if (mode == Mode.None)
        {
            WatchReadOnlyDrag(at, e.LeftButton);
            HoverAt(at);
            int? keyOver = at.X < GridLeft && at.Y >= GridTop && at.Y < GridBottom ? PitchAt(at.Y) : null;
            if (keyOver != hoverKey)
            {
                hoverKey = keyOver;
                InvalidateVisual();
            }

            if (at.Y >= GridTop && at.Y < GridBottom - 3 && at.X >= GridLeft && tool is RollTool.Draw or RollTool.Paint && !ReadOnly) SayPlace(at);
            else if (keyOver is { } named) Say(PitchNames.Tip(named));
            else Say(null);
            if (at.Y < GridTop || at.X < GridLeft) Cursor = CursorAt(at);
            if (at.Y >= GridBottom - 3)
            {
                if (at.Y < GridBottom + 2)
                {
                    Cursor = Cursors.SizeNS;
                    return;
                }

                Cursor = at.X >= GridLeft && at.Y >= GridBottom + LaneTabHeight && (CurveActive ? HitCurveNote(at) is not null : HitVelocity(at) is not null) ? Cursors.SizeNS : null;
                return;
            }

            Cursor = CursorAt(at);
            return;
        }

        Drag(at);
    }

    private void Drag(Point at)
    {
        mouseAt = at;
        switch (mode)
        {
            case Mode.Key:
                int key = PitchAt(at.Y);
                if (key != litKey)
                {
                    litKey = key;
                    Preview(key);
                    Say(PitchNames.Tip(key));
                }

                break;
            case Mode.ResizeLeft or Mode.Paint or Mode.Scrub or Mode.Slice or Mode.ZoomBox or Mode.RowZoom:
                DragTool(at);
                break;
            case Mode.Pending:
                if (Math.Abs(at.X - downAt.X) > DragStart || Math.Abs(at.Y - downAt.Y) > DragStart)
                {
                    if (WebControls && !pressShift && !pressCtrl && tool != RollTool.Select) mode = Mode.Pan;   // the web scheme: the empty grid is dragged along
                    else
                    {
                        mode = Mode.Band;
                        UpdateBand();
                    }
                }

                break;
            case Mode.Pan:
                scrollX = panX0 - (at.X - downAt.X);
                scrollY = panY0 - (at.Y - downAt.Y);
                ClampScroll();
                break;
            case Mode.Band:
                UpdateBand();
                int picked = notes.Count(n => n.Selected);
                Say(picked == 1 ? "1 note selected" : $"{picked} notes selected");
                break;
            case Mode.Move:
                MoveTo(at);
                if (grabbed is not null) Say(RollGesture.Place(grabbed.Pitch, grabbed.Start, grid, SnapText));
                break;
            case Mode.Resize:
                ResizeTo(at);
                SayLength();
                break;
            case Mode.Velocity:
                VelocityTo(at);
                break;
            case Mode.Curve:
                CurveTo(at);
                break;
            case Mode.LaneSize:
                LaneHeight = ActualHeight - at.Y;
                break;
            case Mode.Ruler:
                if (rulerSelects)
                {
                    if (Math.Abs(at.X - downAt.X) > DragStart) SelectInTime(rulerFrom, Math.Max(0, BeatAt(at.X)));
                    Say("Select the notes in this time");
                }
                else rulerDraft = Math.Abs(at.X - downAt.X) > DragStart ? RollEdits.LoopBars(rulerFrom, Math.Max(0, BeatAt(at.X)), grid) : null;
                break;
            case Mode.Ramp:
                RampTo(at);
                break;
            case Mode.Erase:
                EraseTo(at);
                break;
        }

        InvalidateVisual();
    }

    // the ramp of the velocity lane, from where the drag began to the mouse
    private void RampTo(Point at)
    {
        List<EditNote> target = [.. velocityOrigin.Keys];
        foreach ((EditNote n, int v) in velocityOrigin) SetLaneValue(n, v);
        Dictionary<int, int> ramp = RollEdits.Ramp([.. target.Select(n => n.Start)], rampFrom.Beat, rampFrom.Velocity, Math.Max(0, BeatAt(at.X)), VelocityAt(at.Y));
        foreach ((int i, int v) in ramp) SetLaneValue(target[i], v);
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        readOnlyPress = null;
        if (mode == Mode.None || e.ChangedButton != (mode == Mode.Pan ? panButton : mode == Mode.Erase ? eraseButton : mode == Mode.RowZoom ? MouseButton.Middle : MouseButton.Left)) return;
        Point at = e.GetPosition(this);
        if (mode is not (Mode.Pending or Mode.Key or Mode.Pan)) Drag(at);
        Finish(at);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (mode != Mode.None) Finish(null);   // capture taken away (another window, Alt+Tab): keep what was done so far
    }

    private void StartPan(Point at, MouseButton button)
    {
        downAt = mouseAt = at;
        panX0 = scrollX;
        panY0 = scrollY;
        panButton = button;
        mode = Mode.Pan;
        CaptureMouse();
    }

    private void Finish(Point? at)
    {
        Mode ended = mode;
        mode = Mode.None;   // first, so the capture release below does not finish twice
        litKey = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (FinishTool(ended, at)) { /* a tool took the end of the gesture */ }
        else if (ended == Mode.LaneSize) LaneHeightChanged?.Invoke(laneHeight);
        else if (ended == Mode.Pending && at is { } spot) ClickEmpty(spot);
        else if (ended == Mode.Erase) FinishErase();
        else if (ended == Mode.Move && DropCopies()) InvalidateVisual();   // the copies ended on their notes: nothing changed
        else if (ended is Mode.Move or Mode.Resize && origin.Any(o => o.Key.Start != o.Value.Start || o.Key.Length != o.Value.Length || o.Key.Pitch != o.Value.Pitch))
        {
            if (ended == Mode.Resize && grabbed is not null) lastLength = grabbed.Length;
            RaiseChanged();
        }
        else if (ended == Mode.Ruler)
        {
            if (rulerSelects) { /* Ctrl and a drag selected notes: no loop, no seek */ }
            else if (rulerDraft is { } range) LoopRequested?.Invoke(range);
            else if (at is not null) SeekRequested?.Invoke(grid.BarsAt(IsFree ? rulerFrom : Math.Max(0, grid.Snap(rulerFrom, gridBeats))));   // a click on the ruler: the song plays from the nearest snap place
            rulerDraft = null;
            rulerSelects = false;
        }
        else if (ended == Mode.Ramp && velocityOrigin.Any(o => LaneValue(o.Key) != o.Value))
        {
            RaiseChanged();
        }
        else if (ended == Mode.Curve && markOrigin.Any(o => o.Key.Marks != o.Value))
        {
            RaiseChanged();   // one change for the whole gesture: one Undo step
        }
        else if (ended == Mode.Velocity && velocityOrigin.Any(o => LaneValue(o.Key) != o.Value))
        {
            if (grabbed is not null && laneField == LaneField.Velocity) lastVelocity = grabbed.Velocity;
            RaiseChanged();
        }

        grabbed = null;
        curveGrab = null;
        markOrigin = [];
        origin = [];
        velocityOrigin = [];
        bandBase = [];
        drawnNew = null;
        rulerSelects = false;
        painted.Clear();
        Say(null);
        EndGesture(true);
        InvalidateVisual();
    }

    private void CancelGesture()
    {
        Mode cancelled = mode;
        mode = Mode.None;
        foreach ((EditNote n, var o) in origin)
        {
            n.Start = o.Start;
            n.Length = o.Length;
            n.Pitch = o.Pitch;
        }

        foreach ((EditNote n, int v) in velocityOrigin) SetLaneValue(n, v);
        foreach ((EditNote n, string marks) in markOrigin) n.Marks = marks;
        CancelTool(cancelled);
        PutBack();   // the wiped notes come back, the copies of this gesture go
        markOrigin = [];
        curveGrab = null;
        velocityOrigin = [];
        rulerDraft = null;
        litKey = null;
        grabbed = null;
        origin = [];
        bandBase = [];
        EndGesture(false);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    // a click on an empty spot that was not a drag: the Draw tool draws a note, the others only let go of the selection
    private void ClickEmpty(Point at)
    {
        if (pendingDraw)
        {
            AddAt(at);
            return;
        }

        if (pressCtrl) return;
        foreach (EditNote n in notes) n.Selected = false;
        InvalidateVisual();
    }

    private void AddAt(Point at)
    {
        if (ReadOnly)
        {
            AskToEdit();
            return;
        }

        if (SpotAt(at) is not { } spot) return;
        foreach (EditNote n in notes) n.Selected = false;
        EditNote added = new(spot.Start, spot.Length, spot.Pitch, lastVelocity) { Selected = true };
        notes.Add(added);
        drawn = added;
        if (spot.Cut) pastEnd = true;
        Preview(spot.Pitch);
        RaiseChanged();
    }

    private const double DragSlop = 3;   // pixels the mouse must go before a press on a note becomes a drag

    private void MoveTo(Point at)
    {
        if (grabbed is null || !origin.TryGetValue(grabbed, out var g)) return;
        if (copied.Count == 0 && Math.Abs(at.X - downAt.X) < DragSlop && Math.Abs(at.Y - downAt.Y) < DragSlop)
        {
            // not yet a drag: a click on a note keeps it where it is (it used to snap a note that is off the grid, so a click changed the clip)
            foreach ((EditNote n, var o) in origin)
            {
                n.Start = o.Start;
                n.Length = o.Length;
                n.Pitch = o.Pitch;
            }

            return;
        }

        if (copyOnDrag && copied.Count == 0) StartCopies();
        double raw = g.Start + ((at.X - downAt.X) / pixelsPerBeat);
        double target = IsFree ? raw : grid.Snap(raw, gridBeats);
        double delta = target - g.Start;
        double minStart = origin.Values.Min(o => o.Start), maxEnd = origin.Values.Max(o => o.Start + o.Length);
        double room = Math.Max(0, ClipEnd - maxEnd);   // only the start and the end of the clip hold a note; a note that is past the end already may go back
        pastEnd = delta > room + 1e-6;
        delta = Math.Max(Math.Min(delta, room), -minStart);
        int dPitch = -(int)Math.Round((at.Y - downAt.Y) / RowHeight);
        int minPitch = origin.Values.Min(o => o.Pitch), maxPitch = origin.Values.Max(o => o.Pitch);
        dPitch = Math.Clamp(dPitch, -minPitch, 127 - maxPitch);
        foreach ((EditNote n, var o) in origin)
        {
            (n.Start, n.Length) = delta == 0 ? (o.Start, o.Length) : RollTies.Settle(o.Start + delta, o.Length);
            n.Pitch = o.Pitch + dPitch;
        }

        if (grabbed.Pitch != lastPreviewPitch)
        {
            lastPreviewPitch = grabbed.Pitch;
            Preview(grabbed.Pitch);
        }
    }

    private void ResizeTo(Point at)
    {
        if (grabbed is null || !origin.TryGetValue(grabbed, out var g)) return;
        double rawEnd = g.Start + g.Length + ((at.X - downAt.X) / pixelsPerBeat);
        double end = IsFree ? rawEnd : grid.Snap(rawEnd, gridBeats);
        double delta = Math.Abs(at.X - downAt.X) < DragSlop ? 0 : end - (g.Start + g.Length);
        pastEnd = false;
        foreach ((EditNote n, var o) in origin)
        {
            // over every bar line, up to the end of the clip
            double room = Math.Max(Math.Max(ClipEnd - o.Start, o.Length), 1e-6);
            double smallest = Math.Min(Math.Max(IsFree ? 0.01 : gridBeats, 1e-6), room);
            double length = Math.Clamp(o.Length + delta, smallest, room);
            pastEnd |= o.Length + delta > room + 1e-6;
            n.Length = delta == 0 ? o.Length : RollTies.Settle(o.Start, length).Length;
        }
    }

    /// <summary>Sets the velocity of the grabbed bar to the height of the mouse; the other notes of the drag move by the same amount (each kept in 1-127).</summary>
    private void VelocityTo(Point at)
    {
        if (grabbed is null || !velocityOrigin.TryGetValue(grabbed, out int start)) return;
        int delta = VelocityAt(at.Y) - start;
        foreach ((EditNote n, int v) in velocityOrigin) SetLaneValue(n, v + delta);
    }

    private void UpdateBand()
    {
        Rect band = new(downAt, new Point(mouseAt.X, Math.Min(mouseAt.Y, GridBottom)));
        foreach (EditNote n in notes) n.Selected = bandBase.Contains(n) || band.IntersectsWith(NoteRect(n));
    }

    private EditNote? HitNote(Point at)
    {
        for (int i = notes.Count - 1; i >= 0; i--)
        {
            Rect r = NoteRect(notes[i]);
            r.Inflate(0, 0.5);
            if (r.Contains(at)) return notes[i];
        }

        return null;
    }

    // ---------- keyboard ----------

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool ctrl = (Mods & ModifierKeys.Control) != 0, shift = (Mods & ModifierKeys.Shift) != 0;
        if (mode != Mode.None)
        {
            if (e.Key == Key.Escape)
            {
                CancelGesture();
                InvalidateVisual();
                e.Handled = true;
            }

            return;
        }

        List<EditNote> chosen = [.. notes.Where(n => n.Selected)];
        if (KeyMap.FromPress(e.Key, e.SystemKey, Mods) is { } chord && KeyMap.ViewCommandFor(OwnKeys(), "roll", chord) is { } command)
        {
            if (RunCommand(command.Id, chosen)) e.Handled = true;
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.A && notes.Any(n => n.Selected))
        {
            // NT19b: Alt+A selects the chords of the selected notes (the same chord mark, or the notes that start together)
            ISet<int> chordNotes = NotesText.ChordOf([.. notes.Select(n => n.Whole(grid))], SelectedPlaces);
            for (int i = 0; i < notes.Count; i++) notes[i].Selected = chordNotes.Contains(i);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.V && KeyMap.ActiveProfile == KeyMap.ProfileFlStudio)
        {
            // Alt+V: the notes of the other clips behind these, only with the Nectar keys and while the roll has the keyboard (else it opens the menu View)
            RunCommand("roll-ghosts");
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.A when ctrl:
                foreach (EditNote n in notes) n.Selected = true;
                InvalidateVisual();
                e.Handled = true;
                break;
            case Key.Escape:
                foreach (EditNote n in notes) n.Selected = false;
                InvalidateVisual();
                e.Handled = true;
                break;
            case Key.Delete or Key.Back when chosen.Count > 0 && !(ctrl && e.Key == Key.Back):   // Ctrl+Backspace takes only their curves away, below
                DeleteNotes(chosen);
                e.Handled = true;
                break;
            case Key.OemOpenBrackets or Key.OemCloseBrackets:
                // [ and ] pick the field of the lane (the tabs of the lane do the same with the mouse)
                CycleField(e.Key == Key.OemCloseBrackets ? 1 : -1);
                e.Handled = true;
                break;
            case Key.Insert when chosen.Count > 0:
                AddCurvePoint();
                e.Handled = true;
                break;
            case Key.Back when ctrl && chosen.Count > 0:
                ClearCurves();
                e.Handled = true;
                break;
            case Key.Up or Key.Down when chosen.Count > 0 && !ctrl:
                // Up and Down move a semitone, Shift an octave (Ctrl+Up and Ctrl+Down are an octave too, as a command of the key map)
                MoveSelectedPitch(chosen, (e.Key == Key.Up ? 1 : -1) * (shift ? 12 : 1));
                e.Handled = true;
                break;
            case Key.Left or Key.Right when chosen.Count > 0:
                int dir = e.Key == Key.Right ? 1 : -1;
                double shiftBy = dir * gridBeats;
                if (chosen.All(n => n.Start + shiftBy >= -1e-9 && (dir < 0 || n.Start + n.Length + shiftBy <= ClipEnd + 1e-6)))
                {
                    foreach (EditNote n in chosen) (n.Start, n.Length) = RollTies.Settle(Math.Max(0, n.Start + shiftBy), n.Length);
                    RaiseChanged();
                }
                else if (dir > 0) ClipEndReached?.Invoke();

                e.Handled = true;
                break;
        }
    }

    // ---------- commands ----------

    /// <summary>Runs a command of the roll (copy, cut, paste, paste text, duplicate, quantize, split); false when it did nothing.</summary>
    /// <param name="id">The command id of the key map.</param>
    /// <returns>True when it was the roll's.</returns>
    public bool RunCommand(string id) => RunCommand(id, [.. notes.Where(n => n.Selected)]);

    // NT19 part 2: a chord action on the chords of the selection (NotesText.Voiced, the rule of the note steps); one change of the clip text
    private bool VoiceChords(string action)
    {
        int[] after = NotesText.Voiced([.. notes.Select(n => n.Whole(grid))], SelectedPlaces, action, grid);
        if (after.Select((p, i) => p == notes[i].Pitch).All(same => same)) return true;
        for (int i = 0; i < notes.Count; i++) notes[i].Pitch = after[i];
        RaiseChanged();
        return true;
    }

    private bool RunCommand(string id, List<EditNote> chosen)
    {
        switch (id)
        {
            case "roll-copy":
                if (chosen.Count == 0) return false;
                CopyNotes(chosen);
                return true;
            case "roll-cut":
                if (chosen.Count == 0) return false;
                CopyNotes(chosen);
                foreach (EditNote n in chosen) notes.Remove(n);
                RaiseChanged();
                return true;
            case "roll-paste":
                return PasteNotes(clipboard, PasteBeat());
            case "roll-paste-text":
                return PasteNotes(TextFromClipboard(), PasteBeat());
            case "roll-duplicate":
                if (chosen.Count == 0 || RollEdits.DuplicateAt([.. chosen.Select(Item)]) is not { } after) return false;
                // the next bar or line, so that a rest at the end goes along (issue 4)
                if (FullGestures) after = RollEdits.RepeatAt([.. chosen.Select(Item)], [.. notes.Where(n => !n.Selected).Select(Item)], IsFree ? 0 : gridBeats, grid) ?? after;
                return PasteNotes(RollEdits.Copy(chosen.Select(Item)), after);
            case "roll-deselect":
                foreach (EditNote n in notes) n.Selected = false;
                InvalidateVisual();
                return true;
            case "roll-ghosts":
                GhostsToggled?.Invoke();
                return true;
            case "roll-quantize":
                return QuantizeNotes(chosen.Count > 0 ? chosen : [.. notes]);
            case "roll-split":
                return SplitAtPlay(chosen.Count > 0 ? chosen : [.. notes]);
            case "roll-chord-inversion-up" or "roll-chord-inversion-down" or "roll-chord-drop2" or "roll-chord-open" or "roll-chord-close":
                return chosen.Count > 0 && VoiceChords(id["roll-chord-".Length..]);
            default:
                return RunViewCommand(id, chosen);
        }
    }

    private static RollItem Item(EditNote n) => new(n.Start, n.Length, n.Pitch, n.Velocity, n.Marks, n.Voice, n.Tie is not null);

    private static EditNote NoteOf(RollItem item) => new(item.Start, item.Length, item.Pitch, item.Velocity) { Marks = item.Marks, Voice = item.Voice };

    // the copy goes to the clipboard of the rolls and, as note text, to the clipboard of Windows (to paste into another app or a source)
    private void CopyNotes(List<EditNote> chosen)
    {
        clipboard = RollEdits.Copy(chosen.Select(Item));
        try
        {
            string text = NotesText.Format(RollTies.Write([.. RollEdits.Place(clipboard, 0, grid, whole: true).Select(NoteOf)], grid), []);
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // another program holds the clipboard of Windows: the copy is still in the rolls
        }
    }

    private List<RollItem> TextFromClipboard()
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return [];
        }

        (List<RollNote> parsed, _) = NotesText.Parse(text);
        return RollEdits.Copy(RollTies.Read(parsed, grid).Select(Item));   // read in the meter of this song
    }

    // where a paste goes: at the pointer when it is over the grid (on the grid), else at the play position, else at the start of the selection or bar 1
    private double PasteBeat()
    {
        Point at = Mouse.GetPosition(this);
        if (IsMouseOver && at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom) return Math.Max(0, grid.Down(BeatAt(at.X), gridBeats));
        if (playBar is { } bar) return Math.Max(0, grid.Down(grid.At(bar), gridBeats));
        return notes.Where(n => n.Selected).Select(n => n.Start).DefaultIfEmpty(0).Min();
    }

    private bool PasteNotes(List<RollItem> copied, double at)
    {
        List<RollItem> placed = RollEdits.Place(copied, at, grid, whole: true);
        if (placed.Count == 0) return false;
        foreach (EditNote n in notes) n.Selected = false;
        foreach (RollItem p in placed)
        {
            EditNote added = NoteOf(p);
            added.Selected = true;   // the pasted notes stay selected
            notes.Add(added);
        }

        RaiseChanged();
        return true;
    }

    private bool QuantizeNotes(List<EditNote> target)
    {
        bool changed = false;
        foreach (EditNote n in target)
        {
            RollItem q = RollEdits.Quantize(Item(n), gridBeats, quantizeStrength, grid);
            if (q.Start == n.Start && q.Length == n.Length) continue;
            if (q.Start + q.Length > Math.Max(ClipEnd, n.Start + n.Length) + 1e-6) continue;   // it would end past the clip: it stays, as on the web
            n.Start = q.Start;
            n.Length = q.Length;
            changed = true;
        }

        if (!changed) return false;
        // two notes that landed on one start and pitch become one (the first wins), as on the web
        HashSet<(double, int)> seen = [];
        notes.RemoveAll(n => !seen.Add((Math.Round(n.Start, 6), n.Pitch)));
        RaiseChanged();
        return true;
    }

    private bool SplitAtPlay(List<EditNote> target)
    {
        if (playBar is not { } bar) return false;
        double at = R(grid.At(bar));
        bool changed = false;
        foreach (EditNote n in target.ToList()) changed |= SplitNote(n, at);
        if (changed) RaiseChanged();
        return changed;
    }

    // splits one note in two at a beat; the second part is selected like the first
    private bool SplitNote(EditNote note, double at)
    {
        if (RollEdits.Split(Item(note), at) is not { } parts) return false;
        (note.Length, note.Marks) = (parts.First.Length, parts.First.Marks);
        EditNote second = NoteOf(parts.Second);   // no tie: it is struck again
        second.Selected = note.Selected;
        notes.Insert(notes.IndexOf(note) + 1, second);
        return true;
    }

    // ---------- helpers ----------

    private static double R(double value) => Math.Round(value, 6);

    private void Preview(int pitch)
    {
        Sound(pitch);
        NotePreviewRequested?.Invoke(pitch);
    }

    /// <summary>Gets or sets what the last audition played (the pitch, then the instrument or "tone"), set by the host; the value of the roll's automation peer.</summary>
    public string AuditionHeard { get; set; } = string.Empty;

    /// <summary>Plays a key as a click on it does (UI Automation sets the roll's value to a pitch).</summary>
    /// <param name="pitch">The MIDI pitch (0-127).</param>
    public void Audition(int pitch) => Preview(Math.Clamp(pitch, 0, 127));

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new RollPeer(this);

    // the roll as a value for UI Automation: setting a pitch plays that key, the value says what the last audition played
    private sealed class RollPeer(PianoRollView roll)
        : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(roll), System.Windows.Automation.Provider.IValueProvider
    {
        public bool IsReadOnly => false;

        public string Value => roll.AuditionHeard;

        public void SetValue(string value)
        {
            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, invariant, out int pitch)) throw new ArgumentException("a MIDI pitch", nameof(value));
            roll.Audition(pitch);
        }

        public override object? GetPattern(System.Windows.Automation.Peers.PatternInterface patternInterface) =>
            patternInterface == System.Windows.Automation.Peers.PatternInterface.Value ? this : base.GetPattern(patternInterface);

        // a pane that takes the keyboard focus, as the other drawn views (DrawnViewPeer); the value pattern is the audition
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            System.Windows.Automation.Peers.AutomationControlType.Pane;

        protected override bool IsKeyboardFocusableCore() => true;

        protected override string GetClassNameCore() => nameof(PianoRollView);
    }

    private void RaiseChanged()
    {
        string text = NotesText.Format(RollTies.Write(notes, grid), unread);
        // compared with the shown notes in the form this roll writes them: the text it was given may be written another way (a pipeline adds chord marks)
        switch (RollWrite.Decide(ReadOnly, shownFormatted, text))
        {
            case RollWrite.Outcome.Nothing:
                InvalidateVisual();
                return;
            case RollWrite.Outcome.Refuse:
                {
                    // a read-only roll (what a pipeline makes) takes the change back at once and says why (owner finding 2026-12-01: a note could be added and removed)
                    string back = lastText ?? string.Empty;
                    lastText = null;
                    Show(back, grid, bars);
                    EditRefused?.Invoke();
                    AskToEdit();
                    return;
                }
        }

        lastText = text;
        shownFormatted = text;
        ClampScroll();
        InvalidateVisual();
        NotesChanged?.Invoke(text);
    }

    private static FormattedText Text(string text, double size, Brush brush, double dpi) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, dpi);

    private static Brush[] Fills(byte r, byte g, byte b)
    {
        Brush[] fills = new Brush[128];
        for (int v = 0; v < 128; v++)
        {
            byte alpha = (byte)Math.Round(255 * (0.3 + (0.7 * v / 127.0)));
            fills[v] = Frozen(new SolidColorBrush(Color.FromArgb(alpha, r, g, b)));
        }

        return fills;
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
