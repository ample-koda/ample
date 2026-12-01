using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>
/// The automation editor (plan/native-studio-gaps.md I5, the web's <c>web/app/automation-editor.js</c>): a curve over the bars for one parameter. A click on an empty place
/// adds a point, a drag moves one, a double click or Delete removes it (the last one stays), the arrow keys move the chosen point (Shift for bigger steps), Enter adds
/// a point in the widest gap. Preview plays the block with the curve without writing it; Live hears the dragged value when the block runs live. Apply writes the
/// <c>auto(bar:value, …)</c> text, "Back to a plain value" takes the curve away, Fade… opens the fade editor (I6).
/// </summary>
public sealed class AutomationEditorWindow : Window
{
    private readonly AutoPlot plot;
    private readonly TextBlock source = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    /// <summary>Initializes a new instance of the <see cref="AutomationEditorWindow"/> class.</summary>
    /// <param name="title">What is automated (block and parameter).</param>
    /// <param name="range">The range of the parameter.</param>
    /// <param name="points">The points to start from.</param>
    /// <param name="bars">The bars shown.</param>
    /// <param name="fadeable">Whether Fade… is offered.</param>
    /// <param name="preview">Plays the block with a curve text (nothing is written), or null.</param>
    /// <param name="live">Hears a value at once when the block runs live (false when it does not), or null.</param>
    public AutomationEditorWindow(string title, AutoRange range, IReadOnlyList<AutoPoint> points, int bars, bool fadeable, Action<string>? preview, Func<int, bool>? live)
    {
        Title = "Automate " + title;
        Width = 760;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        plot = new AutoPlot(range, points, Math.Max(16, bars)) { Live = live };
        plot.Changed += () => source.Text = AutomationModel.Format(plot.Points);
        source.Text = AutomationModel.Format(plot.Points);
        StackPanel root = new() { Margin = new Thickness(14) };
        const string Hint = "Click in the curve to add a point, drag a point to move it, double-click to remove it. Tab to the curve: arrows move the chosen point, Enter adds one.";
        root.Children.Add(new TextBlock { Text = Hint, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        root.Children.Add(plot);
        WrapPanel foot = new() { Margin = new Thickness(0, 6, 0, 0) };
        foot.Children.Add(Act("+ Add point", "Add point", () => plot.AddInGap()));
        if (preview is not null) foot.Children.Add(Act("▶ Preview", "Preview", () => preview(AutomationModel.Format(plot.Points))));
        root.Children.Add(foot);
        root.Children.Add(source);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Act("Cancel", "Cancel", () => Close()));
        buttons.Children.Add(Act("Back to a plain value", "Back to a plain value", () => Done(string.Empty)));
        if (fadeable) buttons.Children.Add(Act("Fade…", "Fade", () => Done("fade")));
        Button apply = Act("Apply", "Apply", () => Done(AutomationModel.Format(plot.Points)));
        apply.IsDefault = true;
        buttons.Children.Add(apply);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => plot.Focus();
    }

    /// <summary>Gets what was chosen: the curve text, empty for a plain value, "fade" for the fade editor, null when cancelled.</summary>
    public string? Result { get; private set; }

    /// <summary>Gets the plot (for the tests).</summary>
    internal AutoPlot Plot => plot;

    /// <summary>Opens the editor and gives what was chosen (see <see cref="Result"/>).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">What is automated.</param>
    /// <param name="type">The block type.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="text">Its value as written.</param>
    /// <param name="values">The block's parameters (a pitch range changes the range).</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="fadeable">Whether Fade… is offered.</param>
    /// <param name="preview">Plays a curve, or null.</param>
    /// <param name="live">Hears a value live, or null.</param>
    /// <param name="say">Tells why it does not open.</param>
    public static string? Ask(
        Window? owner, string title, string type, string parameter, string? text, IReadOnlyDictionary<string, string>? values, int bars, bool fadeable,
        Action<string>? preview, Func<int, bool>? live, Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(say);
        if (AutomationModel.RangeOf(type, parameter, values) is not { } range)
        {
            say($"{type} {parameter} cannot be automated.");
            return null;
        }

        if (AutomationModel.Unreadable(text))
        {
            say("This curve has points the editor cannot show (a point in seconds): edit it as text.");
            return null;
        }

        int shown = Math.Max(16, bars);
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse(text) ?? AutomationModel.StartingPoints(text, range.Min, shown);
        AutomationEditorWindow window = new(title, range, points, shown, fadeable, preview, live) { Owner = owner };
        window.ShowDialog();
        return window.Result;
    }

    private void Done(string result)
    {
        Result = result;
        Close();
    }

    private static Button Act(string text, string name, Action run)
    {
        Button button = new() { Content = text, MinWidth = 70, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => run();
        return button;
    }
}

/// <summary>The plot of the automation editor: the curve, its points and the bar and value grid; the points are kept here until the editor writes them.</summary>
public sealed class AutoPlot : FrameworkElement
{
    private const double W = 700, H = 250, Left = 58, Bottom = 26, Top = 10, Right = 10;
    private readonly AutoRange range;
    private readonly int bars;
    private List<AutoPoint> points;
    private int chosen;
    private int dragging = -1;

    /// <summary>Initializes a new instance of the <see cref="AutoPlot"/> class.</summary>
    /// <param name="range">The range.</param>
    /// <param name="start">The points to start from.</param>
    /// <param name="bars">The bars shown.</param>
    public AutoPlot(AutoRange range, IReadOnlyList<AutoPoint> start, int bars)
    {
        this.range = range ?? throw new ArgumentNullException(nameof(range));
        this.bars = Math.Max(2, bars);
        points = [.. (start ?? []).OrderBy(p => p.Bar)];
        if (points.Count == 0) points.Add(new AutoPoint(1, (int)range.Min));
        Width = W;
        Height = H;
        Focusable = true;
        Margin = new Thickness(0, 8, 0, 0);
        Cursor = Cursors.Cross;
        AutomationProperties.SetName(this, "Automation curve");
    }

    /// <summary>Raised when the points change.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets what hears a value live while a point is dragged (false when the block does not run live).</summary>
    public Func<int, bool>? Live { get; set; }

    /// <summary>Gets the points.</summary>
    public IReadOnlyList<AutoPoint> Points => points;

    /// <summary>Gets the point the keys move.</summary>
    public int ChosenPoint => chosen;

    /// <summary>The x of a bar.</summary>
    /// <param name="bar">The bar.</param>
    public double XOf(double bar) => Left + ((bar - 1) / (bars - 1) * (W - Left - Right));

    /// <summary>The y of a value.</summary>
    /// <param name="value">The value.</param>
    public double YOf(double value) => Top + ((1 - AutomationModel.PartOfValue(range, value)) * (H - Bottom - Top));

    /// <summary>The whole bar of an x, inside the shown bars.</summary>
    /// <param name="x">The x.</param>
    public int BarAt(double x) => (int)Math.Clamp(Math.Round(1 + ((x - Left) / (W - Left - Right) * (bars - 1))), 1, bars);

    /// <summary>The value of a y.</summary>
    /// <param name="y">The y.</param>
    public int ValueAt(double y) => AutomationModel.ValueOfPart(range, 1 - ((y - Top) / (H - Bottom - Top)));

    /// <summary>Adds a point at a place of the plot (what a click does), or moves the one on that bar.</summary>
    /// <param name="at">The place.</param>
    public void AddAt(Point at)
    {
        AutoPoint p = new(BarAt(at.X), ValueAt(at.Y));
        points = [.. AutomationModel.Move(points, -1, p)];
        chosen = points.FindIndex(q => q.Bar == p.Bar);
        Update();
    }

    /// <summary>Adds a point in the widest gap (Enter, + Add point).</summary>
    /// <returns>False when every bar has a point.</returns>
    public bool AddInGap()
    {
        if (AutomationModel.InWidestGap(points, bars) is not { } p) return false;
        points = [.. AutomationModel.Move(points, -1, p)];
        chosen = points.FindIndex(q => q.Bar == p.Bar);
        Update();
        return true;
    }

    /// <summary>Removes a point; the last one stays.</summary>
    /// <param name="index">The point.</param>
    /// <returns>False for the last point.</returns>
    public bool Remove(int index)
    {
        if (points.Count <= 1 || index < 0 || index >= points.Count) return false;
        points.RemoveAt(index);
        chosen = Math.Min(chosen, points.Count - 1);
        Update();
        return true;
    }

    /// <summary>Moves the chosen point by bars and by steps of the value axis (the arrow keys); a point never merges with a neighbour by keyboard.</summary>
    /// <param name="bars">Bars to move.</param>
    /// <param name="steps">Steps up (a step is 2% of the axis, a big step 10%).</param>
    /// <param name="big">Shift: bigger steps.</param>
    public void Nudge(int bars, int steps, bool big)
    {
        if (chosen < 0 || chosen >= points.Count) return;
        AutoPoint p = points[chosen];
        double bar = Math.Clamp(p.Bar + (bars * (big ? 4 : 1)), 1, this.bars);
        int value = p.Value;
        if (steps != 0)
        {
            value = AutomationModel.ValueOfPart(range, AutomationModel.PartOfValue(range, p.Value) + (steps * (big ? 0.1 : 0.02)));
            if (value == p.Value) value = (int)Math.Clamp(p.Value + steps, range.Min, range.Max);
        }

        if (points.Where((_, i) => i != chosen).Any(q => q.Bar == bar)) return;
        points[chosen] = new AutoPoint(bar, value);
        points = [.. points.OrderBy(q => q.Bar)];
        chosen = points.FindIndex(q => q.Bar == bar);
        Live?.Invoke(value);
        Update();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "AutomationCurve");

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        Focus();
        Point at = e.GetPosition(this);
        int hit = HitPoint(at);
        if (e.ClickCount == 2 && hit >= 0)
        {
            Remove(hit);
            e.Handled = true;
            return;
        }

        if (hit >= 0)
        {
            chosen = hit;
            dragging = hit;
            CaptureMouse();
        }
        else if (at.X >= Left && at.Y <= H - Bottom)
        {
            AddAt(at);
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (dragging < 0 || !IsMouseCaptured) return;
        Point at = e.GetPosition(this);
        AutoPoint moved = new(BarAt(at.X), ValueAt(at.Y));
        points = [.. AutomationModel.Move(points, dragging, moved)];
        dragging = points.FindIndex(q => q.Bar == moved.Bar);
        chosen = dragging;
        Live?.Invoke(moved.Value);
        Update();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        dragging = -1;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        bool big = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Left: Nudge(-1, 0, big); break;
            case Key.Right: Nudge(1, 0, big); break;
            case Key.Up: Nudge(0, 1, big); break;
            case Key.Down: Nudge(0, -1, big); break;
            case Key.Delete or Key.Back: Remove(chosen); break;
            case Key.Enter: AddInGap(); break;
            case Key.Tab: return;
            default: return;
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Typeface face = new("Segoe UI");
        Pen grid = new(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1);
        Brush label = EffectPlot.Paint(0x9D, 0x9D, 0x9D);
        drawingContext.DrawRoundedRectangle(EffectPlot.Paint(0x1E, 0x1E, 0x22), null, new Rect(Left, Top, W - Left - Right, H - Bottom - Top), 6, 6);
        int step = new[] { 1, 2, 4, 8, 16 }.FirstOrDefault(s => s * ((W - Left - Right) / (bars - 1)) >= 34, 32);
        for (int bar = 1; bar <= bars; bar++)
        {
            bool strong = (bar - 1) % step == 0;
            drawingContext.DrawLine(strong ? new Pen(EffectPlot.Paint(0x55, 0x55, 0x5C), 1) : grid, new Point(XOf(bar), Top), new Point(XOf(bar), H - Bottom));
            if (strong) drawingContext.DrawText(Text(bar.ToString(CultureInfo.InvariantCulture), face, label, dpi), new Point(XOf(bar) - 4, H - 18));
        }

        foreach (double v in new[] { range.Min, (range.Min + range.Max) / 2, range.Max })
        {
            drawingContext.DrawLine(grid, new Point(Left, YOf(v)), new Point(W - Right, YOf(v)));
            string unit = range.Unit.Length > 0 ? " " + range.Unit : string.Empty;
            drawingContext.DrawText(Text(Math.Round(v).ToString(CultureInfo.InvariantCulture) + unit, face, label, dpi), new Point(4, YOf(v) - 7));
        }

        Pen line = new(EffectPlot.Paint(0x2D, 0xE2, 0xFF), 2);
        Point previous = new(Left, YOf(points[0].Value));
        foreach (AutoPoint p in points)
        {
            Point here = new(XOf(p.Bar), YOf(p.Value));
            drawingContext.DrawLine(line, previous, here);
            previous = here;
        }

        drawingContext.DrawLine(line, previous, new Point(W - Right, previous.Y));
        for (int i = 0; i < points.Count; i++)
        {
            Brush fill = i == chosen && IsKeyboardFocused ? EffectPlot.Paint(0xFF, 0x4F, 0xD8) : EffectPlot.Paint(0x2D, 0xE2, 0xFF);
            drawingContext.DrawEllipse(fill, new Pen(EffectPlot.Paint(0x1E, 0x1E, 0x1E), 1.5), new Point(XOf(points[i].Bar), YOf(points[i].Value)), 6, 6);
        }

        if (chosen >= 0 && chosen < points.Count)
        {
            AutoPoint p = points[chosen];
            string unit = range.Unit.Length > 0 ? " " + range.Unit : string.Empty;
            drawingContext.DrawText(Text($"bar {p.Bar.ToString("0.##", CultureInfo.InvariantCulture)} · {p.Value}{unit}", face, EffectPlot.Paint(0xF1, 0xF1, 0xF1), dpi),
                new Point(Math.Min(W - 120, XOf(p.Bar) + 8), Math.Max(Top, YOf(p.Value) - 20)));
        }
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private static FormattedText Text(string text, Typeface face, Brush brush, double dpi) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 10, brush, dpi);

    private int HitPoint(Point at)
    {
        for (int i = points.Count - 1; i >= 0; i--)
        {
            if (Math.Abs(XOf(points[i].Bar) - at.X) <= 8 && Math.Abs(YOf(points[i].Value) - at.Y) <= 8) return i;
        }

        return -1;
    }

    private void Update()
    {
        AutomationProperties.SetItemStatus(this, AutomationModel.Format(points));
        InvalidateVisual();
        Changed?.Invoke();
    }
}
