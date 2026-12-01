using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>
/// The native piano roll: draws the notes of one notes text with WPF's drawing context (no element per note). A click on an empty spot adds a note of one
/// grid step, a drag moves the notes (time snapped to the grid, pitch by row), a drag on the right edge resizes, a right click or Delete removes, a drag on an
/// empty spot selects with a rubber band. Ctrl+A selects all, the arrows move the selection, the wheel scrolls (Shift: time, Ctrl: zoom time).
/// A lane under the grid shows the velocity of every note as a bar; dragging a bar changes it (of all selected notes together when the bar's note is selected).
/// The text stays the truth: after each finished gesture <see cref="NotesChanged"/> carries the new text and the host writes it (and undoes it).
/// A note never crosses a bar line (the engine refuses such an entry), so a move or resize keeps every note inside one bar.
/// </summary>
public sealed class PianoRollView : FrameworkElement
{
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Brush BlackRow = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x19, 0x19, 0x19)));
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
    private static readonly Pen KeySplit = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
    private static readonly Pen NoteBorder = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x5C, 0xB8, 0xFF)), 1));
    private static readonly Pen SelectedBorder = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xE0, 0xF0, 0xFF)), 1.5));
    private static readonly Pen PlayPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71)), 1.5));
    private static readonly Brush LaneBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush[] NoteFill = Fills(0x00, 0x7A, 0xCC);
    private static readonly Brush[] SelectedFill = Fills(0x37, 0x94, 0xFF);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private const double KeysWidth = 56;
    private const double RulerHeight = 22;
    private const double RowHeight = 12;
    private const double VelocityHeight = 70;
    private const double LaneGrab = 4;
    private const double EdgeGrab = 6;
    private const double DragStart = 4;
    private const int DefaultVelocity = 96;

    private readonly List<EditNote> notes = [];
    private List<string> unread = [];
    private double beatsPerBar = 4;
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
    private HashSet<EditNote> bandBase = [];
    private int lastPreviewPitch = -1;

    private enum Mode { None, Pending, Band, Move, Resize, Key, Velocity, Pan, Ruler, Ramp }

    /// <summary>
    /// Gets or sets whether the web mouse scheme is on (the setting "Mouse in the editors"): a drag on an empty spot moves the view and Shift and a drag selects.
    /// In the Studio scheme a drag on an empty spot selects. The middle button moves the view in both.
    /// </summary>
    public bool WebControls { get; set; }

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
    private double quantizeStrength = 1;

    /// <summary>Gets or sets the person's own keys (the window sets it): the roll runs its keys (copy, paste, duplicate, quantize, split) from the key map with them.</summary>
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

    /// <summary>Raised with a MIDI pitch when a key is clicked or a note is added or grabbed, so the host can play it.</summary>
    public event Action<int>? NotePreviewRequested;

    /// <summary>Creates the view.</summary>
    public PianoRollView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    /// <summary>Gets or sets the grid step in beats (1, 0.5, 0.25, 0.125 ...): the time snap and the length of a new note.</summary>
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

    /// <summary>Shows a notes text in a meter of <paramref name="beatsPerBar"/> beats per bar over at least <paramref name="bars"/> bars.
    /// The scroll position stays; the selection stays when the text is the one this view raised last.</summary>
    public void Show(string notesText, double beatsPerBar, int bars)
    {
        double meter = double.IsFinite(beatsPerBar) && beatsPerBar > 0 ? beatsPerBar : 4;
        int shownBars = Math.Max(1, bars);
        if (mode != Mode.None) CancelGesture();
        if (lastText is not null && string.Equals(notesText, lastText, StringComparison.Ordinal) && meter == this.beatsPerBar)
        {
            this.bars = shownBars;
            ClampScroll();
            InvalidateVisual();
            return;
        }

        this.beatsPerBar = meter;
        this.bars = shownBars;
        (List<RollNote> parsed, List<string> rest) = NotesText.Parse(notesText ?? string.Empty);
        notes.Clear();
        foreach (RollNote n in parsed) notes.Add(new EditNote(n, meter));
        unread = rest;
        lastText = notesText;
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
        InvalidateVisual();
    }

    // ---------- geometry ----------

    private double GridLeft => KeysWidth;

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
    public double BeatsPerBar => beatsPerBar;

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

    private double GridHeight => Math.Max(0, ActualHeight - RulerHeight - VelocityHeight);

    private double GridBottom => GridTop + GridHeight;

    /// <summary>The y of velocity 0 in the lane (a bar of velocity 127 reaches <see cref="LaneValueHeight"/> above it).</summary>
    private double LaneValueBottom => ActualHeight - 3;

    private double LaneValueHeight => Math.Max(1, VelocityHeight - 9);

    private double ShownBeats
    {
        get
        {
            double end = notes.Count == 0 ? 0 : notes.Max(n => n.Start + n.Length);
            int lastBar = Math.Max(bars, (int)Math.Ceiling((end - 1e-9) / beatsPerBar));
            return (lastBar + 1) * beatsPerBar;   // one spare bar to write into
        }
    }

    private double XOf(double beat) => GridLeft + (beat * pixelsPerBeat) - scrollX;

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
        scrollX = 0;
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
        if (lastView != (pixelsPerBeat, scrollX))
        {
            lastView = (pixelsPerBeat, scrollX);
            Dispatcher.BeginInvoke(() => ViewChanged?.Invoke());   // after this draw: the lanes draw again with the new zoom or scroll
        }

        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        if (w <= KeysWidth || h <= RulerHeight + VelocityHeight) return;
        double gb = GridBottom;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect grid = new(GridLeft, GridTop, GridWidth, GridHeight);
        int top = PitchAt(GridTop), bottom = PitchAt(gb - 0.01);

        dc.PushClip(new RectangleGeometry(grid));
        for (int p = bottom; p <= top; p++)
        {
            double y = YOf(p);
            if (IsBlack(p)) dc.DrawRectangle(BlackRow, null, new Rect(GridLeft, y, GridWidth, RowHeight));
            if (p % 12 == 0) dc.DrawLine(OctavePen, new Point(GridLeft, y + RowHeight - 0.5), new Point(w, y + RowHeight - 0.5));
        }

        double firstBeat = Math.Max(0, BeatAt(GridLeft)), lastBeat = BeatAt(w);
        double barsEnd = bars * beatsPerBar;
        if (XOf(barsEnd) < w) dc.DrawRectangle(OutsideBars, null, new Rect(Math.Max(GridLeft, XOf(barsEnd)), GridTop, w, GridHeight));
        DrawTimeLines(dc, firstBeat, lastBeat, GridTop, gb);

        foreach (EditNote n in notes)
        {
            Rect r = NoteRect(n);
            if (r.Right < GridLeft || r.Left > w || r.Bottom < GridTop || r.Top > gb) continue;
            int v = Math.Clamp(n.Velocity, 0, 127);
            dc.DrawRectangle(n.Selected ? SelectedFill[v] : NoteFill[v], n.Selected ? SelectedBorder : NoteBorder, r);
        }

        if (mode == Mode.Band)
        {
            dc.DrawRectangle(BandFill, BandPen, new Rect(downAt, mouseAt));
        }

        if ((rulerDraft ?? loop) is { } shownLoop)
        {
            double lx = XOf((shownLoop.Start - 1) * beatsPerBar), rx = XOf(shownLoop.End * beatsPerBar);
            dc.DrawRectangle(LoopShade, null, new Rect(lx, GridTop, Math.Max(0, rx - lx), GridHeight));
        }

        if (playBar is { } bar)
        {
            double x = XOf((bar - 1) * beatsPerBar);
            if (x >= GridLeft && x <= w) dc.DrawLine(PlayPen, new Point(x, GridTop), new Point(x, gb));
        }

        dc.Pop();
        DrawVelocityLane(dc, firstBeat, lastBeat, w, h, dpi);

        // the keyboard column
        dc.PushClip(new RectangleGeometry(new Rect(0, GridTop, KeysWidth, GridHeight)));
        dc.DrawRectangle(KeysBack, null, new Rect(0, GridTop, KeysWidth, GridHeight));
        for (int p = bottom; p <= top; p++)
        {
            double y = YOf(p);
            bool black = IsBlack(p);
            Brush key = litKey == p ? KeyLit : black ? BlackKey : WhiteKey;
            dc.DrawRectangle(key, null, new Rect(0, y, black ? KeysWidth * 0.6 : KeysWidth - 1, RowHeight - 1));
            if (!black) dc.DrawLine(KeySplit, new Point(0, y + RowHeight - 0.5), new Point(KeysWidth, y + RowHeight - 0.5));
            if (p % 12 == 0)
            {
                string name = string.Create(CultureInfo.InvariantCulture, $"C{(p / 12) - 1}");
                FormattedText label = Text(name, 9, LabelBrush, dpi);
                dc.DrawText(label, new Point(KeysWidth - label.Width - 4, y + ((RowHeight - label.Height) / 2)));
            }
        }

        dc.Pop();

        // the bar ruler
        dc.DrawRectangle(KeysBack, null, new Rect(0, 0, w, RulerHeight));
        dc.PushClip(new RectangleGeometry(new Rect(GridLeft, 0, GridWidth, RulerHeight)));
        int firstBar = Math.Max(0, (int)Math.Floor(firstBeat / beatsPerBar));
        int lastBarShown = (int)Math.Ceiling(lastBeat / beatsPerBar);
        double barPixels = beatsPerBar * pixelsPerBeat;
        int every = 1;
        while (barPixels * every < 28) every *= 2;
        for (int b = firstBar; b <= lastBarShown; b++)
        {
            double x = XOf(b * beatsPerBar);
            dc.DrawLine(BarPen, new Point(x + 0.5, RulerHeight * 0.45), new Point(x + 0.5, RulerHeight));
            if (b % every == 0)
            {
                FormattedText number = Text((b + 1).ToString(CultureInfo.InvariantCulture), 10, b < bars ? RulerText : LabelBrush, dpi);
                dc.DrawText(number, new Point(x + 4, 3));
            }
        }

        if ((rulerDraft ?? loop) is { } bracket)
        {
            // the loop bracket: a band over the bars with a line along its top (drag on the ruler to set it, right-click to clear it)
            double lx = XOf((bracket.Start - 1) * beatsPerBar), rx = XOf(bracket.End * beatsPerBar);
            dc.DrawRectangle(LoopFill, null, new Rect(lx, 0, Math.Max(0, rx - lx), RulerHeight));
            dc.DrawLine(LoopPen, new Point(lx, 1), new Point(rx, 1));
            dc.DrawLine(LoopPen, new Point(lx + 1, 1), new Point(lx + 1, RulerHeight * 0.6));
            dc.DrawLine(LoopPen, new Point(rx - 1, 1), new Point(rx - 1, RulerHeight * 0.6));
        }

        if (playBar is { } now)
        {
            double x = XOf((now - 1) * beatsPerBar);
            dc.DrawLine(PlayPen, new Point(x, 0), new Point(x, RulerHeight));
        }

        dc.Pop();
        dc.DrawLine(BarPen, new Point(0, RulerHeight - 0.5), new Point(w, RulerHeight - 0.5));
        dc.DrawLine(BarPen, new Point(KeysWidth - 0.5, 0), new Point(KeysWidth - 0.5, h));
    }

    /// <summary>The velocity lane under the grid: a bar per note at its start, as high as its velocity, in the colour of the note.</summary>
    private void DrawVelocityLane(DrawingContext dc, double firstBeat, double lastBeat, double w, double h, double dpi)
    {
        double laneTop = GridBottom;
        dc.DrawRectangle(LaneBack, null, new Rect(0, laneTop, w, h - laneTop));
        dc.DrawRectangle(KeysBack, null, new Rect(0, laneTop, KeysWidth, h - laneTop));
        FormattedText label = Text("Velocity", 9, LabelBrush, dpi);
        dc.DrawText(label, new Point(4, laneTop + 4));
        dc.PushClip(new RectangleGeometry(new Rect(GridLeft, laneTop, Math.Max(0, w - GridLeft), h - laneTop)));
        DrawTimeLines(dc, firstBeat, lastBeat, laneTop, h);
        double half = LaneValueBottom - (LaneValueHeight * 64 / 127.0);
        dc.DrawLine(StepPen, new Point(GridLeft, half), new Point(w, half));
        foreach (EditNote n in notes.Where(x => !x.Selected).Concat(notes.Where(x => x.Selected)))
        {
            Rect bar = VelocityRect(n);
            if (bar.Right < GridLeft || bar.Left > w) continue;
            int v = Math.Clamp(n.Velocity, 0, 127);
            dc.DrawRectangle(n.Selected ? SelectedFill[v] : NoteFill[v], n.Selected ? SelectedBorder : NoteBorder, bar);
        }

        dc.Pop();
        dc.DrawLine(BarPen, new Point(0, laneTop + 0.5), new Point(w, laneTop + 0.5));
    }

    private Rect VelocityRect(EditNote n)
    {
        double width = Math.Clamp((n.Length * pixelsPerBeat) - 1, 3, 7);
        double height = Math.Max(1, LaneValueHeight * Math.Clamp(n.Velocity, 1, 127) / 127.0);
        return new Rect(XOf(n.Start), LaneValueBottom - height, width, height);
    }

    private int VelocityAt(double y) => Math.Clamp((int)Math.Round((LaneValueBottom - y) / LaneValueHeight * 127), 1, 127);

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
        while (step * pixelsPerBeat < 6) step *= 2;   // fine steps are left out when zoomed far out (and the loop ends)
        long first = (long)Math.Floor(firstBeat / step), last = (long)Math.Ceiling(lastBeat / step);
        for (long i = first; i <= last; i++)
        {
            double beat = i * step;
            double x = Math.Round(XOf(beat)) + 0.5;
            Pen pen = IsMultiple(beat, beatsPerBar) ? BarPen : IsMultiple(beat, 1) ? BeatPen : StepPen;
            if (pen == StepPen && step >= 1) continue;
            dc.DrawLine(pen, new Point(x, top), new Point(x, bottom));
        }

        if (step > 1)
        {
            // zoomed far out: still draw every bar line
            for (long b = (long)Math.Floor(firstBeat / beatsPerBar); b * beatsPerBar <= lastBeat; b++)
            {
                double x = Math.Round(XOf(b * beatsPerBar)) + 0.5;
                dc.DrawLine(BarPen, new Point(x, top), new Point(x, bottom));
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
        ModifierKeys mods = Keyboard.Modifiers;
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

        if ((mods & ModifierKeys.Control) != 0)
        {
            double beat = BeatAt(Math.Max(at.X, GridLeft));
            pixelsPerBeat = Math.Clamp(pixelsPerBeat * Math.Pow(1.2, notches), 4, 600);
            scrollX = (beat * pixelsPerBeat) - (Math.Max(at.X, GridLeft) - GridLeft);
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
        Point at = e.GetPosition(this);
        if (mode != Mode.None) { e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Middle && at.Y >= GridTop && at.Y < GridBottom)
        {
            StartPan(at, MouseButton.Middle);   // the middle button moves the view in both schemes
            e.Handled = true;
            return;
        }

        if (at.Y < GridTop && at.X >= GridLeft)
        {
            if (e.ChangedButton == MouseButton.Right)
            {
                LoopRequested?.Invoke(null);   // right-click on the ruler clears the loop
                e.Handled = true;
                return;
            }

            if (e.ChangedButton == MouseButton.Left)
            {
                downAt = mouseAt = at;
                rulerFrom = Math.Max(0, BeatAt(at.X));
                rulerDraft = null;
                mode = Mode.Ruler;
                CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            if (at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom && HitNote(at) is { } doomed)
            {
                notes.Remove(doomed);
                RaiseChanged();
            }

            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || at.Y < GridTop) return;
        downAt = mouseAt = at;
        if (at.Y >= GridBottom)
        {
            if (at.X >= GridLeft && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 && notes.Count > 0)
            {
                // Shift+drag in the lane draws a ramp: the notes that start under it (of the selection, else all) get the velocities along the line
                IEnumerable<EditNote> target = notes.Any(n => n.Selected) ? notes.Where(n => n.Selected) : notes;
                velocityOrigin = target.ToDictionary(x => x, x => x.Velocity);
                rampFrom = (Math.Max(0, BeatAt(at.X)), VelocityAt(at.Y));
                mode = Mode.Ramp;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            if (at.X >= GridLeft && e.ClickCount == 2 && HitVelocity(at) is { } reset)
            {
                // a double click on a bar puts the velocity back (of the selection when the bar's note is selected)
                IEnumerable<EditNote> together = reset.Selected ? notes.Where(x => x.Selected) : new[] { reset };
                bool changed = false;
                foreach (EditNote n in together)
                {
                    changed |= n.Velocity != DefaultVelocity;
                    n.Velocity = DefaultVelocity;
                }

                if (changed) RaiseChanged();
                e.Handled = true;
                return;
            }

            if (at.X >= GridLeft && HitVelocity(at) is { } bar)
            {
                grabbed = bar;
                IEnumerable<EditNote> together = bar.Selected ? notes.Where(x => x.Selected) : new[] { bar };
                velocityOrigin = together.ToDictionary(x => x, x => x.Velocity);
                mode = Mode.Velocity;
                VelocityTo(at);
                CaptureMouse();
                InvalidateVisual();
            }

            e.Handled = true;
            return;
        }

        if (at.X < GridLeft)
        {
            mode = Mode.Key;
            litKey = PitchAt(at.Y);
            Preview(litKey.Value);
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (StampAt is { } stamp && at.Y >= GridTop && at.Y < GridBottom && HitNote(at) is null
            && stamp(Math.Max(0, Math.Floor((BeatAt(at.X) / gridBeats) + 1e-9) * gridBeats), PitchAt(at.Y)))
        {
            e.Handled = true;   // the chord stamp took the click
            return;
        }

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && !ctrl && HitNote(at) is { } cut)
        {
            // Alt+click splits the note at the click (on the grid; the web's slice)
            double atBeat = Math.Round(BeatAt(at.X) / gridBeats) * gridBeats;
            if (SplitNote(cut, atBeat)) RaiseChanged();
            e.Handled = true;
            return;
        }

        if (HitNote(at) is { } hit)
        {
            if (ctrl)
            {
                hit.Selected = !hit.Selected;
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            if (!hit.Selected)
            {
                foreach (EditNote n in notes) n.Selected = false;
                hit.Selected = true;
            }

            grabbed = hit;
            lastVelocity = hit.Velocity;
            Rect r = NoteRect(hit);
            mode = at.X >= r.Right - EdgeGrab && r.Width > EdgeGrab * 2 ? Mode.Resize : Mode.Move;
            origin = notes.Where(n => n.Selected).ToDictionary(n => n, n => (n.Start, n.Length, n.Pitch));
            lastPreviewPitch = hit.Pitch;
            Preview(hit.Pitch);
        }
        else
        {
            mode = Mode.Pending;
            pressShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            panX0 = scrollX;
            panY0 = scrollY;
            panButton = MouseButton.Left;
            bandBase = ctrl ? new HashSet<EditNote>(notes.Where(n => n.Selected)) : new HashSet<EditNote>();
        }

        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        if (mode == Mode.None)
        {
            if (at.Y >= GridBottom)
            {
                Cursor = at.X >= GridLeft && HitVelocity(at) is not null ? Cursors.SizeNS : null;
                return;
            }

            Cursor = at.X >= GridLeft && at.Y >= GridTop && HitNote(at) is { } n && at.X >= NoteRect(n).Right - EdgeGrab && NoteRect(n).Width > EdgeGrab * 2
                ? Cursors.SizeWE
                : null;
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
                }

                break;
            case Mode.Pending:
                if (Math.Abs(at.X - downAt.X) > DragStart || Math.Abs(at.Y - downAt.Y) > DragStart)
                {
                    if (WebControls && !pressShift) mode = Mode.Pan;   // the web scheme: the empty grid is dragged along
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
                break;
            case Mode.Move:
                MoveTo(at);
                break;
            case Mode.Resize:
                ResizeTo(at);
                break;
            case Mode.Velocity:
                VelocityTo(at);
                break;
            case Mode.Ruler:
                rulerDraft = Math.Abs(at.X - downAt.X) > DragStart ? RollEdits.LoopBars(rulerFrom, Math.Max(0, BeatAt(at.X)), beatsPerBar) : null;
                break;
            case Mode.Ramp:
                RampTo(at);
                break;
        }

        InvalidateVisual();
    }

    // the ramp of the velocity lane, from where the drag began to the mouse
    private void RampTo(Point at)
    {
        List<EditNote> target = [.. velocityOrigin.Keys];
        foreach ((EditNote n, int v) in velocityOrigin) n.Velocity = v;
        Dictionary<int, int> ramp = RollEdits.Ramp([.. target.Select(n => n.Start)], rampFrom.Beat, rampFrom.Velocity, Math.Max(0, BeatAt(at.X)), VelocityAt(at.Y));
        foreach ((int i, int v) in ramp) target[i].Velocity = v;
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (mode == Mode.None || e.ChangedButton != (mode == Mode.Pan ? panButton : MouseButton.Left)) return;
        Point at = e.GetPosition(this);
        if (mode is Mode.Move or Mode.Resize or Mode.Band or Mode.Velocity or Mode.Ruler or Mode.Ramp) Drag(at);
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
        if (ended == Mode.Pending && at is { } spot) AddAt(spot);
        else if (ended is Mode.Move or Mode.Resize && origin.Any(o => o.Key.Start != o.Value.Start || o.Key.Length != o.Value.Length || o.Key.Pitch != o.Value.Pitch))
        {
            RaiseChanged();
        }
        else if (ended == Mode.Ruler)
        {
            if (rulerDraft is { } range) LoopRequested?.Invoke(range);
            else if (at is not null) SeekRequested?.Invoke(1 + (rulerFrom / beatsPerBar));   // a click on the ruler: the song plays from there
            rulerDraft = null;
        }
        else if (ended == Mode.Ramp && velocityOrigin.Any(o => o.Key.Velocity != o.Value))
        {
            RaiseChanged();
        }
        else if (ended == Mode.Velocity && velocityOrigin.Any(o => o.Key.Velocity != o.Value))
        {
            if (grabbed is not null) lastVelocity = grabbed.Velocity;
            RaiseChanged();
        }

        grabbed = null;
        origin = [];
        velocityOrigin = [];
        bandBase = [];
        InvalidateVisual();
    }

    private void CancelGesture()
    {
        mode = Mode.None;
        foreach ((EditNote n, var o) in origin)
        {
            n.Start = o.Start;
            n.Length = o.Length;
            n.Pitch = o.Pitch;
        }

        foreach ((EditNote n, int v) in velocityOrigin) n.Velocity = v;
        velocityOrigin = [];
        rulerDraft = null;
        litKey = null;
        grabbed = null;
        origin = [];
        bandBase = [];
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void AddAt(Point at)
    {
        double start = Math.Max(0, Math.Floor((BeatAt(at.X) / gridBeats) + 1e-9) * gridBeats);
        int pitch = PitchAt(at.Y);
        double barEnd = BarEnd(start);
        double length = Math.Min(gridBeats, barEnd - start);
        if (length <= 1e-6) return;
        foreach (EditNote n in notes) n.Selected = false;
        EditNote added = new(R(start), R(length), pitch, lastVelocity) { Selected = true };
        notes.Add(added);
        Preview(pitch);
        RaiseChanged();
    }

    private void MoveTo(Point at)
    {
        if (grabbed is null || !origin.TryGetValue(grabbed, out var g)) return;
        bool free = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        double raw = g.Start + ((at.X - downAt.X) / pixelsPerBeat);
        double target = free ? raw : Math.Round(raw / gridBeats) * gridBeats;
        double delta = target - g.Start;
        double minStart = origin.Values.Min(o => o.Start);
        delta = Math.Max(delta, -minStart);
        int dPitch = -(int)Math.Round((at.Y - downAt.Y) / RowHeight);
        int minPitch = origin.Values.Min(o => o.Pitch), maxPitch = origin.Values.Max(o => o.Pitch);
        dPitch = Math.Clamp(dPitch, -minPitch, 127 - maxPitch);
        foreach ((EditNote n, var o) in origin)
        {
            n.Length = o.Length;
            n.Start = FitInBar(R(o.Start + delta), o.Length, 0);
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
        bool free = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        double rawEnd = g.Start + g.Length + ((at.X - downAt.X) / pixelsPerBeat);
        double end = free ? rawEnd : Math.Round(rawEnd / gridBeats) * gridBeats;
        double delta = end - (g.Start + g.Length);
        foreach ((EditNote n, var o) in origin)
        {
            double room = BarEnd(o.Start) - o.Start;
            double smallest = Math.Min(free ? 0.01 : gridBeats, room);
            n.Length = R(Math.Clamp(o.Length + delta, Math.Max(smallest, 1e-6), Math.Max(room, 1e-6)));
        }
    }

    /// <summary>Sets the velocity of the grabbed bar to the height of the mouse; the other notes of the drag move by the same amount (each kept in 1-127).</summary>
    private void VelocityTo(Point at)
    {
        if (grabbed is null || !velocityOrigin.TryGetValue(grabbed, out int start)) return;
        int delta = VelocityAt(at.Y) - start;
        foreach ((EditNote n, int v) in velocityOrigin) n.Velocity = Math.Clamp(v + delta, 1, 127);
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
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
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
        if (KeyMap.FromPress(e.Key, e.SystemKey, Keyboard.Modifiers) is { } chord && KeyMap.ViewCommandFor(OwnKeys(), "roll", chord) is { } command)
        {
            if (RunCommand(command.Id, chosen)) e.Handled = true;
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
            case Key.Delete or Key.Back when chosen.Count > 0:
                foreach (EditNote n in chosen) notes.Remove(n);
                RaiseChanged();
                e.Handled = true;
                break;
            case Key.Up or Key.Down when chosen.Count > 0:
                int step = (e.Key == Key.Up ? 1 : -1) * (shift ? 12 : 1);
                if (chosen.All(n => n.Pitch + step is >= 0 and <= 127))
                {
                    foreach (EditNote n in chosen) n.Pitch += step;
                    if (chosen.Count == 1) Preview(chosen[0].Pitch);
                    RaiseChanged();
                }

                e.Handled = true;
                break;
            case Key.Left or Key.Right when chosen.Count > 0:
                int dir = e.Key == Key.Right ? 1 : -1;
                double shiftBy = dir * gridBeats;
                if (chosen.All(n => n.Start + shiftBy >= -1e-9))
                {
                    foreach (EditNote n in chosen) n.Start = FitInBar(R(Math.Max(0, n.Start + shiftBy)), n.Length, dir);
                    RaiseChanged();
                }

                e.Handled = true;
                break;
        }
    }

    // ---------- commands ----------

    /// <summary>Runs a command of the roll (copy, cut, paste, paste text, duplicate, quantize, split); false when it did nothing.</summary>
    /// <param name="id">The command id of the key map.</param>
    /// <returns>True when it was the roll's.</returns>
    public bool RunCommand(string id) => RunCommand(id, [.. notes.Where(n => n.Selected)]);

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
                return PasteNotes(RollEdits.Copy(chosen.Select(Item)), after);
            case "roll-quantize":
                return QuantizeNotes(chosen.Count > 0 ? chosen : [.. notes]);
            case "roll-split":
                return SplitAtPlay(chosen.Count > 0 ? chosen : [.. notes]);
            default:
                return false;
        }
    }

    private static RollItem Item(EditNote n) => new(n.Start, n.Length, n.Pitch, n.Velocity);

    // the copy goes to the clipboard of the rolls and, as note text, to the clipboard of Windows (to paste into another app or a source)
    private void CopyNotes(List<EditNote> chosen)
    {
        clipboard = RollEdits.Copy(chosen.Select(Item));
        try
        {
            string text = NotesText.Format(RollEdits.Place(clipboard, 0, beatsPerBar).Select(n => new EditNote(n.Start, n.Length, n.Pitch, n.Velocity).ToRoll(beatsPerBar)), []);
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
        return RollEdits.Copy(parsed.Select(n => new EditNote(n, beatsPerBar)).Select(Item));   // read in the meter of this song
    }

    // where a paste goes: at the pointer when it is over the grid (on the grid), else at the play position, else at the start of the selection or bar 1
    private double PasteBeat()
    {
        Point at = Mouse.GetPosition(this);
        if (IsMouseOver && at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom) return Math.Max(0, Math.Floor((BeatAt(at.X) / gridBeats) + 1e-9) * gridBeats);
        if (playBar is { } bar) return Math.Max(0, Math.Floor((((bar - 1) * beatsPerBar) / gridBeats) + 1e-9) * gridBeats);
        return notes.Where(n => n.Selected).Select(n => n.Start).DefaultIfEmpty(0).Min();
    }

    private bool PasteNotes(List<RollItem> copied, double at)
    {
        List<RollItem> placed = RollEdits.Place(copied, at, beatsPerBar);
        if (placed.Count == 0) return false;
        foreach (EditNote n in notes) n.Selected = false;
        foreach (RollItem p in placed) notes.Add(new EditNote(p.Start, p.Length, p.Pitch, p.Velocity) { Selected = true });   // the pasted notes stay selected
        RaiseChanged();
        return true;
    }

    private bool QuantizeNotes(List<EditNote> target)
    {
        bool changed = false;
        foreach (EditNote n in target)
        {
            RollItem q = RollEdits.Quantize(Item(n), gridBeats, quantizeStrength, beatsPerBar);
            if (q.Start == n.Start && q.Length == n.Length) continue;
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
        double at = R((bar - 1) * beatsPerBar);
        bool changed = false;
        foreach (EditNote n in target.ToList()) changed |= SplitNote(n, at);
        if (changed) RaiseChanged();
        return changed;
    }

    // splits one note in two at a beat; the second part is selected like the first
    private bool SplitNote(EditNote note, double at)
    {
        if (RollEdits.Split(Item(note), at) is not { } parts) return false;
        note.Length = parts.First.Length;
        notes.Insert(notes.IndexOf(note) + 1, new EditNote(parts.Second.Start, parts.Second.Length, parts.Second.Pitch, parts.Second.Velocity) { Selected = note.Selected });
        return true;
    }

    // ---------- helpers ----------

    private double BarEnd(double start) => (Math.Floor((start + 1e-9) / beatsPerBar) + 1) * beatsPerBar;

    /// <summary>Keeps a note inside one bar: a start that would make it cross the next bar line goes to the end of its bar or to the start of the
    /// next bar (direction &gt; 0: next bar, &lt; 0: end of this bar, 0: whichever is nearer).</summary>
    private double FitInBar(double start, double length, int direction)
    {
        if (length >= beatsPerBar - 1e-9) return R(Math.Round(start / beatsPerBar) * beatsPerBar);
        double barEnd = BarEnd(start);
        if (start + length <= barEnd + 1e-9) return start;
        double left = barEnd - length, right = barEnd;
        if (direction > 0) return R(right);
        if (direction < 0) return R(left);
        return R(start - left <= right - start ? left : right);
    }

    private static double R(double value) => Math.Round(value, 6);

    private void Preview(int pitch) => NotePreviewRequested?.Invoke(pitch);

    private void RaiseChanged()
    {
        string text = NotesText.Format(notes.Select(n => n.ToRoll(beatsPerBar)), unread);
        lastText = text;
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

    /// <summary>A note while it is edited: the start in beats from bar 1. A note that ends where it was read keeps its original entry.</summary>
    private sealed class EditNote
    {
        private readonly RollNote? original;
        private readonly (double Start, double Length, int Pitch, int Velocity) read;

        public EditNote(RollNote note, double beatsPerBar)
        {
            original = note;
            Start = NotesText.Start(note, beatsPerBar);
            Length = note.Length;
            Pitch = note.Pitch;
            Velocity = note.Velocity;
            read = (Start, Length, Pitch, Velocity);
        }

        public EditNote(double start, double length, int pitch, int velocity)
        {
            Start = start;
            Length = length;
            Pitch = pitch;
            Velocity = velocity;
            read = (double.NaN, double.NaN, -1, -1);
        }

        public double Start { get; set; }

        public double Length { get; set; }

        public int Pitch { get; set; }

        public int Velocity { get; set; }

        public bool Selected { get; set; }

        public RollNote ToRoll(double beatsPerBar)
        {
            if (original is not null && read == (Start, Length, Pitch, Velocity)) return original;
            double start = Math.Max(0, Math.Round(Start, 6));
            int barIndex = (int)Math.Floor((start + 1e-9) / beatsPerBar);
            double beat = Math.Round(start - (barIndex * beatsPerBar), 6);
            if (beat < 0) beat = 0;
            if (beat >= beatsPerBar - 1e-9)
            {
                barIndex++;
                beat = 0;
            }

            return new RollNote(barIndex + 1, beat, Math.Round(Length, 6), Pitch, Velocity);
        }
    }
}
