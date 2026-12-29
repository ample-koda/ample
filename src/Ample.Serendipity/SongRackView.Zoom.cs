using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The zoom of the channel rack, with the gestures of the Playlist: Ctrl and the wheel for the bars, Ctrl+Shift and the wheel for the rows. Every drawing of notes has the same
/// number of bars, so a bar is as wide in each row and the bar lines stand under each other.
/// </summary>
internal sealed partial class SongRackView
{
    /// <summary>The largest height of a row.</summary>
    internal const double MostRow = 60;

    /// <summary>The most bars the drawings of the notes have.</summary>
    internal const int MostBars = 64;

    private double restRows, restBars;   // the small steps of a touchpad that did not make a whole step yet

    /// <summary>Raised when the person chose another height or another number of bars.</summary>
    public static event Action? ZoomChosen;

    /// <summary>Gets or sets the height of a row that the person chose, for every song; null for the first one.</summary>
    public static double? RowHeightChoice { get; set; }

    /// <summary>Gets or sets the number of bars that the person chose, for every song; null for <see cref="StudioSizes.RackBars"/>.</summary>
    public static int? BarsChoice { get; set; }

    /// <summary>Gets the smallest height of a row, which is also the first one: the name and the knob are whole in it.</summary>
    internal static double LeastRow => StudioMaterials.On ? StudioSizes.RackRow : 28;

    /// <summary>Gets the height of a row.</summary>
    public static double RowHeight => RowHeightChoice is { } chosen && double.IsFinite(chosen) ? Math.Clamp(chosen, LeastRow, MostRow) : LeastRow;

    /// <summary>Gets how many bars every drawing of notes has.</summary>
    internal static int BarsShown => Math.Clamp(BarsChoice ?? StudioSizes.RackBars, 1, MostBars);

    /// <summary>Makes the rows higher or lower.</summary>
    /// <param name="steps">The steps; a positive number is higher.</param>
    /// <param name="anchorY">The y in the rack that stays in its place.</param>
    internal void ZoomRows(double steps, double anchorY = 0)
    {
        steps += restRows;
        double before = RowHeight, wanted = before * Math.Pow(ArrangementZoom.Step, steps), next = Math.Clamp(Math.Round(wanted), LeastRow, MostRow);
        restRows = next == before && wanted >= LeastRow && wanted <= MostRow ? steps : 0;
        if (next == before) return;
        RowHeightChoice = next;
        FollowZoom();
        if (Scroller is { } scroller)
        {
            double offset = scroller.VerticalOffset;
            UpdateLayout();
            scroller.ScrollToVerticalOffset(Math.Max(0, offset + (anchorY * ((next / before) - 1))));
        }

        ZoomChosen?.Invoke();
    }

    /// <summary>Makes the bars of the drawings wider or narrower: half or twice as many bars in the same room.</summary>
    /// <param name="steps">The steps; a positive number is wider.</param>
    internal void ZoomBars(double steps)
    {
        steps += restBars;
        int whole = (int)Math.Truncate(steps), before = BarsShown;
        restBars = steps - whole;
        int next = (int)Math.Clamp(before * Math.Pow(2, -whole), 1, MostBars);
        if (next == before) return;
        BarsChoice = next;
        FollowZoom();
        ZoomChosen?.Invoke();
    }

    private readonly HandPan hand = new();

    /// <summary>Takes hold of the rows: the middle button goes down.</summary>
    /// <param name="at">The mouse, in the scroll viewer around the rack.</param>
    internal void TakeHand(Point at)
    {
        if (Scroller is not { } scroller) return;
        hand.Take(at, scroller.HorizontalOffset, scroller.VerticalOffset);
        Cursor = Cursors.ScrollAll;
        CaptureMouse();
    }

    /// <summary>Scrolls the rack along with the mouse while it is held.</summary>
    /// <param name="at">The mouse, in the scroll viewer around the rack.</param>
    internal void HandTo(Point at)
    {
        if (!hand.Held || Scroller is not { } scroller) return;
        (double x, double y) = hand.To(at);
        scroller.ScrollToHorizontalOffset(x);
        scroller.ScrollToVerticalOffset(y);
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        if (e.Handled || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;   // without Ctrl the rack scrolls
        e.Handled = true;
        if (drag is not null) return;
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ZoomRows(notches, e.GetPosition(this).Y);
        else ZoomBars(notches);
    }

    // the rack can be in view twice: in the lanes and in its own window
    private void WatchZoom()
    {
        Loaded += (_, _) =>
        {
            ZoomChosen -= FollowZoom;
            ZoomChosen += FollowZoom;
            FollowZoom();
        };
        Unloaded += (_, _) => ZoomChosen -= FollowZoom;
    }

    private void FollowZoom()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    // the row of the sound that is chosen, in the colour that its line has in the Playlist
    private void DrawChosen(DrawingContext dc, RackRow row, double top)
    {
        if (!row.Inside && host.Chosen(row)) dc.DrawRectangle(StudioMaterials.Solid(Color.FromArgb(0x50, 0xF0, 0x56, 0x8F)), null, new Rect(0, top, StepsX - 4, RowHeight - 1));
    }
}
