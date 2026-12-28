using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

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
    public AutomationEditorWindow(string title, AutoRange range, IReadOnlyList<AutoPoint> points, int bars, bool fadeable, Action<string>? preview, Func<double, bool>? live)
    {
        Title = "Automate " + title;
        Width = 760;
        MinWidth = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        plot = new AutoPlot(range, points, Math.Max(16, bars)) { Live = live };
        plot.Changed += () => source.Text = AutomationModel.Format(plot.Points);
        source.Text = AutomationModel.Format(plot.Points);
        StackPanel root = new() { Margin = new Thickness(12) };
        const string Hint = "Click to add a point, drag to move, double-click to remove. Right-click a segment for its shape.";
        const string Help = "Tab to the curve: arrows move the chosen point, Enter adds one, the menu key opens the shape menu of the segment after it. Long press on a segment also opens it.";
        Color accent = Skin.Accent("env", Skin.ThemeAccent(this));
        StackPanel body = new();
        TextBlock hint = new() { Text = Hint, TextWrapping = TextWrapping.Wrap, ToolTip = Help, Margin = new Thickness(0, 0, 0, 2) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        body.Children.Add(hint);
        body.Children.Add(plot);
        body.Children.Add(ShapeRows(accent));
        StackPanel actions = new();
        actions.Children.Add(Act("+ Add point", "Add point", () => plot.AddInGap()));
        if (preview is not null) actions.Children.Add(Act("▶ Preview", "Preview", () => preview(AutomationModel.Format(plot.Points))));
        Border card = Skin.Card("env", "Automate " + title, actions, body, accent);
        root.Children.Add(card);
        source.Margin = new Thickness(4, 8, 4, 0);
        root.Children.Add(source);
        WrapPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Act("Cancel", "Cancel", () => Close()));
        buttons.Children.Add(Act("Back to a plain value", "Back to a plain value", () => Done(string.Empty)));
        if (fadeable) buttons.Children.Add(Act("Fade…", "Fade", () => Done("fade")));
        buttons.Children.Add(Act("Apply", "Apply", () => Done(AutomationModel.Format(plot.Points))));
        root.Children.Add(buttons);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Done(AutomationModel.Format(plot.Points)); e.Handled = true; }
        };
        Loaded += (_, _) => plot.Focus();
    }

    // the segment after the chosen point: its kind as lit buttons, and the amount (a knob for the tension of exp and s, a box for a count)
    private FrameworkElement ShapeRows(Color accent)
    {
        StackPanel rows = new() { Margin = new Thickness(0, 6, 0, 2) };
        WrapPanel kinds = new();
        Dictionary<string, ToggleButton> buttons = [];
        foreach (string k in AutoPlot.ShapeKinds)
        {
            ToggleButton b = new() { Template = Skin.Lit(), Content = k, MinWidth = 56, MinHeight = 34, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 6) };
            AutomationProperties.SetName(b, "Segment shape " + k);
            b.ToolTip = "The shape of the segment after the chosen point";
            buttons[k] = b;
            kinds.Children.Add(b);
        }

        KnobControl knob = new() { Accent = accent, Width = 52, Height = 52, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(knob, "Segment tension knob");
        TextBox amount = new() { MinWidth = 90, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(amount, "Segment amount");
        amount.ToolTip = "Tension -100 to 100 (exp, s), repeats (sine, square, saw), repeats and width (pulse), steps (stairs)";
        TextBlock label = new() { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel amountRow = new() { Orientation = Orientation.Horizontal };
        amountRow.Children.Add(knob);
        amountRow.Children.Add(amount);
        amountRow.Children.Add(label);
        rows.Children.Add(kinds);
        rows.Children.Add(amountRow);
        bool busy = false;
        static string Label(string k) => k switch
        {
            "exp" or "s" => "tension",
            "pulse" => "repeats, width %",
            "stairs" => "steps",
            _ => "repeats",
        };

        void Sync()
        {
            busy = true;
            (string k, string a) = plot.ChosenShape();
            bool segment = plot.ChosenPoint >= 0 && plot.ChosenPoint < plot.Points.Count - 1;
            foreach ((string name, ToggleButton b) in buttons)
            {
                b.IsChecked = name == k;
                b.IsEnabled = segment;
            }

            bool amountShown = segment && k is not ("linear" or "hold");
            amountRow.Visibility = amountShown ? Visibility.Visible : Visibility.Collapsed;
            amount.Text = a;
            label.Text = Label(k);
            knob.Visibility = k is "exp" or "s" ? Visibility.Visible : Visibility.Collapsed;
            if (k is "exp" or "s") knob.Position = (((int.TryParse(a.Replace("%", string.Empty).Trim(), out int t) ? t : k == "exp" ? 50 : 0) + 100) / 200.0);
            busy = false;
        }

        void SendAmount()
        {
            (string k, _) = plot.ChosenShape();
            if (!busy && amount.Text.Trim().Length > 0) plot.SetShape(plot.ChosenPoint, k + " " + amount.Text.Trim());
        }

        foreach ((string name, ToggleButton b) in buttons)
        {
            string chosenKind = name;
            b.Click += (_, _) =>
            {
                if (!busy) plot.SetShape(plot.ChosenPoint, chosenKind);
                Sync();   // a click on the chosen kind keeps it lit
            };
        }

        knob.Moving += p => amount.Text = ((int)Math.Round((p * 200) - 100)).ToString(CultureInfo.InvariantCulture);
        knob.Committed += p =>
        {
            (string k, _) = plot.ChosenShape();
            if (!busy) plot.SetShape(plot.ChosenPoint, k + " " + ((int)Math.Round((p * 200) - 100)).ToString(CultureInfo.InvariantCulture));
        };
        amount.LostKeyboardFocus += (_, _) => SendAmount();
        amount.KeyDown += (_, e) => { if (e.Key == Key.Enter) SendAmount(); };
        plot.Changed += Sync;
        Sync();
        return rows;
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
    /// <param name="template">The template of the block: it says which parameters follow a curve.</param>
    /// <param name="now">The value that holds now, also when it is the default the song does not write; a new curve starts there. Null when there is none: then at 0, or the end nearest to it.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="fadeable">Whether Fade… is offered.</param>
    /// <param name="preview">Plays a curve, or null.</param>
    /// <param name="live">Hears a value live, or null.</param>
    /// <param name="say">Tells why it does not open.</param>
    public static string? Ask(
        Window? owner, string title, string type, string parameter, string? text, IReadOnlyDictionary<string, string>? values, TemplateSpec? template, double? now, int bars, bool fadeable,
        Action<string>? preview, Func<double, bool>? live, Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(say);
        if (AutomationModel.RangeOf(type, parameter, values, template) is not { } range)
        {
            say(CurveTargets.WhyNot(template, parameter) ?? $"{type} {parameter} cannot be automated.");
            return null;
        }

        if (AutomationModel.Unreadable(text, range.Decimals))
        {
            say("This curve has points the editor cannot show (a point in seconds): edit it as text.");
            return null;
        }

        int shown = Math.Max(16, bars);
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse(text, range.Decimals) ?? AutomationModel.StartingPoints(null, now ?? Math.Clamp(0, range.Min, range.Max), shown, CurveTargets.Decimals);
        bool inexact = AutomationModel.Parse(text, range.Decimals) is null && now is { } held && Math.Abs(points[0].Value - held) > 1e-9;   // a curve cannot hold this value exactly
        string untouched = AutomationModel.Format(points);
        AutomationEditorWindow window = new(title, range, points, shown, fadeable, preview, live) { Owner = owner };
        window.ShowDialog();
        if (inexact && window.Result == untouched)
        {
            say($"Nothing changed: {title} keeps {now?.ToString("0.######", CultureInfo.InvariantCulture)}.");   // a flat curve at the rounded value would change the sound
            return null;
        }

        return window.Result;
    }

    private void Done(string result)
    {
        Result = result;
        Close();
    }

    private static ToggleButton Act(string text, string name, Action run)
    {
        ToggleButton button = new() { Content = text, Template = Skin.Lit(), MinWidth = 70, MinHeight = 34, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            button.IsChecked = false;   // an action, not a switch: the light does not stay on
            run();
        };
        return button;
    }
}

/// <summary>The plot of the automation editor: the curve, its points and the bar and value grid; the points are kept here until the editor writes them.</summary>
public sealed class AutoPlot : FrameworkElement
{
    private const double Left = 52, Bottom = 26, Top = 10, Right = 10;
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
        if (points.Count == 0) points.Add(new AutoPoint(1, range.Min));
        MinWidth = 300;
        Height = 250;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Focusable = true;
        Margin = new Thickness(0, 8, 0, 0);
        Cursor = Cursors.Cross;
        AutomationProperties.SetName(this, "Automation curve");
    }

    /// <summary>The shape words of a segment, in the order the menu and the box list them.</summary>
    public static readonly IReadOnlyList<string> ShapeKinds = ["linear", "hold", "exp", "s", "sine", "square", "saw", "pulse", "stairs"];

    private static readonly string[] MenuShapes = ["linear", "hold", "exp 50", "exp -50", "s 30", "sine 2", "sine 4", "square 4", "saw 4", "pulse 4 25", "stairs 4", "stairs 8"];
    private int tensionDrag = -1;
    private Point pressAt;
    private System.Windows.Threading.DispatcherTimer? longPress;

    private double W => ActualWidth > 40 ? ActualWidth : 700;

    private double H => ActualHeight > 40 ? ActualHeight : 250;

    /// <summary>Raised when the points change.</summary>
    public event Action? Changed;

    /// <summary>A value as the axis and the point label write it: 1k for 1000 Hz, the unit after it.</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>The text.</returns>
    public static string Short(double value, string unit, bool withUnit = true)
    {
        string number = Math.Abs(value) >= 1000 && unit == "Hz" ? (value / 1000).ToString("0.##", CultureInfo.InvariantCulture) + "k" : value.ToString("0.##", CultureInfo.InvariantCulture);
        return withUnit && unit.Length > 0 ? number + " " + unit : number;
    }

    /// <summary>The values the value axis is labelled at: 20 50 100 ... on a log axis, the ends and the middle on a straight one.</summary>
    /// <returns>The values.</returns>
    public IReadOnlyList<double> Ticks()
    {
        if (range.Log && range.Min > 0)
        {
            List<double> ticks = [];
            for (double decade = Math.Pow(10, Math.Floor(Math.Log10(range.Min))); decade <= range.Max; decade *= 10)
            {
                foreach (double m in new[] { 1.0, 2.0, 5.0 })
                {
                    double v = decade * m;
                    if (v >= range.Min && v <= range.Max && (ticks.Count == 0 || Math.Abs(YOf(v) - YOf(ticks[^1])) >= 16)) ticks.Add(v);
                }
            }

            return ticks;
        }

        return [range.Min, Math.Round((range.Min + range.Max) / 2), range.Max];
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 700 : Math.Max(MinWidth, availableSize.Width), 250);

    /// <summary>The shape of the segment after the chosen point: its kind and the amount words (<c>exp</c>, <c>40</c>).</summary>
    /// <returns>The kind and the amount.</returns>
    public (string Kind, string Amount) ChosenShape()
    {
        if (chosen < 0 || chosen >= points.Count - 1 || points[chosen].Shape.Length == 0) return ("linear", string.Empty);
        string[] words = points[chosen].Shape.Split(' ', 2);
        return (words[0], words.Length > 1 ? words[1] : string.Empty);
    }

    /// <summary>Sets the shape of the segment after a point (a menu, the box, a drag).</summary>
    /// <param name="index">The point the segment starts at.</param>
    /// <param name="words">The shape words.</param>
    /// <returns>False when the words are not a shape or the point has no segment.</returns>
    public bool SetShape(int index, string words)
    {
        if (index < 0 || index >= points.Count - 1) return false;
        IReadOnlyList<AutoPoint> next = AutomationModel.WithShape(points, index, words);
        if (ReferenceEquals(next, points)) return false;
        points = [.. next];
        Update();
        return true;
    }

    /// <summary>The segment under a place of the plot (on its line, not on a point), or -1.</summary>
    /// <param name="at">The place.</param>
    public int SegmentAt(Point at)
    {
        if (HitPoint(at) >= 0) return -1;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            double x0 = XOf(points[i].Bar), x1 = XOf(points[i + 1].Bar);
            if (at.X <= x0 || at.X >= x1) continue;
            double bar = 1 + ((at.X - Left) / (W - Left - Right) * (bars - 1));
            double y = YOf(AutomationModel.ValueAt(points, bar, range.Log) ?? points[i].Value);
            if (Math.Abs(y - at.Y) <= 9) return i;
        }

        return -1;
    }

    /// <summary>Opens the menu of the shapes for the segment after a point.</summary>
    /// <param name="index">The point the segment starts at.</param>
    public void OpenShapeMenu(int index)
    {
        if (index < 0 || index >= points.Count - 1) return;
        chosen = index;
        Update();
        ContextMenu menu = BuildShapeMenu(index);
        menu.PlacementTarget = this;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        ThingMenu.Open(menu, "plain");
    }

    /// <summary>The menu of the shapes for the segment after a point.</summary>
    /// <param name="index">The point the segment starts at.</param>
    /// <returns>The menu, not yet open.</returns>
    public ContextMenu BuildShapeMenu(int index)
    {
        string now = points[index].Shape.Length == 0 ? "linear" : points[index].Shape;
        ContextMenu menu = new();
        menu.Items.Add(new MenuItem { Header = "Segment from bar " + points[index].Bar.ToString("0.##", CultureInfo.InvariantCulture), IsEnabled = false });
        foreach (string words in MenuShapes)
        {
            string chosenWords = words;
            MenuItem item = new() { Header = words, IsCheckable = true, IsChecked = words == now, MinHeight = 32 };
            AutomationProperties.SetName(item, "Segment shape " + words);
            item.Click += (_, _) => SetShape(index, chosenWords);
            menu.Items.Add(item);
        }

        return menu;
    }

    /// <summary>Gets or sets what hears a value live while a point is dragged (false when the block does not run live).</summary>
    public Func<double, bool>? Live { get; set; }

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
    public double ValueAt(double y) => AutomationModel.ValueOfPart(range, 1 - ((y - Top) / (H - Bottom - Top)));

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
        double value = p.Value;
        if (steps != 0)
        {
            value = AutomationModel.ValueOfPart(range, AutomationModel.PartOfValue(range, p.Value) + (steps * (big ? 0.1 : 0.02)));
            if (value == p.Value) value = Math.Clamp(p.Value + steps, range.Min, range.Max);
        }

        if (points.Where((_, i) => i != chosen).Any(q => q.Bar == bar)) return;
        points[chosen] = p with { Bar = bar, Value = value };
        points = [.. points.OrderBy(q => q.Bar)];
        chosen = points.FindIndex(q => q.Bar == bar);
        Live?.Invoke((int)Math.Round(value));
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

        int segment = hit < 0 ? SegmentAt(at) : -1;
        if (segment >= 0)
        {
            // on the line of a segment: a drag bends it when it is an exp or s segment, a long press (touch) or a right click opens its menu, a click without a move adds a point
            chosen = segment;
            tensionDrag = segment;
            pressAt = at;
            CaptureMouse();
            longPress?.Stop();
            longPress = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            longPress.Tick += (_, _) =>
            {
                longPress?.Stop();
                longPress = null;
                tensionDrag = -1;
                if (IsMouseCaptured) ReleaseMouseCapture();
                OpenShapeMenu(segment);
            };
            longPress.Start();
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
        Point here = e.GetPosition(this);
        if (longPress is not null && (here - pressAt).Length > 4) { longPress.Stop(); longPress = null; }
        if (tensionDrag >= 0 && IsMouseCaptured)
        {
            if ((here - pressAt).Length > 3 && points[tensionDrag].Shape.Split(' ')[0] is "exp" or "s") DragTension(tensionDrag, here);
            return;
        }

        if (dragging < 0 || !IsMouseCaptured) return;
        Point at = e.GetPosition(this);
        AutoPoint moved = new(BarAt(at.X), ValueAt(at.Y));
        points = [.. AutomationModel.Move(points, dragging, moved)];
        dragging = points.FindIndex(q => q.Bar == moved.Bar);
        chosen = dragging;
        Live?.Invoke((int)Math.Round(moved.Value));
        Update();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        longPress?.Stop();
        longPress = null;
        if (tensionDrag >= 0)
        {
            bool moved = (e.GetPosition(this) - pressAt).Length > 3;
            tensionDrag = -1;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!moved) AddAt(pressAt);
            return;
        }

        dragging = -1;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseRightButtonDown(e);
        Focus();
        int segment = SegmentAt(e.GetPosition(this));
        if (segment < 0) return;
        OpenShapeMenu(segment);
        e.Handled = true;
    }

    // the curve follows the mouse: the tension that puts the segment where the mouse is
    private void DragTension(int index, Point at)
    {
        string[] words = points[index].Shape.Split(' ', 2);
        AutoPoint a = points[index], b = points[index + 1];
        double bar = 1 + ((at.X - Left) / (W - Left - Right) * (bars - 1));
        double fraction = (bar - a.Bar) / Math.Max(1e-9, b.Bar - a.Bar);
        double wanted = AutomationModel.PartOfValue(range, ValueAt(at.Y));
        double from = AutomationModel.PartOfValue(range, a.Value), to = AutomationModel.PartOfValue(range, b.Value);
        double share = Math.Abs(to - from) < 1e-9 ? 0.5 : (wanted - from) / (to - from);
        int tension = AutomationModel.TensionFor(words[0], fraction, share);
        SetShape(index, words[0] + " " + tension.ToString(CultureInfo.InvariantCulture));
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
            case Key.Apps: OpenShapeMenu(chosen); break;
            case Key.F10 when big: OpenShapeMenu(chosen); break;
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
        Brush back = Themed("Back", EffectPlot.Paint(0x1E, 0x1E, 0x22)), lineBrush = Themed("Line", EffectPlot.Paint(0x3F, 0x3F, 0x46));
        Pen grid = new(lineBrush, 1), strongGrid = new(new SolidColorBrush(Themed("Muted", EffectPlot.Paint(0x9D, 0x9D, 0x9D)) is SolidColorBrush m ? m.Color : Colors.Gray) { Opacity = 0.45 }, 1);
        Brush label = Themed("Muted", EffectPlot.Paint(0x9D, 0x9D, 0x9D));
        drawingContext.DrawRoundedRectangle(back, null, new Rect(Left, Top, W - Left - Right, H - Bottom - Top), 6, 6);
        int step = new[] { 1, 2, 4, 8, 16 }.FirstOrDefault(s => s * ((W - Left - Right) / (bars - 1)) >= 34, 32);
        for (int bar = 1; bar <= bars; bar++)
        {
            bool strong = (bar - 1) % step == 0;
            drawingContext.DrawLine(strong ? strongGrid : grid, new Point(XOf(bar), Top), new Point(XOf(bar), H - Bottom));
            if (strong) drawingContext.DrawText(Text(bar.ToString(CultureInfo.InvariantCulture), face, label, dpi), new Point(XOf(bar) - 4, H - 18));
        }

        foreach (double v in Ticks())
        {
            drawingContext.DrawLine(grid, new Point(Left, YOf(v)), new Point(W - Right, YOf(v)));
            drawingContext.DrawText(Text(Short(v, range.Unit, !range.Log), face, label, dpi), new Point(4, YOf(v) - 7));
        }

        if (range.Log && range.Unit.Length > 0) drawingContext.DrawText(Text(range.Unit, face, label, dpi), new Point(4, H - 18));

        Pen line = new(EffectPlot.Paint(0x2D, 0xE2, 0xFF), 2);
        Point previous = new(Left, YOf(points[0].Value));
        List<Point> path = [previous];
        for (int s = 0; s < points.Count; s++)
        {
            AutoPoint p = points[s];
            Point here = new(XOf(p.Bar), YOf(p.Value));
            drawingContext.DrawLine(line, previous, here);
            previous = here;
            path.Add(here);
            if (s + 1 >= points.Count || p.Shape.Length == 0) continue;
            // a shaped segment: the points the shape is written out as
            foreach ((double bar, double value) in AutomationModel.SegmentPath(points, s).Skip(1))
            {
                Point next = new(XOf(bar), YOf(value));
                drawingContext.DrawLine(line, previous, next);
                previous = next;
                path.Add(next);
            }
        }

        drawingContext.DrawLine(line, previous, new Point(W - Right, previous.Y));
        for (int i = 0; i < points.Count; i++)
        {
            Brush fill = i == chosen && ShotFocus.Shows(this) ? EffectPlot.Paint(0xFF, 0x4F, 0xD8) : EffectPlot.Paint(0x2D, 0xE2, 0xFF);
            drawingContext.DrawEllipse(fill, new Pen(back, 1.5), new Point(XOf(points[i].Bar), YOf(points[i].Value)), 6, 6);
        }

        if (chosen >= 0 && chosen < points.Count)
        {
            AutoPoint p = points[chosen];
            double shown = Math.Clamp(p.Value, range.Min, range.Max);   // the axis starts at the range: the label says what the engine uses
            FormattedText ft = Text($"bar {p.Bar.ToString("0.##", CultureInfo.InvariantCulture)} · {Short(shown, range.Unit)}", face, Themed("Text", EffectPlot.Paint(0xF1, 0xF1, 0xF1)), dpi);
            Rect Dot(int i) => i == chosen ? Rect.Empty : new Rect(XOf(points[i].Bar) - 7, YOf(points[i].Value) - 7, 14, 14);
            Rect box = LabelBox(new Point(XOf(p.Bar), YOf(p.Value)), ft.Width + 10, ft.Height + 4, path, Dot, points.Count);
            drawingContext.DrawRoundedRectangle(new SolidColorBrush(back is SolidColorBrush b ? b.Color : Colors.Black) { Opacity = 0.88 }, new Pen(lineBrush, 1), box, 3, 3);
            drawingContext.DrawText(ft, new Point(box.X + 5, box.Y + 2));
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

    private Brush Themed(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    // the place for the label of the chosen point: right or left, above or below, the first that stays inside the plot and off the curve and the other points
    private Rect LabelBox(Point at, double w, double h, List<Point> path, Func<int, Rect> others, int count)
    {
        Rect plot = new(Left, Top, W - Left - Right, H - Bottom - Top);
        Rect[] tries = [new(at.X + 10, at.Y - h - 8, w, h), new(at.X + 10, at.Y + 8, w, h), new(at.X - 10 - w, at.Y - h - 8, w, h), new(at.X - 10 - w, at.Y + 8, w, h)];
        bool Free(Rect r) => plot.Contains(r) && !OnCurve(path, new Rect(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6))
            && Enumerable.Range(0, count).All(i => others(i) is { IsEmpty: true } || !others(i).IntersectsWith(r));
        foreach (Rect r in tries) if (Free(r)) return r;
        Rect first = tries[0];
        return new Rect(Math.Clamp(first.X, plot.Left, Math.Max(plot.Left, plot.Right - w)), Math.Clamp(first.Y, plot.Top, Math.Max(plot.Top, plot.Bottom - h)), w, h);
    }

    private static bool OnCurve(List<Point> path, Rect r)
    {
        for (int i = 1; i < path.Count; i++)
        {
            for (int k = 0; k <= 12; k++)
            {
                if (r.Contains(new Point(path[i - 1].X + ((path[i].X - path[i - 1].X) * k / 12), path[i - 1].Y + ((path[i].Y - path[i - 1].Y) * k / 12)))) return true;
            }
        }

        return false;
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
