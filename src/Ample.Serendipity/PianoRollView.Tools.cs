using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The tools of the roll bar (Draw, Paint, Delete, Slice, Select, Zoom, Play), the height of the rows, the zoom of the view, the left edge of a note, the note window, the
/// note tools of the Tools menu and the line of the status bar.
/// </summary>
public sealed partial class PianoRollView
{
    private static readonly Pen SlicePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x9A, 0xB8)), 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Pen ZoomPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x9F, 0xD3, 0xFF)), 1) { DashStyle = DashStyles.Dash });
    private static readonly Brush ZoomFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x18, 0x9F, 0xD3, 0xFF)));
    private static readonly Pen ScrubPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71)), 1));

    private RollTool tool = ToolDefault;
    private double rowHeight = RollGesture.ClampRow(RowHeightDefault);
    private readonly List<EditNote> painted = [];
    private double paintNext, paintLength;
    private int paintPitch;
    private bool pendingDraw = true;        // a click on an empty spot that ends without a drag draws a note
    private bool pressCtrl;
    private EditNote? drawnNew;             // the note a press drew; it is written when the button goes up
    private MouseButton eraseButton = MouseButton.Right;
    private double rowZoomFrom;             // the row height when a middle drag began
    private double scrubLast;
    private bool rulerSelects;
    private int? hoverKey, soundingKey;
    private System.Windows.Threading.DispatcherTimer? soundTimer;
    private string? statusText;

    /// <summary>Gets or sets the tool a new roll begins with (the Studio sets the saved one).</summary>
    public static RollTool ToolDefault { get; set; } = RollTool.Draw;

    /// <summary>Raised when the person chose a tool (the Studio saves it, the rolls and the strips follow).</summary>
    public static event Action<RollTool>? ToolChosen;

    /// <summary>Makes a tool the choice of the person.</summary>
    /// <param name="chosen">The tool.</param>
    public static void ChooseTool(RollTool chosen)
    {
        ToolDefault = chosen;
        ToolChosen?.Invoke(chosen);
    }

    /// <summary>Gets or sets the height of a row a new roll begins with (the Studio sets the saved one).</summary>
    public static double RowHeightDefault { get; set; } = RollGesture.FirstRow;

    /// <summary>Raised when the person gave the rows another height (the Studio saves it).</summary>
    public static event Action<double>? RowHeightChosen;

    /// <summary>Gets or sets whether the lanes under the roll (where the clip sits in the arrangement, the sound) are open in a new view; the Studio sets the saved choice.</summary>
    public static bool LanesOpenDefault { get; set; }

    /// <summary>Raised when the person opened or closed the lanes (the Studio saves it).</summary>
    public static event Action<bool>? LanesChosen;

    /// <summary>Makes the choice to open or close the lanes the choice of the person.</summary>
    /// <param name="open">Whether they are open.</param>
    public static void ChooseLanes(bool open)
    {
        LanesOpenDefault = open;
        LanesChosen?.Invoke(open);
    }

    /// <summary>Raised with a short line about what the mouse is doing or would do, and null when there is none.</summary>
    public event Action<string?>? StatusLine;

    /// <summary>Raised after the roll was drawn (the overview bar follows).</summary>
    internal event Action? Rendered;

    /// <summary>Raised when a tool of the Tools menu wants a form: chop or strum. The host asks and calls the roll back.</summary>
    public event Action<string>? ToolFormWanted;

    /// <summary>Gets what the status line says now.</summary>
    public string? StatusText => statusText;

    /// <summary>Gets or sets the keys the roll takes as held (a test sets them); null: the keys that are down.</summary>
    internal ModifierKeys? ModifiersForTest { get; set; }

    private ModifierKeys Mods => ModifiersForTest ?? Keyboard.Modifiers;

    /// <summary>Gets the tool in use.</summary>
    public RollTool Tool => tool;

    /// <summary>Takes a tool for this roll.</summary>
    /// <param name="chosen">The tool.</param>
    public void UseTool(RollTool chosen)
    {
        if (tool == chosen) return;
        if (mode != Mode.None) CancelGesture();
        tool = chosen;
        ShowSpot(null);
        Say(null);
        InvalidateVisual();
    }

    /// <summary>Gets or sets the height of a row in pixels (8 to 40). The rows around the middle of the grid stay where they are.</summary>
    public double RowHeightPixels
    {
        get => rowHeight;
        set => SetRowHeight(value, GridTop + (GridHeight / 2));
    }

    /// <summary>Gives the rows another height; the pitch under a y stays under it.</summary>
    /// <param name="height">The height (held to 8 to 40).</param>
    /// <param name="anchorY">The y that stays on its pitch.</param>
    internal void SetRowHeight(double height, double anchorY)
    {
        double next = RollGesture.ClampRow(height);
        if (Math.Abs(next - rowHeight) < 1e-9) return;
        double anchor = Math.Clamp(anchorY - GridTop, 0, Math.Max(0, GridHeight));
        double rowsAbove = (scrollY + anchor) / rowHeight;
        rowHeight = next;
        scrollY = RollGesture.ScrollForRow(rowsAbove, anchor, next);
        ClampScroll();
        InvalidateVisual();
    }

    private void RowHeightKept() => RowHeightChosen?.Invoke(rowHeight);

    /// <summary>Takes a row height somebody else chose (another roll), keeping the middle of the grid.</summary>
    /// <param name="height">The height.</param>
    internal void FollowRowHeight(double height) => SetRowHeight(height, GridTop + (GridHeight / 2));

    // ---------- the view: zoom and scroll ----------

    /// <summary>The first beat that is seen (at the left edge of the grid).</summary>
    internal double ViewFirstBeat => Math.Max(0, BeatAt(GridLeft));

    /// <summary>How many beats the grid shows.</summary>
    internal double ViewBeats => GridWidth > 0 ? GridWidth / pixelsPerBeat : 0;

    /// <summary>The beats of the clip, or up to the end of a note that reaches beyond it: what the overview bar shows.</summary>
    internal double OverviewBeats => notes.Count == 0 ? LengthBeats : Math.Max(LengthBeats, notes.Max(n => n.Start + n.Length));

    /// <summary>Shows a stretch of the clip: its first beat and how many beats fit the grid.</summary>
    /// <param name="first">The first beat.</param>
    /// <param name="beats">The beats.</param>
    internal void SetView(double first, double beats)
    {
        if (GridWidth <= 0) return;
        pixelsPerBeat = RollGesture.BeatPixelsFor(beats, GridWidth);
        scrollX = Math.Max(0, first) * pixelsPerBeat;
        RefreshSnap();
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Scrolls the grid so that a beat is at its left edge.</summary>
    /// <param name="first">The beat.</param>
    internal void ScrollToBeat(double first)
    {
        scrollX = Math.Max(0, first) * pixelsPerBeat;
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Zooms the time by a factor around an x of the roll.</summary>
    /// <param name="factor">More than 1 zooms in.</param>
    /// <param name="anchorX">The x that stays on its beat; null for the middle of the grid.</param>
    internal void ZoomTime(double factor, double? anchorX = null)
    {
        double x = Math.Max(anchorX ?? (GridLeft + (GridWidth / 2)), GridLeft);
        double beat = BeatAt(x);
        pixelsPerBeat = RollGesture.ClampBeat(pixelsPerBeat * factor);
        scrollX = (beat * pixelsPerBeat) - (x - GridLeft);
        RefreshSnap();
        ClampScroll();
        InvalidateVisual();
    }

    /// <summary>Shows the whole clip in time and the rows at the height the person chose.</summary>
    internal void ZoomWhole()
    {
        if (GridWidth > 0) pixelsPerBeat = RollGesture.BeatPixelsFor(LengthBeats, GridWidth);
        rowHeight = RollGesture.ClampRow(RowHeightDefault);
        RefreshSnap();
        ScrollToNotes();
        ClampScroll();
        InvalidateVisual();
    }

    private (double PixelsPerBeat, double RowHeight, double X, double Y)? zoomedView, wholeView;   // for the right click of the Zoom tool

    /// <summary>Shows the whole clip, and at the next call the view of before when nothing moved in between.</summary>
    internal void ZoomWholeOrBack()
    {
        if (zoomedView is { } before && wholeView == ViewNow())
        {
            (pixelsPerBeat, rowHeight, scrollX, scrollY) = before;
            (zoomedView, wholeView) = (null, null);
            RefreshSnap();
            ClampScroll();
            InvalidateVisual();
            return;
        }

        (double PixelsPerBeat, double RowHeight, double X, double Y) from = ViewNow();
        ZoomWhole();
        (zoomedView, wholeView) = (from == ViewNow() ? null : from, ViewNow());
    }

    private (double PixelsPerBeat, double RowHeight, double X, double Y) ViewNow() => (pixelsPerBeat, rowHeight, scrollX, scrollY);

    /// <summary>Shows a number of bars across the grid (Shift+1 to Shift+4).</summary>
    /// <param name="number">1 the whole clip, 2 one bar, 3 four bars, 4 eight bars.</param>
    /// <returns>True when the number was one of them.</returns>
    internal bool ShowBars(int number)
    {
        if (RollGesture.PresetBeats(number, LengthBeats, grid.First) is not { } beats) return false;
        double first = number == 1 ? 0 : ViewFirstBeat;
        SetView(first, beats);
        return true;
    }

    /// <summary>Zooms to the selected notes, in time and in pitch (Shift+5).</summary>
    /// <returns>True when notes are selected.</returns>
    internal bool ZoomToSelection()
    {
        List<EditNote> chosen = [.. notes.Where(n => n.Selected)];
        if (chosen.Count == 0 || GridWidth <= 0) return false;
        double from = chosen.Min(n => n.Start), to = chosen.Max(n => n.Start + n.Length);
        int low = chosen.Min(n => n.Pitch), high = chosen.Max(n => n.Pitch);
        double margin = Math.Max(0.25, (to - from) * 0.05);
        SetView(Math.Max(0, from - margin), (to - from) + (2 * margin));
        rowHeight = RollGesture.RowForRows((high - low) + 3, GridHeight);
        scrollY = Math.Max(0, (127 - high - 1) * rowHeight);
        ClampScroll();
        InvalidateVisual();
        return true;
    }

    private void ZoomToBox(Rect box)
    {
        Rect area = Rect.Intersect(box, new Rect(GridLeft, GridTop, GridWidth, GridHeight));
        if (area.IsEmpty || (area.Width < DragSlop && area.Height < DragSlop)) return;
        double first = BeatAt(area.Left), beats = Math.Max(1.0 / 64, area.Width / pixelsPerBeat);
        double rowsAbove = (scrollY + area.Top - GridTop) / rowHeight, rows = area.Height / rowHeight;
        if (area.Width >= DragSlop) SetView(first, beats);
        if (area.Height >= DragSlop)
        {
            rowHeight = RollGesture.RowForRows(rows, GridHeight);
            scrollY = rowsAbove * rowHeight;
        }

        ClampScroll();
        InvalidateVisual();
    }

    // ---------- the line of the status bar ----------

    private void Say(string? text)
    {
        if (text == statusText) return;
        statusText = text;
        StatusLine?.Invoke(text);
    }

    private string SnapText => IsFree ? "free" : RollSnap.Of(snapId).Value;

    private void SayPlace(Point at) => Say(RollGesture.Place(PitchAt(at.Y), Math.Max(0, IsFree ? BeatAt(at.X) : grid.Down(BeatAt(at.X), gridBeats)), grid, SnapText));

    // ---------- sound of a key ----------

    private void Sound(int pitch)
    {
        soundingKey = pitch;
        soundTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        soundTimer.Stop();
        soundTimer.Tick -= SoundEnded;
        soundTimer.Tick += SoundEnded;
        soundTimer.Start();
        InvalidateVisual();
    }

    private void SoundEnded(object? sender, EventArgs e)
    {
        soundTimer?.Stop();
        soundingKey = null;
        InvalidateVisual();
    }

    // ---------- cursors ----------

    /// <summary>Gives the cursor a place of the roll has: one per tool, one per edge of a note.</summary>
    /// <param name="at">The place.</param>
    /// <returns>The cursor, or null for the arrow.</returns>
    internal Cursor? CursorAt(Point at)
    {
        if (at.X < GridLeft && at.Y >= GridTop) return Cursors.Hand;
        if (at.Y < GridTop) return tool == RollTool.Play ? Cursors.Hand : null;
        if (at.X < GridLeft || at.Y >= GridBottom - 3) return null;
        EditNote? under = HitNote(at);
        if (under is not null && !ReadOnly && tool is RollTool.Draw or RollTool.Select or RollTool.Paint)
        {
            Rect r = NoteRect(under);
            if (RollGesture.EdgeAt(at.X, r.Left, r.Right) != NoteEdge.None) return Cursors.SizeWE;
            if (FullGestures && (Mods & ModifierKeys.Shift) != 0) return Cursors.Cross;
            return Cursors.SizeAll;
        }

        return tool switch
        {
            RollTool.Draw => Cursors.Pen,
            RollTool.Paint => Cursors.Cross,
            RollTool.Delete => Cursors.No,
            RollTool.Slice => Cursors.IBeam,
            RollTool.Zoom => Cursors.ScrollAll,
            RollTool.Play => Cursors.Hand,
            _ => null,
        };
    }

    // ---------- a press that a tool takes ----------

    // the press of the left button on the grid, after the chord stamp, the ghosts and Alt+click; true when a tool took it
    private bool ToolPress(Point at, bool ctrl, bool shift)
    {
        pressCtrl = ctrl;
        pendingDraw = !ctrl && tool == RollTool.Draw;
        if (ctrl) return false;
        switch (tool)
        {
            case RollTool.Zoom:
                downAt = mouseAt = at;
                mode = Mode.ZoomBox;
                CaptureMouse();
                return true;
            case RollTool.Play:
                BeginScrub(at);
                return true;
        }

        if (tool is RollTool.Paint or RollTool.Delete or RollTool.Slice && ReadOnly)
        {
            AskToEdit();
            return true;
        }

        switch (tool)
        {
            case RollTool.Delete:
                BeginWipe(at, MouseButton.Left);
                return true;
            case RollTool.Slice:
                downAt = mouseAt = at;
                mode = Mode.Slice;
                CaptureMouse();
                return true;
            case RollTool.Paint:
                return BeginPaint(at);
            case RollTool.Draw when FullGestures && !WebControls && !ReadOnly && StampAt is null && HitNote(at) is null:
                return DrawPress(at, shift);
            default:
                return false;
        }
    }

    // Draw with the full gestures: the press places the note at once; a drag then moves it, Shift and a drag sets its length
    private bool DrawPress(Point at, bool shift)
    {
        if (SpotAt(at) is not { } spot) return false;
        foreach (EditNote n in notes) n.Selected = false;
        double length = shift ? Math.Min(gridBeats, spot.Length) : spot.Length;
        EditNote added = new(spot.Start, length, spot.Pitch, lastVelocity) { Selected = true };
        notes.Add(added);
        drawn = drawnNew = grabbed = added;
        origin = new Dictionary<EditNote, (double Start, double Length, int Pitch)> { [added] = (added.Start, added.Length, added.Pitch) };
        pastEnd = spot.Cut;
        lastPreviewPitch = spot.Pitch;
        Preview(spot.Pitch);
        mode = shift ? Mode.Resize : Mode.Move;
        CaptureMouse();
        InvalidateVisual();
        return true;
    }

    // ---------- paint ----------

    private bool BeginPaint(Point at)
    {
        if (SpotAt(at) is not { } spot) return false;
        foreach (EditNote n in notes) n.Selected = false;
        paintNext = spot.Start;
        paintLength = spot.Length;
        paintPitch = spot.Pitch;
        painted.Clear();
        downAt = mouseAt = at;
        mode = Mode.Paint;
        CaptureMouse();
        PaintTo(at);
        return true;
    }

    private void PaintTo(Point at)
    {
        paintPitch = DrawnPitch(at.Y);
        (List<double> starts, double next) = RollGesture.PaintStarts(
            paintNext,
            BeatAt(at.X),
            paintLength,
            ClipEnd,
            start => !notes.Any(n => n.Pitch == paintPitch && n.Start < start + paintLength - 1e-6 && n.Start + n.Length > start + 1e-6));
        paintNext = next;
        foreach (double start in starts)
        {
            (double s, double l) = RollTies.Settle(start, paintLength);
            EditNote added = new(s, l, paintPitch, lastVelocity) { Selected = true };
            notes.Add(added);
            painted.Add(added);
        }

        if (starts.Count > 0) Preview(paintPitch);
        SayPlace(at);
    }

    // ---------- the wipe (right button in every tool, left button with Delete) ----------

    private void BeginWipe(Point at, MouseButton button)
    {
        beforeErase = [.. notes];
        downAt = mouseAt = eraseAt = at;
        eraseButton = button;
        mode = Mode.Erase;
        ShowSpot(null);
        Cursor = Cursors.None;   // a small eraser is drawn at the mouse
        CaptureMouse();
        EraseTo(at);
        InvalidateVisual();
    }

    // ---------- slice ----------

    private bool SliceAlong(Point from, Point to)
    {
        bool click = Math.Abs(to.X - from.X) < DragSlop && Math.Abs(to.Y - from.Y) < DragSlop;
        bool changed = false;
        if (click)
        {
            if (HitNote(from) is { } one) changed |= SplitNote(one, CutBeat(from.X));
            return changed;
        }

        foreach (EditNote n in notes.ToList())
        {
            if (RollGesture.CutX(from, to, NoteRect(n)) is { } x) changed |= SplitNote(n, CutBeat(x));
        }

        return changed;
    }

    private double CutBeat(double x) => Math.Round(IsFree ? BeatAt(x) : grid.Snap(BeatAt(x), gridBeats), 6);

    // ---------- play: drag over the grid or the ruler ----------

    private void BeginScrub(Point at)
    {
        downAt = mouseAt = at;
        scrubLast = Math.Max(0, BeatAt(at.X));
        mode = Mode.Scrub;
        CaptureMouse();
        foreach (int pitch in RollGesture.Passed([.. notes.Select(n => (n.Start, n.Length, n.Pitch))], scrubLast, scrubLast, true)) Preview(pitch);
        SayPlace(at);
    }

    private void ScrubTo(Point at)
    {
        double beat = Math.Max(0, BeatAt(at.X));
        foreach (int pitch in RollGesture.Passed([.. notes.Select(n => (n.Start, n.Length, n.Pitch))], scrubLast, beat, false)) Preview(pitch);
        scrubLast = beat;
        SayPlace(at);
    }

    // ---------- what Drag does for the new modes ----------

    private bool DragTool(Point at)
    {
        switch (mode)
        {
            case Mode.ResizeLeft:
                ResizeLeftTo(at);
                SayLength();
                return true;
            case Mode.Paint:
                PaintTo(at);
                return true;
            case Mode.Scrub:
                ScrubTo(at);
                return true;
            case Mode.Slice:
                Say("Slice the notes the line crosses");
                return true;
            case Mode.ZoomBox:
                Say("Zoom to the box");
                return true;
            case Mode.RowZoom:
                SetRowHeight(rowZoomFrom * Math.Pow(1.01, downAt.Y - at.Y), downAt.Y);
                Say($"Row height {rowHeight:0} px");
                return true;
            default:
                return false;
        }
    }

    private void SayLength()
    {
        if (grabbed is { } note) Say(RollGesture.LengthLine(note.Start, note.Length, grid));
    }

    // the left edge of the note goes with the mouse, the end stays
    private void ResizeLeftTo(Point at)
    {
        if (grabbed is null || !origin.TryGetValue(grabbed, out var g)) return;
        double rawStart = g.Start + ((at.X - downAt.X) / pixelsPerBeat);
        double start = IsFree ? rawStart : grid.Snap(rawStart, gridBeats);
        double delta = Math.Abs(at.X - downAt.X) < DragSlop ? 0 : start - g.Start;
        foreach ((EditNote n, var o) in origin)
        {
            double end = o.Start + o.Length;
            double smallest = Math.Max(IsFree ? 0.01 : gridBeats, 1e-6);
            double from = Math.Clamp(o.Start + delta, 0, Math.Max(0, end - Math.Min(smallest, o.Length)));
            if (delta == 0) (n.Start, n.Length) = (o.Start, o.Length);
            else (n.Start, n.Length) = RollTies.Settle(from, end - from);
        }
    }

    // ---------- the end of the new modes ----------

    private bool FinishTool(Mode ended, Point? at)
    {
        if (ended is Mode.Move or Mode.Resize && drawnNew is { } fresh)
        {
            lastLength = fresh.Length;
            RaiseChanged();
            return true;
        }

        switch (ended)
        {
            case Mode.Paint:
                if (painted.Count > 0) RaiseChanged();
                painted.Clear();
                return true;
            case Mode.Slice:
                if (at is { } to && SliceAlong(downAt, to)) RaiseChanged();
                return true;
            case Mode.ZoomBox:
                if (at is { } corner) ZoomToBox(new Rect(downAt, corner));
                return true;
            case Mode.Scrub:
                if (at is not null) SeekRequested?.Invoke(grid.BarsAt(Math.Max(0, IsFree ? scrubLast : grid.Snap(scrubLast, gridBeats))));
                return true;
            case Mode.RowZoom:
                RowHeightKept();
                return true;
            case Mode.ResizeLeft:
                if (origin.Any(o => o.Key.Start != o.Value.Start || o.Key.Length != o.Value.Length))
                {
                    if (grabbed is not null) lastLength = grabbed.Length;
                    RaiseChanged();
                }

                return true;
            default:
                return false;
        }
    }

    // Esc and a lost capture: what the new modes did goes back
    private void CancelTool(Mode cancelled)
    {
        if (drawnNew is { } fresh) notes.Remove(fresh);
        foreach (EditNote n in painted) notes.Remove(n);
        painted.Clear();
        if (cancelled == Mode.RowZoom) SetRowHeight(rowZoomFrom, downAt.Y);
        drawnNew = null;
        rulerSelects = false;
        Say(null);
    }

    // ---------- the keys of the tools ----------

    private bool RunToolCommand(string id)
    {
        foreach (RollToolInfo info in RollGesture.Tools)
        {
            if (info.Command != id) continue;
            UseTool(info.Tool);
            ChooseTool(info.Tool);
            return true;
        }

        return false;
    }

    private bool MoveSelectedPitch(List<EditNote> chosen, int step)
    {
        if (chosen.Count == 0) return false;
        if (chosen.All(n => n.Pitch + step is >= 0 and <= 127))
        {
            foreach (EditNote n in chosen) n.Pitch += step;
            if (chosen.Count == 1) Preview(chosen[0].Pitch);
            RaiseChanged();
        }

        return true;
    }

    private bool RunViewCommand(string id, List<EditNote> chosen)
    {
        switch (id)
        {
            case "roll-octave-up": return MoveSelectedPitch(chosen, 12);
            case "roll-octave-down": return MoveSelectedPitch(chosen, -12);
            case "roll-lane-up": return chosen.Count > 0 && NudgeLane(1);
            case "roll-lane-down": return chosen.Count > 0 && NudgeLane(-1);
            case "roll-lane-up-10": return chosen.Count > 0 && NudgeLane(10);
            case "roll-lane-down-10": return chosen.Count > 0 && NudgeLane(-10);
            case "roll-zoom-in": ZoomTime(1.25); return true;
            case "roll-zoom-out": ZoomTime(1 / 1.25); return true;
            case "roll-view-clip": return ShowBars(1);
            case "roll-view-1": return ShowBars(2);
            case "roll-view-4": return ShowBars(3);
            case "roll-view-8": return ShowBars(4);
            case "roll-view-selection": return ZoomToSelection();
            case "roll-legato": return ApplyLegato();
            case "roll-glue": return ApplyGlue();
            case "roll-flam": return ApplyFlam();
            case "roll-slide": return ApplySlide();
            case "roll-chop" or "roll-strum":
                if (notes.Count == 0) return false;
                ToolFormWanted?.Invoke(id["roll-".Length..]);
                return true;
            default: return RunToolCommand(id);
        }
    }

    // ---------- the note tools: legato, glue, chop, strum ----------

    private List<RollPick> Picks() => [.. notes.Select(n => new RollPick(Item(n), n.Selected))];

    /// <summary>Makes each note reach the next one (the selection, or all notes).</summary>
    /// <returns>True when a note changed.</returns>
    public bool ApplyLegato() => ApplyPicks(RollTools.Legato(Picks(), ClipEnd));

    /// <summary>Puts a soft note just before each note (the selection, or all notes).</summary>
    /// <returns>True when a note was added.</returns>
    public bool ApplyFlam() => ApplyPicks(RollTools.Flam(Picks()));

    /// <summary>Gets or sets what tells the type of the instrument that plays the notes (null: not known). Not every one bends with a slide.</summary>
    internal Func<string?>? PlayedBy { get; set; }

    /// <summary>Makes slides of the selected notes, or strikes them again.</summary>
    /// <returns>True when a note changed.</returns>
    public bool ApplySlide()
    {
        if (!notes.Any(n => n.Selected))
        {
            Say("No notes selected for a slide");
            return false;
        }

        if (!ApplyPicks(RollTools.Slide(Picks()))) return false;
        int slides = notes.Count(n => n.Selected && RollTools.IsSlide(n.Marks)), silent = RollTools.SilentSlides(notes.Select(Item));
        string says = slides == 0 ? "No slide" : slides == 1 ? "1 slide" : $"{slides} slides";
        if (slides > 0 && PlayedBy?.Invoke() is { } type && !RollTools.Slides(type)) says += $", but a {type} block has no slides";
        else if (slides > 0 && silent > 0) says += $", {silent} without a note that sounds when it starts";
        Say(says);
        return true;
    }

    /// <summary>Puts notes on the tones of a scale (the selection, or all notes).</summary>
    /// <param name="to">The scale.</param>
    /// <returns>True when a note changed.</returns>
    public bool ApplyScale(RollScale to) => ApplyPicks(RollTools.InScale(Picks(), to));

    /// <summary>Joins notes of one pitch that touch (the selection, or all notes).</summary>
    /// <returns>True when a note changed.</returns>
    public bool ApplyGlue() => ApplyPicks(RollTools.Glue(Picks()));

    /// <summary>Cuts notes into equal pieces (the selection, or all notes).</summary>
    /// <param name="options">How.</param>
    /// <returns>True when a note changed.</returns>
    public bool ApplyChop(ChopOptions options) => ApplyPicks(RollTools.Chop(Picks(), options));

    /// <summary>Staggers the starts of chords (the selection, or all notes).</summary>
    /// <param name="options">How.</param>
    /// <returns>True when a note changed.</returns>
    public bool ApplyStrum(StrumOptions options) => ApplyPicks(RollTools.Strum(Picks(), options));

    // writes what a note tool made back as one change; a note that has a source keeps its own entry for the first piece, so what was not touched is written as it was read
    private bool ApplyPicks(IReadOnlyList<RollPick> result)
    {
        List<EditNote> before = [.. notes];
        List<(double Start, double Length, int Pitch, int Velocity, string Marks, bool Selected)> snapshot =
            [.. before.Select(n => (n.Start, n.Length, n.Pitch, n.Velocity, n.Marks, n.Selected))];
        HashSet<int> used = [];
        List<EditNote> after = [];
        foreach (RollPick pick in result)
        {
            RollItem item = pick.Note;
            EditNote note = pick.Source >= 0 && pick.Source < before.Count && used.Add(pick.Source)
                ? before[pick.Source]
                : new EditNote(item.Start, item.Length, item.Pitch, item.Velocity) { Voice = item.Voice };
            (note.Start, note.Length, note.Pitch, note.Velocity, note.Marks, note.Selected) = (item.Start, item.Length, item.Pitch, item.Velocity, item.Marks, pick.Selected);
            after.Add(note);
        }

        bool same = after.Count == before.Count
            && after.Select((n, i) => ReferenceEquals(n, before[i]) && (n.Start, n.Length, n.Pitch, n.Velocity, n.Marks, n.Selected) == snapshot[i]).All(x => x);
        if (same) return false;
        notes.Clear();
        notes.AddRange(after);
        RaiseChanged();
        return true;
    }

    // ---------- the note window ----------

    /// <summary>Gets or sets what asks the values of the note window (a test gives the answer); null asks with a form.</summary>
    internal Func<string, IReadOnlyList<ToolField>, Dictionary<string, string>?>? FormAsk { get; set; }

    /// <summary>Opens the note window for a note: its pitch, start, length, velocity and marks. It works on the whole selection when the note is in it. One change; Cancel changes nothing.</summary>
    /// <param name="note">The note.</param>
    /// <returns>True when a note changed.</returns>
    internal bool OpenNoteWindow(EditNote note)
    {
        if (ReadOnly)
        {
            AskToEdit();
            return false;
        }

        List<EditNote> targets = note.Selected ? [.. notes.Where(n => n.Selected)] : [note];
        RollItem before = Item(note);
        IReadOnlyList<ToolField> fields = RollNoteForm.Fields(before, grid);
        Dictionary<string, string>? values = FormAsk is { } ask ? ask("Note", fields) : ToolForm.Ask(Window.GetWindow(this), "Note", targets.Count > 1 ? $"The changes go to {targets.Count} notes." : null, "Apply", fields);
        if (values is null) return false;
        RollItem after = RollNoteForm.Read(before, values, grid);
        bool changed = false;
        foreach (EditNote n in targets)
        {
            RollItem was = Item(n), now = RollNoteForm.Carry(was, before, after, grid);
            if (now == was) continue;
            (n.Start, n.Length, n.Pitch, n.Velocity, n.Marks) = (now.Start, now.Length, now.Pitch, now.Velocity, now.Marks);
            changed = true;
        }

        if (changed) RaiseChanged();
        return changed;
    }

    // ---------- the ruler ----------

    // Ctrl and a drag on the ruler: the notes that sound in that time are the selection
    private void SelectInTime(double a, double b)
    {
        double from = Math.Min(a, b), to = Math.Max(a, b);
        foreach (EditNote n in notes) n.Selected = n.Start < to - 1e-9 && n.Start + n.Length > from + 1e-9;
    }

    /// <summary>Gets the box of a note on the screen (the tests aim at it).</summary>
    /// <param name="index">The note.</param>
    /// <returns>Its box.</returns>
    internal Rect NoteBox(int index) => NoteRect(notes[index]);

    /// <summary>Gets the place of a key of the roll column, for the tests.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The place of the middle of the key.</returns>
    internal Point KeySpot(int pitch) => new(KeysWidth / 4, YOf(pitch) + (RowHeight / 2));

    // ---------- names on the keys and in the notes ----------

    private static readonly Dictionary<(string Text, bool Bold, int Size, int Ink, int Dpi), FormattedText> NameCache = [];

    private static FormattedText Cached(string text, bool bold, int size, Brush ink, int inkId, double dpi)
    {
        (string, bool, int, int, int) key = (text, bold, size, inkId, (int)(dpi * 100));
        if (NameCache.TryGetValue(key, out FormattedText? made)) return made;
        if (NameCache.Count > 600) NameCache.Clear();
        return NameCache[key] = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? BoldFace : Face, size, ink, dpi);
    }

    // the name of a white key: every one while the rows are high enough, C always and in bold
    private FormattedText KeyLabel(int pitch, bool isC, bool lit, double dpi)
    {
        int size = (int)Math.Clamp(Math.Floor(RowHeight - 3), 7, 11);
        Brush ink = lit ? Brushes.White : StudioMaterials.On ? StudioMaterials.DarkInkBrush : isC ? RulerText : LabelBrush;
        return Cached(PitchNames.Shown(pitch), isC, size, ink, lit ? 3 : StudioMaterials.On ? 2 : isC ? 1 : 0, dpi);
    }

    // the name of the note inside it, when it fits
    private static double SlideSign(Rect r) => Math.Min(Math.Max(4, r.Height - 4), Math.Max(3, r.Width - 3));

    // a slide has a ramp at its start
    private static void DrawSlide(DrawingContext dc, Rect r)
    {
        double size = SlideSign(r), bottom = r.Bottom - 2;
        StreamGeometry ramp = new();
        using (StreamGeometryContext at = ramp.Open())
        {
            at.BeginFigure(new Point(r.Left + 2, bottom), isFilled: true, isClosed: true);
            at.LineTo(new Point(r.Left + 2 + size, bottom), isStroked: false, isSmoothJoin: false);
            at.LineTo(new Point(r.Left + 2 + size, Math.Max(r.Top + 2, bottom - size)), isStroked: false, isSmoothJoin: false);
        }

        ramp.Freeze();
        dc.DrawGeometry(StudioMaterials.On ? StudioMaterials.DarkInkBrush : Brushes.White, null, ramp);
    }

    private void DrawNoteName(DrawingContext dc, EditNote n, Rect r, double dpi)
    {
        if (r.Height < 11 || r.Width < 26) return;
        int size = (int)Math.Clamp(Math.Floor(r.Height - 4), 7, 11);
        FormattedText name = Cached(PitchNames.Shown(n.Pitch), false, size, StudioMaterials.On ? StudioMaterials.DarkInkBrush : Brushes.White, StudioMaterials.On ? 2 : 4, dpi);
        double left = r.Left + (RollTools.IsSlide(n.Marks) ? SlideSign(r) + 2 : 0);
        if (left + name.Width + 6 > r.Right) return;
        dc.DrawText(name, new Point(left + 3, r.Top + ((r.Height - name.Height) / 2)));
    }
}
