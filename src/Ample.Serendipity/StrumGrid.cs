using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The big steps of a strum: a key per step, together per beat in a well, with the count above it. A press puts the chosen stroke (on that stroke: a rest) and a drag goes on with it;
/// the right button lets the string ring. The change is handed over once, when the button comes up.
/// </summary>
internal sealed class StrumGrid : Panel, ICancelDrag
{
    private const double Gap = 9, Pad = 7, Label = 19, Bottom = 8, RowGap = 7, Side = 26;

    /// <summary>The least and the most height of a key, and its least and most width.</summary>
    internal const double Low = 28, High = 96, Narrow = 18, Wide = 92;

    private readonly List<StrumKey> keys = [];
    private readonly List<Button> closers = [];
    private IReadOnlyList<string> bars = [];
    private char[]? painted;
    private char stroke;
    private (int Steps, bool Beat) group = (4, true);
    private int width = 16;
    private Size room = new(760, 120);
    private int head = -1;
    private Point held;   // where the mouse was last seen in a drag

    /// <summary>Initializes a new instance of the <see cref="StrumGrid"/> class.</summary>
    public StrumGrid()
    {
        Background = Brushes.Transparent;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
    }

    /// <summary>Gets or sets the stroke a press puts.</summary>
    public char Brush { get; set; } = 'D';

    /// <summary>Gets or sets what gets the new bars.</summary>
    public Action<IReadOnlyList<string>>? Write { get; set; }

    /// <summary>Raised when a drag ended.</summary>
    public event Action? DragEnded;

    /// <summary>Gets whether a button is down on the steps.</summary>
    public bool Dragging => painted is not null;

    /// <summary>Gets the steps, over all bars, as they are shown.</summary>
    public string Shown => painted is { } now ? new string(now) : string.Concat(bars);

    /// <summary>Gets the step that sounds, or -1.</summary>
    public int Head => head;

    /// <summary>Gets the keys.</summary>
    internal IReadOnlyList<StrumKey> Keys => keys;

