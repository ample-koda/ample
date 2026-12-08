using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Stairway;

/// <summary>
/// The lanes under the piano roll (web jam-lanes.js): where the clip sits in the arrangement (drag a part to move it, its right edge to resize it), the sound of the block
/// after the clip as it was built, and the automation of the blocks after the clip (a click selects that block so its curve can be edited in Properties). It follows the
/// horizontal zoom and scroll of the roll; nothing here changes the notes.
/// </summary>
public sealed class JamLanesView : FrameworkElement
{
    private const double PartsHeight = 34;
    private const double SoundHeight = 44;
    private const double RowHeight = 40;
    private const double EdgeGrab = 8;
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush Panel = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush Accent = Frozen(new SolidColorBrush(StudioTheme.Argb(0xC0, 0x00, 0x7A, 0xCC)));
    private static readonly Brush Wave = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
    private static readonly Brush Dim = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Pen Line = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen Curve = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)), 2));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly PianoRollView roll;
    private string? block;
    private List<Part> parts = [];
    private bool placed;   // the clip has parts of its own (one shown from bar 1 is not a part that can be moved)
    private IReadOnlyList<AutomationLane> lanes = [];
    private (string Block, WavePeaks Peaks)? sound;
    private double tempo = 120;
    private (int Index, bool Edge, double StartBar, Part Origin)? drag;

    /// <summary>Initializes a new instance of the <see cref="JamLanesView"/> class.</summary>
    /// <param name="roll">The piano roll it lies under (its zoom and scroll).</param>
    public JamLanesView(PianoRollView roll)
    {
        this.roll = roll ?? throw new ArgumentNullException(nameof(roll));
        roll.ViewChanged += InvalidateVisual;
        ClipToBounds = true;
        System.Windows.Automation.AutomationProperties.SetName(this, "Lanes under the piano roll: arrangement, sound and automation");
    }

    /// <summary>Raised when a part was dragged to another place or length: the block, the part, the first bar and the length.</summary>
    public event Action<string, int, int, int>? PartChanged;

    /// <summary>Raised when an automation lane is clicked: the block and the parameter.</summary>
    public event Action<string, string>? LaneOpened;

    /// <summary>Shows the lanes of a clip.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="clip">The clip the roll shows, or null.</param>
    /// <param name="peaks">The waveforms of the last build by block, or null.</param>
    public void Show(AmpleDocument? doc, SpecData spec, string? clip, IReadOnlyDictionary<string, WavePeaks>? peaks)
    {
        ArgumentNullException.ThrowIfNull(spec);
        block = doc is not null && clip is not null && doc.Blocks.Any(b => b.Name == clip) ? clip : null;
        drag = null;
        if (doc is null || block is null)
        {
            parts = [];
            placed = false;
            lanes = [];
            sound = null;
        }
        else
        {
            BlockNode node = doc.Blocks.First(b => b.Name == block);
            parts = [.. JamLanes.PartsOf(node)];
            placed = node.Parts.Count > 0;
            lanes = JamLanes.Lanes(doc, spec, block);
            tempo = doc.Project?.Tempo is { } t && t > 0 ? t : 120;
            sound = peaks is not null && JamLanes.SoundBlock(doc, block, b => peaks.ContainsKey(b)) is { } s ? (s, peaks[s]) : null;
        }

        Height = block is null ? 34 : PartsHeight + SoundHeight + Math.Max(30, (lanes.Count * RowHeight) + 6);   // no clip: one line, the roll keeps the room
        InvalidateVisual();
    }

    private double BarWidth => roll.BeatsPerBar * roll.PixelsPerBeat;

    private double XOfBar(double bar) => roll.GridLeftEdge + ((bar - 1) * BarWidth) - roll.HorizontalOffset;

    private double BarAt(double x) => ((x - roll.GridLeftEdge + roll.HorizontalOffset) / BarWidth) + 1;

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, left = roll.GridLeftEdge, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, ActualHeight));
        if (w <= left) return;
        FormattedText Label(string text, Brush brush, double size = 10) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, dpi);
        if (block is null)
        {
            dc.DrawText(Label("The lanes show where a clip sits in the arrangement, the sound after it and its automation: choose a clip with notes.", Dim, 11), new Point(left + 8, 10));
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(left, 0, w - left, ActualHeight)));
        // the arrangement: the parts of the clip
        dc.DrawRectangle(Panel, null, new Rect(left, 0, w - left, PartsHeight - 1));
        foreach (Part p in parts)
        {
            double x = XOfBar(p.At), width = Math.Max(2, (p.Length * BarWidth) - 2);
            dc.DrawRectangle(Accent, null, new Rect(x, 14, width, 16));
            dc.DrawText(Label(p.Name.Length > 0 ? p.Name : block ?? string.Empty, Text), new Point(x + 5, 15));
            dc.DrawRectangle(Text, null, new Rect(x + width - 4, 17, 2, 10));
        }

        // the sound of the block after the clip, on the song's time
        double top = PartsHeight;
        dc.DrawRectangle(Panel, null, new Rect(left, top, w - left, SoundHeight - 1));
        if (sound is { } s && s.Peaks.Columns > 0 && s.Peaks.Seconds > 0)
        {
            double mid = top + (SoundHeight / 2) + 4, half = (SoundHeight / 2) - 8, secondsPerBeat = 60 / tempo;
            StreamGeometry shape = new();
            using (StreamGeometryContext g = shape.Open())
            {
                for (double x = left; x < w; x++)
                {
                    double seconds = (x - left + roll.HorizontalOffset) / roll.PixelsPerBeat * secondsPerBeat;
                    if (seconds >= s.Peaks.Seconds) break;
                    int i = s.Peaks.ColumnAt(seconds);
                    double y1 = mid - (s.Peaks.Max[i] * half), y2 = mid - (s.Peaks.Min[i] * half);
                    g.BeginFigure(new Point(x, y1), true, true);
                    g.PolyLineTo([new Point(x + 1, y1), new Point(x + 1, Math.Max(y1 + 1, y2)), new Point(x, Math.Max(y1 + 1, y2))], true, false);
                }
            }

            shape.Freeze();
            dc.DrawGeometry(Wave, null, shape);
        }

        // the automation of the blocks after the clip
        top = PartsHeight + SoundHeight;
        for (int i = 0; i < lanes.Count; i++)
        {
            AutomationLane lane = lanes[i];
            double y0 = top + 3 + (i * RowHeight), h = RowHeight - 6;
            dc.DrawRectangle(Panel, null, new Rect(left, y0, w - left, h));
            if (lane.Bend) dc.DrawLine(Line, new Point(left, y0 + (h / 2)), new Point(w, y0 + (h / 2)));
            double YOf(double v) => y0 + h - 4 - (JamLanes.Height(lane, v) * (h - 8));
            StreamGeometry curve = new();
            using (StreamGeometryContext g = curve.Open())
            {
                if (lane.Path is { Count: > 0 } points)
                {
                    g.BeginFigure(new Point(left, YOf(points[0].Value)), false, false);
                    foreach ((double bar, double value) in points) g.LineTo(new Point(XOfBar(bar), YOf(value)), true, false);
                    g.LineTo(new Point(w, YOf(points[^1].Value)), true, false);
                }
                else
                {
                    g.BeginFigure(new Point(left, YOf(lane.Flat)), false, false);
                    g.LineTo(new Point(w, YOf(lane.Flat)), true, false);
                }
            }

            curve.Freeze();
            dc.DrawGeometry(null, Curve, curve);
        }

        dc.Pop();
        // the names on the left, where the keys of the roll are
        dc.DrawText(Label("arrangement", Dim), new Point(4, 4));
        dc.DrawText(Label(sound is { } named ? named.Block : "sound", Dim), new Point(4, PartsHeight + 4));
        if (sound is null)
        {
            dc.DrawText(Label("Build the song to see the sound of the block after this clip next to its notes.", Dim, 11), new Point(left + 8, PartsHeight + 14));
        }

        if (lanes.Count == 0)
        {
            dc.DrawText(Label("No block after this clip has a parameter that can be automated (volume, pan, filter, delay, reverb...).", Dim, 11), new Point(left + 8, top + 8));
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            double y0 = top + 3 + (i * RowHeight);
            dc.DrawText(Label(lanes[i].Bend ? "pitch bend" : lanes[i].Block, Text), new Point(4, y0 + 2));
            dc.DrawText(Label(lanes[i].Bend ? "percent" : lanes[i].Parameter, Dim), new Point(4, y0 + 15));
            dc.DrawLine(Line, new Point(0, y0 + RowHeight - 3), new Point(w, y0 + RowHeight - 3));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Point at = e.GetPosition(this);
        if (block is null || at.X < roll.GridLeftEdge) return;
        if (at.Y < PartsHeight && placed)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                double x0 = XOfBar(parts[i].At), x1 = x0 + (parts[i].Length * BarWidth);
                if (at.X < x0 || at.X > x1) continue;
                drag = (i, at.X >= x1 - EdgeGrab, BarAt(at.X), parts[i]);
                CaptureMouse();
                e.Handled = true;
                return;
            }

            return;
        }

        int lane = (int)Math.Floor((at.Y - PartsHeight - SoundHeight - 3) / RowHeight);
        if (at.Y >= PartsHeight + SoundHeight && lane >= 0 && lane < lanes.Count)
        {
            LaneOpened?.Invoke(lanes[lane].Block, lanes[lane].Parameter);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Point at = e.GetPosition(this);
        if (drag is not { } d)
        {
            bool edge = at.Y < PartsHeight && parts.Any(p => Math.Abs(at.X - (XOfBar(p.At) + (p.Length * BarWidth))) < EdgeGrab);
            Cursor = edge ? Cursors.SizeWE : at.Y < PartsHeight ? Cursors.Hand : at.Y >= PartsHeight + SoundHeight ? Cursors.Hand : null;
            return;
        }

        int delta = (int)Math.Round(BarAt(at.X) - d.StartBar);
        parts[d.Index] = d.Edge ? d.Origin with { Length = Math.Max(1, d.Origin.Length + delta) } : d.Origin with { At = Math.Max(1, d.Origin.At + delta) };
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (drag is not { } d) return;
        drag = null;
        ReleaseMouseCapture();
        Part now = parts[d.Index];
        if (block is not null && (now.At != d.Origin.At || now.Length != d.Origin.Length)) PartChanged?.Invoke(block, d.Index, now.At, now.Length);
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
