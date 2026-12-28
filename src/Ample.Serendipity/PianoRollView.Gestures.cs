using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The gestures of the roll that wipe, copy and draw (issues 41, 42, 43), the snap (11), and what the roll asks its host: a person who wants to edit notes that are
/// made by something else (44), and a note that meets the end of the clip (10).
/// </summary>
public sealed partial class PianoRollView
{
    private static readonly Brush SpotFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x28, 0x37, 0x94, 0xFF)));
    private static readonly Pen SpotPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Argb(0xA0, 0x37, 0x94, 0xFF)), 1));
    private static readonly Brush TagBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush EraserFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x9A, 0xB8)));
    private static readonly Pen EraserPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x40, 0x20, 0x2A)), 1));

    private readonly List<EditNote> copied = [];        // the copies of this drag
    private readonly List<EditNote> copySources = [];   // what they were copied from
    private List<EditNote>? beforeErase;                // every note as it was when the wipe began
    private Point eraseAt;
    private double? lastLength;                         // the length of the note that was touched last; null: one grid step
    private bool copyOnDrag;
    private bool pastEnd;
    private Point? readOnlyPress;
    private EditNote? drawn;                            // the note the last click drew
    private Spot? hoverSpot;
    private string snapId = RollSnap.Step;
    private bool snapNeverChosen = true;                // then GridBeats holds: a sixteenth, or what the host set

    // the note a click would draw
    private readonly record struct Spot(double Start, double Length, int Pitch, bool Cut);

    /// <summary>Raised when somebody tries to edit a read-only roll (a click on the grid, the right button, a drag of a note, a key): the host offers the way to notes.</summary>
    public event Action? EditWanted;

    /// <summary>Raised when a note was held by the end of the clip: the host offers to make the clip longer.</summary>
    public event Action? ClipEndReached;

    /// <summary>Gets or sets the snap a new roll begins with: the choice of the person (the Studio sets the saved one).</summary>
    public static string SnapDefault { get; set; } = RollSnap.Step;

    /// <summary>Raised when the person chose another snap (the Studio saves it).</summary>
    public static event Action<string>? SnapChosen;

    /// <summary>Makes a snap the choice of the person; the rolls take it with <see cref="UseSnap"/>.</summary>
    /// <param name="id">A name of <see cref="RollSnap"/>.</param>
    public static void ChooseSnap(string? id)
    {
        string known = RollSnap.Of(id).Id;
        if (known == SnapDefault) return;
        SnapDefault = known;
        SnapChosen?.Invoke(known);
    }

    /// <summary>Gets the name of the snap (<see cref="RollSnap"/>).</summary>
    public string SnapId => snapId;

    /// <summary>Gets the length a click draws a note with, in beats: that of the note that was touched last, first one grid step.</summary>
    public double NextLength => FullGestures && lastLength is { } last ? last : gridBeats;

    /// <summary>
    /// Gets or sets whether the roll has the gestures of the behaviour <c>roll.gestures</c> = <c>full</c>: a click draws a note as long as the last one that was touched, Shift
    /// and a drag copies, the right button wipes what it passes. Without it a click draws one grid step, Shift changes nothing and a right click takes one note.
    /// </summary>
    public bool FullGestures { get; set; }

    /// <summary>Gets a value indicating whether a button is down on the roll: a new text would end the drag.</summary>
    internal bool InGesture => mode != Mode.None;

    /// <summary>Gets where the clip ends, in beats.</summary>
    public double ClipEnd => grid.Start(bars + 1);

    private bool IsFree => snapId == RollSnap.None || (Mods & ModifierKeys.Alt) != 0;

    /// <summary>Chooses the snap by its name. It works in a read-only roll too: it changes nothing in the song.</summary>
    /// <param name="id">A name of <see cref="RollSnap"/>; an unknown one is the sixteenth.</param>
    public void UseSnap(string? id)
    {
        if (RollSnap.Of(id).Id == snapId) return;
        snapId = RollSnap.Of(id).Id;
        snapNeverChosen = false;
        RefreshSnap();
        ShowSpot(null);
        InvalidateVisual();
    }

    // the step of "Line" follows the zoom and that of "Bar" the meter; a step that was set as a number (GridBeats) stays while the snap is the first one
    private void RefreshSnap()
    {
        if (snapNeverChosen) return;
        GridBeats = RollSnap.Beats(snapId, grid.First, pixelsPerBeat);
    }

    private void AskToEdit() => EditWanted?.Invoke();

    // ---------- wiping with the right button ----------

    /// <summary>Presses the right button on the grid (the mouse handler and the tests do this).</summary>
    /// <param name="at">The place.</param>
    internal void StartErase(Point at)
    {
        if (ReadOnly)
        {
            AskToEdit();   // nothing goes, not even for a moment
            return;
        }

        if (!FullGestures)
        {
            if (HitNote(at) is { } doomed && notes.Remove(doomed)) RaiseChanged();
            return;
        }

        BeginWipe(at, MouseButton.Right);
    }

    /// <summary>The middle of the row of a pitch at a beat (for the tests, which press and drag there).</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The place.</returns>
    internal Point GridSpot(double beat, int pitch) => new(XOf(beat), YOf(pitch) + (RowHeight / 2));

    // every note the mouse passed since the last move goes, also when it moved fast
    private void EraseTo(Point at)
    {
        Point from = eraseAt;
        eraseAt = at;
        Rect area = new(GridLeft, GridTop, GridWidth, GridHeight);
        notes.RemoveAll(n =>
        {
            Rect r = Rect.Intersect(NoteRect(n), area);
            return !r.IsEmpty && Crosses(from, at, r);
        });
    }

    // one change for the whole wipe, also when the mouse was taken away
    private void FinishErase()
    {
        if (beforeErase is { } before && before.Count != notes.Count) RaiseChanged();
    }

    /// <summary>Whether the line between two points touches a rectangle (one point: whether it lies in it).</summary>
    /// <param name="a">One end.</param>
    /// <param name="b">The other end.</param>
    /// <param name="r">The rectangle.</param>
    /// <returns>True when it does.</returns>
    internal static bool Crosses(Point a, Point b, Rect r)
    {
        double from = 0, to = 1;
        return Within(a.X, b.X - a.X, r.Left, r.Right, ref from, ref to) && Within(a.Y, b.Y - a.Y, r.Top, r.Bottom, ref from, ref to);
    }

    // the part of a line that lies between two values of one direction
    private static bool Within(double start, double way, double low, double high, ref double from, ref double to)
    {
        if (way == 0) return start >= low && start <= high;
        double enter = (low - start) / way, leave = (high - start) / way;
        if (enter > leave) (enter, leave) = (leave, enter);
        from = Math.Max(from, enter);
        to = Math.Min(to, leave);
        return from <= to;
    }

    // ---------- copying with Shift and a drag ----------

    // the first real move of a Shift drag: the originals stay and copies of them are dragged on
    private void StartCopies()
    {
        List<(EditNote Source, (double Start, double Length, int Pitch) From)> chosen = [.. origin.Select(o => (o.Key, o.Value))];
        EditNote? held = grabbed;
        origin = [];
        foreach ((EditNote source, (double Start, double Length, int Pitch) from) in chosen)
        {
            EditNote copy = source.Copy();
            copy.Selected = true;
            source.Selected = false;
            notes.Add(copy);
            copied.Add(copy);
            copySources.Add(source);
            origin[copy] = from;
            if (ReferenceEquals(source, held)) grabbed = copy;
        }
    }

    // copies that were let go on their own notes go again: no note is written twice
    private bool DropCopies()
    {
        if (copied.Count == 0 || origin.Any(o => o.Key.Start != o.Value.Start || o.Key.Pitch != o.Value.Pitch)) return false;
        RemoveCopies();
        return true;
    }

    private void RemoveCopies()
    {
        foreach (EditNote copy in copied) notes.Remove(copy);
        foreach (EditNote source in copySources) source.Selected = true;
        copied.Clear();
        copySources.Clear();
    }

    // Esc: the clip is as it was before the gesture
    private void PutBack()
    {
        if (copied.Count > 0) RemoveCopies();
        if (beforeErase is not { } before) return;
        notes.Clear();
        notes.AddRange(before);
        beforeErase = null;
    }

    private void EndGesture(bool finished)
    {
        bool held = finished && pastEnd;
        pastEnd = copyOnDrag = false;
        beforeErase = null;
        copied.Clear();
        copySources.Clear();
        readOnlyPress = null;
        Cursor = null;
        if (held) ClipEndReached?.Invoke();
    }

    // ---------- the note a click draws ----------

    private Spot? SpotAt(Point at)
    {
        double raw = Math.Max(0, BeatAt(at.X)), begin = IsFree ? raw : Math.Max(0, grid.Down(raw, gridBeats));
        (double start, double length) = RollTies.Settle(begin, NextLength);
        bool cut = start >= ClipEnd - 1e-6;   // the spare bar behind the clip can be drawn in, and the roll says that the clip ends before it
        if (!cut && start + length > ClipEnd + 1e-6)
        {
            cut = true;
            length = Math.Round(ClipEnd - start, 6);
        }

        return length <= 1e-6 ? null : new Spot(start, length, DrawnPitch(at.Y), cut);
    }

    /// <summary>Gets or sets the scale whose tones are the only ones that are drawn, or null for every key.</summary>
    internal RollScale? DrawIn { get; set; }

    // the pitch of a new note
    private int DrawnPitch(double y) => DrawIn is { } tones ? tones.Nearest(PitchAt(y)) : PitchAt(y);

    // the outline of the note a click would draw, and the tip of what is under the mouse
    private void HoverAt(Point at)
    {
        bool inGrid = at.X >= GridLeft && at.Y >= GridTop && at.Y < GridBottom - 3;
        EditNote? own = inGrid ? HitNote(at) : null;
        bool draws = inGrid && own is null && !ReadOnly && StampAt is null && tool is RollTool.Draw or RollTool.Paint && (Mods & (ModifierKeys.Control | ModifierKeys.Shift)) == 0;
        ShowSpot(draws ? SpotAt(at) : null);
        if (Steps is not null) return;   // a pipeline has a tip of its own
        string? tip = own is not null ? (PitchNames.Style() == PitchNames.C5 ? PitchNames.Tip(own.Pitch) : null)
            : inGrid && GhostAt(at) is { } ghost ? $"{ghost.Clip} · {PitchNames.Tip(ghost.Pitch)}" : null;
        ShowWhyTip(tip);
    }

    private void ShowSpot(Spot? spot)
    {
        if (hoverSpot == spot) return;
        hoverSpot = spot;
        InvalidateVisual();
    }

    // the press on a note of a read-only roll plays it; dragged on, the person wants to move it
    private void WatchReadOnlyDrag(Point at, MouseButtonState left)
    {
        if (readOnlyPress is not { } from) return;
        if (left != MouseButtonState.Pressed)
        {
            readOnlyPress = null;
            return;
        }

        if (Math.Abs(at.X - from.X) < DragSlop && Math.Abs(at.Y - from.Y) < DragSlop) return;
        readOnlyPress = null;
        AskToEdit();
    }

    // over the notes, inside the grid: the spot of a click, the length beside a note that is resized, the eraser and the plus of a copy
    private void DrawGesture(DrawingContext dc, double dpi)
    {
        if (mode == Mode.None && hoverSpot is { } spot)
        {
            Rect r = new(XOf(spot.Start), YOf(spot.Pitch), Math.Max(3, (spot.Length * pixelsPerBeat) - 1), RowHeight - 1);
            dc.DrawRectangle(SpotFill, SpotPen, r);
        }

        if (mode == Mode.Resize && grabbed is { } note)
        {
            FormattedText length = Text(RollTies.LengthText(note.Start, note.Length, grid), 11, RulerText, dpi);
            Rect r = NoteRect(note);
            double x = Math.Clamp(r.Right + 8, GridLeft + 2, Math.Max(GridLeft + 2, ActualWidth - length.Width - 10));
            Rect tag = new(x, Math.Max(GridTop + 1, r.Top - 4), length.Width + 8, length.Height + 4);
            dc.DrawRectangle(TagBack, BarPen, tag);
            dc.DrawText(length, new Point(tag.Left + 4, tag.Top + 2));
        }

        if (mode == Mode.Slice) dc.DrawLine(SlicePen, downAt, mouseAt);
        if (mode == Mode.ZoomBox) dc.DrawRectangle(ZoomFill, ZoomPen, new Rect(downAt, mouseAt));
        if (mode == Mode.Scrub) dc.DrawLine(ScrubPen, new Point(mouseAt.X, GridTop), new Point(mouseAt.X, GridBottom));
        if (mode == Mode.Erase) dc.DrawRoundedRectangle(EraserFill, EraserPen, new Rect(mouseAt.X - 6, mouseAt.Y - 4, 12, 8), 2, 2);
        if (mode == Mode.Move && copied.Count > 0) dc.DrawText(Text("+", 14, RulerText, dpi), new Point(mouseAt.X + 10, mouseAt.Y - 18));
    }
}