    /// <summary>Shows bars.</summary>
    /// <param name="list">The bars, each as wide as <paramref name="steps"/>.</param>
    /// <param name="steps">The steps of a bar.</param>
    /// <param name="beats">The quarter notes of a bar.</param>
    /// <param name="colour">The colour of the block, or null outside AMPLE Metal.</param>
    /// <param name="free">False for a song that cannot be changed.</param>
    public void Show(IReadOnlyList<string> list, int steps, double beats, Color? colour, bool free)
    {
        (bars, width, group) = (list, steps, StrumModel.Group(steps, beats));
        while (keys.Count > bars.Count * width)
        {
            Children.Remove(keys[^1]);
            keys.RemoveAt(keys.Count - 1);
        }

        while (keys.Count < bars.Count * width)
        {
            int at = keys.Count;
            StrumKey key = new();
            key.Click += (_, _) => Put(at);   // the keyboard and a screen reader; the mouse paints
            keys.Add(key);
            Children.Add(key);
        }

        int closing = bars.Count > 1 ? bars.Count : 0;
        while (closers.Count > closing)
        {
            Children.Remove(closers[^1]);
            closers.RemoveAt(closers.Count - 1);
        }

        while (closers.Count < closing)
        {
            int bar = closers.Count;
            Button close = new() { Content = "✕", FontSize = 9, Padding = new Thickness(0), ToolTip = $"Remove bar {bar + 1}" };
            EditorButtons.OwnKey(close);
            AutomationProperties.SetName(close, $"Remove bar {bar + 1} of the strum");
            close.Click += (_, _) => Write?.Invoke([.. bars.Where((_, i) => i != bar)]);
            closers.Add(close);
            Children.Add(close);
        }

        foreach (Button close in closers) close.IsEnabled = free;
        for (int i = 0; i < keys.Count; i++)
        {
            (keys[i].Colour, keys[i].OddBeat, keys[i].IsEnabled) = (colour, i % width / group.Steps % 2 == 0, free);
            AutomationProperties.SetName(keys[i], $"Stroke bar {(i / width) + 1} step {(i % width) + 1}");
        }

        Refresh();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Lights the step that sounds.</summary>
    /// <param name="step">The step over all bars, or -1.</param>
    public void ShowHead(int step)
    {
        if (step == head) return;
        if (head >= 0 && head < keys.Count) keys[head].Sounding = false;
        head = step;
        if (head >= 0 && head < keys.Count) keys[head].Sounding = true;
    }

    /// <summary>Gives the steps their room: they grow and shrink with it, and scroll when it is too little.</summary>
    /// <param name="size">The room.</param>
    public void Fit(Size size)
    {
        if (size == room || size.Width <= 0 || size.Height <= 0) return;
        room = size;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Begins painting at a step, as a press does.</summary>
    /// <param name="step">The step.</param>
    /// <param name="with">The stroke.</param>
    internal void Press(int step, char with)
    {
        if (step < 0 || step >= keys.Count || !keys[step].IsEnabled) return;
        painted = string.Concat(bars).ToCharArray();
        stroke = painted[step] == with ? '.' : with;
        Paint(step);
    }

    /// <summary>Goes on painting over a step, as a drag does.</summary>
    /// <param name="step">The step.</param>
    internal void Paint(int step)
    {
        if (painted is null || step < 0 || step >= painted.Length || painted[step] == stroke) return;
        painted[step] = stroke;
        Refresh();
    }

    /// <summary>Goes on painting from where the mouse was to where it is: a fast mouse tells only a few places, and the steps in between belong to the drag.</summary>
    /// <param name="to">Where the mouse is.</param>
    internal void PaintTo(Point to)
    {
        Vector way = to - held;
        int parts = Math.Clamp((int)Math.Ceiling(way.Length / (Narrow / 3)), 1, 2000);   // closer together than a key is wide
        for (int i = 1; i <= parts; i++) Paint(StepAt(held + (way * i / parts)));
        held = to;
    }

    /// <summary>Begins painting at a point, as a press of the mouse does.</summary>
    /// <param name="at">The point.</param>
    /// <param name="with">The stroke.</param>
    internal void PressAt(Point at, char with)
    {
        held = at;
        Press(StepAt(at), with);
    }

    /// <summary>Ends the drag: what changed is written once.</summary>
    internal void Release()
    {
        if (painted is not { } made) return;
        painted = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        string text = new(made);
        if (text != string.Concat(bars))
        {
            bars = [.. Enumerable.Range(0, bars.Count).Select(b => text.Substring(b * width, width))];
            Write?.Invoke(bars);
        }

        DragEnded?.Invoke();
    }

    /// <inheritdoc/>
    public bool CancelDrag()
    {
        if (painted is null) return false;
        painted = null;
        ReleaseMouseCapture();
        Refresh();
        DragEnded?.Invoke();
        return true;
    }

    private void Put(int step)
    {
        Press(step, Brush);
        Release();
    }

    private void Refresh()
    {
        string now = Shown;
        IReadOnlyList<bool> rings = StrumModel.Rings([now]);
        for (int i = 0; i < keys.Count && i < now.Length; i++) keys[i].Show(now[i], rings[i]);
    }

    /// <summary>The step under a point, or -1.</summary>
    /// <param name="at">The point.</param>
    internal int StepAt(Point at)
    {
        for (int i = 0; i < keys.Count; i++) if (Place(i).Contains(at)) return i;
        return -1;
    }

    // ---- the mouse ----

    /// <inheritdoc/>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewMouseDown(e);
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        Point at = e.GetPosition(this);
        int step = StepAt(at);
        if (step < 0 || Dragging) return;
        MouseFocus.Take(keys[step]);
        PressAt(at, e.ChangedButton == MouseButton.Right ? '.' : Brush);
        if (Dragging && !CaptureMouse()) Release();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (Dragging) PaintTo(e.GetPosition(this));
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (!Dragging) return;
        Release();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();
    }

    // ---- the places ----

    private int Groups => Math.Max(1, (int)Math.Ceiling(width / (double)group.Steps));

    private double Left => bars.Count > 1 ? Side : 0;

    private double Space => KeyWidthAt(6) >= 30 ? 6 : 3;

    private double RowHeight => Label + KeyHeight + Bottom;

    // a key is as high as the room gives, between its least and its most
    private double KeyHeight => Math.Floor(Math.Clamp(((room.Height - 2 - ((bars.Count - 1) * RowGap)) / Math.Max(1, bars.Count)) - Label - Bottom, Low, High));

    private double KeyWidthAt(double space)
    {
        double rows = (bars.Count * (Label + Low + Bottom + RowGap)) - RowGap;
        double wide = room.Width - 2 - Left - (rows > room.Height ? SystemParameters.VerticalScrollBarWidth : 0);
        return Math.Clamp((wide - ((Groups - 1) * Gap) - (Groups * 2 * Pad) - ((width - Groups) * space)) / width, Narrow, Wide);
    }

    private Rect Place(int step)
    {
        double space = Space, key = KeyWidthAt(space);
        int inBar = step % width, of = inBar / group.Steps;
        double x = Left + 1 + (of * (Gap + (2 * Pad))) + Pad + (inBar * key) + ((inBar - of) * space);
        return new Rect(x, 1 + (step / width * (RowHeight + RowGap)) + Label, key, KeyHeight);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (keys.Count == 0) return default;
        for (int i = 0; i < keys.Count; i++) keys[i].Measure(Place(i).Size);
        foreach (Button close in closers) close.Measure(new Size(18, 18));
        return new Size(Place(width - 1).Right + Pad + 1, 2 + (bars.Count * (RowHeight + RowGap)) - RowGap);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < keys.Count; i++) keys[i].Arrange(Place(i));
        for (int b = 0; b < closers.Count; b++) closers[b].Arrange(new Rect(0, Place(b * width).Y, 18, 18));
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        base.OnRender(dc);
        if (keys.Count == 0) return;
        double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FontFamily font = TextElement.GetFontFamily(this);
        Typeface plain = new(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), bold = new(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        (Brush bright, Brush dim) = (StrumLook.Ink, StrumLook.Dim);
        void Write(string text, Typeface face, Brush ink, double centre, double top)
        {
            FormattedText shown = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 11, ink, pixels);
            dc.DrawText(shown, new Point(Math.Round(centre - (shown.Width / 2)), top));
        }

        for (int b = 0; b < bars.Count; b++)
        {
            for (int first = 0; first < width; first += group.Steps)
            {
                Rect from = Place((b * width) + first), to = Place((b * width) + Math.Min(width, first + group.Steps) - 1);
                Rect well = new(from.X - Pad, from.Y - Label, to.Right - from.X + (2 * Pad), RowHeight);
                if (StudioMaterials.On) StudioMaterials.Well(dc, well);
                else dc.DrawRoundedRectangle(StrumLook.WellBack, StrumLook.Rim, well, 3, 3);
                for (int s = first; s < first + group.Steps && s < width; s++)
                {
                    Rect key = Place((b * width) + s);
                    // the numbers of many steps have no room for each: the first of a group says where it is
                    if (!group.Beat && key.Width < 20 && s != first) continue;
                    Write(StrumModel.Count(s, group), s == first ? bold : plain, s == first ? bright : dim, key.X + (key.Width / 2), well.Y + 2);
                }
            }

            if (bars.Count > 1) Write((b + 1).ToString(CultureInfo.InvariantCulture), bold, bright, 9, Place(b * width).Y - Label + 2);
        }
    }
}

/// <summary>A key of the strum: an arrow for a stroke, a cross for a mute, a line while the string rings on. It is a button, so the keyboard and a screen reader have it too.</summary>
internal sealed class StrumKey : Button
{
    private bool sounding;

    /// <summary>Initializes a new instance of the <see cref="StrumKey"/> class.</summary>
    public StrumKey()
    {
        OverridesDefaultStyle = true;
        Template = null;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
    }

    /// <summary>Gets the stroke that is shown.</summary>
    public char Stroke { get; private set; } = '.';

    /// <summary>Gets whether the string rings on here.</summary>
    public bool Rings { get; private set; }

    /// <summary>Gets or sets the colour of the block, or null outside AMPLE Metal.</summary>
    public Color? Colour { get; set; }

    /// <summary>Gets or sets whether the key stands in the first beat, the third, and so on.</summary>
    public bool OddBeat { get; set; }

    /// <summary>Gets or sets whether the step sounds now.</summary>
    public bool Sounding
    {
        get => sounding;
        set
        {
            if (sounding == value) return;
            sounding = value;
            InvalidateVisual();
        }
    }

    /// <summary>Shows a stroke.</summary>
    /// <param name="stroke">The letter.</param>
    /// <param name="rings">Whether the string rings on.</param>
    public void Show(char stroke, bool rings)
    {
        (Stroke, Rings) = (stroke, rings);
        AutomationProperties.SetItemStatus(this, StrumModel.WordOf(stroke));
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint) => new(
        double.IsFinite(constraint.Width) ? constraint.Width : 0, double.IsFinite(constraint.Height) ? constraint.Height : 0);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        Rect r = new(0, 0, ActualWidth, ActualHeight);
        if (r.Width < 4 || r.Height < 4) return;
        bool soft = Stroke is 'd' or 'u', lit = soft || Stroke is 'D' or 'U';
        Brush ink = StrumLook.Key(drawingContext, r, Colour, lit, soft, OddBeat);
        if (Stroke != '.')
        {
            double most = Math.Min(r.Width * 0.62, r.Height * 0.5) * (soft ? 0.68 : 1);
            StrumLook.Stroke(drawingContext, Stroke, new Point(r.Width / 2, r.Height / 2), Math.Clamp(most, 8, 32), ink);
        }
        else if (Rings)
        {
            drawingContext.DrawRoundedRectangle(StrumLook.Ring(Colour), null, new Rect(5, (r.Height / 2) - 1.5, Math.Max(2, r.Width - 10), 3), 1.5, 1.5);
        }

        if (Sounding) drawingContext.DrawRoundedRectangle(null, StrumLook.Now, new Rect(-2, -2, r.Width + 4, r.Height + 4), 4, 4);
        else if (IsKeyboardFocused) drawingContext.DrawRoundedRectangle(null, StrumLook.Focus, new Rect(1.5, 1.5, Math.Max(0, r.Width - 3), Math.Max(0, r.Height - 3)), 2, 2);
    }
}
