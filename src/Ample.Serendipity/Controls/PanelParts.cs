using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.Controls;

/// <summary>The head of a section: its name, a line to the edge, acts at the right and, when it has them, a switch for its advanced choices, which open in place.</summary>
public sealed class SectionHead : StackPanel
{
    private readonly StackPanel acts = new() { Orientation = Orientation.Horizontal };
    private readonly UIElement? advanced;
    private readonly ToggleButton? more;

    /// <summary>Initializes a new instance of the <see cref="SectionHead"/> class.</summary>
    /// <param name="title">The name, as it is written (never in capitals: it can be the name of a block).</param>
    /// <param name="advanced">What the Advanced switch opens under the head, or null.</param>
    public SectionHead(string title, UIElement? advanced = null)
    {
        this.advanced = advanced;
        Margin = new Thickness(0, 12, 0, 4);
        DockPanel row = new() { MinHeight = 22 };
        TextBlock name = NeonParts.Label(title, "Text", 12, bold: true);
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(acts, Dock.Right);
        NeonParts.OnLines(name);   // a long name takes a second line; the acts keep their place
        Rectangle line = new() { Height = 1, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(Shape.FillProperty, "Line");
        row.Children.Add(acts);   // first, so it has its width before the name
        row.Children.Add(name);
        row.Children.Add(line);
        Children.Add(row);
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level2);
        if (advanced is null) return;
        more = new ToggleButton { Content = "Advanced", Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(4, 0, 0, 0) };
        AutomationProperties.SetName(more, "Advanced, " + title);
        more.Checked += (_, _) => Open(true);
        more.Unchecked += (_, _) => Open(false);
        acts.Children.Add(more);
        advanced.Visibility = Visibility.Collapsed;
        Children.Add(advanced);
    }

    /// <summary>Raised when the advanced choices were opened or closed (the panel remembers it).</summary>
    public event Action<bool>? OpenChanged;

    /// <summary>Gets or sets a value indicating whether the advanced choices are open.</summary>
    public bool IsOpen
    {
        get => more?.IsChecked == true;
        set
        {
            if (more is not null) more.IsChecked = value;
        }
    }

    /// <summary>Adds an act at the right, before Advanced.</summary>
    /// <param name="act">The button.</param>
    public void Add(UIElement act) => acts.Children.Insert(more is null ? acts.Children.Count : acts.Children.Count - 1, act);

    private void Open(bool open)
    {
        advanced!.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OpenChanged?.Invoke(open);
    }
}

/// <summary>A label and its control on one line; the labels of a panel stand in one column.</summary>
public sealed class FieldRow : DockPanel
{
    /// <summary>The width of the column of labels.</summary>
    public const double LabelWidth = 112;

    /// <summary>Initializes a new instance of the <see cref="FieldRow"/> class.</summary>
    /// <param name="label">The label.</param>
    /// <param name="control">The control; it takes the label as its automation name when it has none.</param>
    /// <param name="tip">The tooltip of both, or null.</param>
    public FieldRow(string label, UIElement control, string? tip = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        MinHeight = 24;
        Margin = new Thickness(0, 2, 0, 2);
        TextBlock name = NeonParts.Label(label, "Text", 12);
        (name.MinWidth, name.Margin, name.TextTrimming, name.ToolTip) = (LabelWidth, new Thickness(0, 0, 8, 0), TextTrimming.None, tip);
        SetDock(name, Dock.Left);
        Children.Add(name);
        if (control is FrameworkElement element)
        {
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.VerticalAlignment = VerticalAlignment.Center;
            element.ToolTip ??= tip;
        }

        if (AutomationProperties.GetName(control).Length == 0) AutomationProperties.SetName(control, label);
        Children.Add(control);
    }
}

/// <summary>Fields that belong together, beside each other while there is room. What begins a line stands in the column of labels, so all lines have one left edge.</summary>
public sealed class FieldLine : WrapPanel
{
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        double at = 0;
        foreach (FieldRow field in InternalChildren.OfType<FieldRow>())
        {
            Give(field, 0);
            field.Measure(constraint);
            if (at == 0 || at + field.DesiredSize.Width > constraint.Width)
            {
                at = 0;
                Give(field, FieldRow.LabelWidth);
                field.Measure(constraint);
            }

            at += field.DesiredSize.Width;
        }

        return base.MeasureOverride(constraint);

        // the row is told too: it is measured here and now, else its label asks for a new layout after this one, and that never ends
        static void Give(FieldRow field, double width)
        {
            ((TextBlock)field.Children[0]).MinWidth = width;
            field.InvalidateMeasure();
        }
    }
}

/// <summary>The values a <see cref="UnitField"/> takes.</summary>
/// <param name="Min">The lowest.</param>
/// <param name="Max">The highest.</param>
/// <param name="Unit">The unit (ms, %, st, bars), or an empty text.</param>
/// <param name="Decimals">The digits after the point; 0 for whole numbers.</param>
/// <param name="Step">What an arrow key adds.</param>
public sealed record UnitRange(double Min, double Max, string Unit, int Decimals = 0, double Step = 1);

/// <summary>
/// A number with its unit in one box, by the entry rules of AMPLE (<see cref="OptionEntry"/>): Enter writes a valid value and refuses another with the reason, Esc
/// and leaving put the last value back. The up and down keys step.
/// </summary>
public sealed class UnitField : AutomationValueBox
{
    private readonly UnitRange range;
    private readonly OptionEntry entry;
    private double value;

    /// <summary>Initializes a new instance of the <see cref="UnitField"/> class.</summary>
    /// <param name="name">The automation name.</param>
    /// <param name="range">The values it takes.</param>
    /// <param name="value">The value.</param>
    public UnitField(string name, UnitRange range, double value)
    {
        this.range = range ?? throw new ArgumentNullException(nameof(range));
        this.value = Held(value);
        SetResourceReference(StyleProperty, typeof(TextBox));
        MinWidth = 64;
        MinHeight = 22;
        VerticalContentAlignment = VerticalAlignment.Center;
        Text = Shown(this.value);
        AutomationProperties.SetName(this, name);
        ToolTip = string.Create(CultureInfo.InvariantCulture, $"{range.Min:0.###} to {range.Max:0.###} {range.Unit}").TrimEnd();
        OptionLimits limits = new("number", range.Min, range.Max, Whole: range.Decimals == 0, Unit: range.Unit.Length > 0 ? range.Unit : null);
        entry = new OptionEntry(limits, Text, tightPercent: false);
        OptionEntryBox.Attach(this, entry, Written, inlineError: error => Error = error);
        PreviewKeyDown += Stepped;
    }

    /// <summary>Raised when the person wrote another value.</summary>
    public event Action<double>? Changed;

    /// <summary>Gets why the text in the box was refused, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets or sets the value; setting it raises nothing.</summary>
    public double Value
    {
        get => value;
        set
        {
            this.value = Held(value);
            Text = Shown(this.value);
            entry.Wrote(Text);
        }
    }

    private double Held(double number) => Math.Round(Math.Clamp(double.IsFinite(number) ? number : range.Min, range.Min, range.Max), range.Decimals);

    private string Shown(double number) => (number.ToString("F" + range.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + " " + range.Unit).TrimEnd();

    private void Written(string text)
    {
        string bare = range.Unit.Length > 0 ? UnitValues.Bare(text, range.Unit) : text;
        if (double.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) Take(number);
    }

    private void Stepped(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        Take(value + (e.Key == Key.Up ? range.Step : -range.Step));
    }

    private void Take(double number)
    {
        double before = value;
        Value = number;
        if (value != before) Changed?.Invoke(value);
    }
}

/// <summary>One choice of a <see cref="SegmentedChoice"/>.</summary>
/// <param name="Text">The word on it.</param>
/// <param name="Tip">Its tooltip, or null.</param>
public sealed record Segment(string Text, string? Tip = null);

/// <summary>Two to five choices side by side, of which one is on: all of them are read at once, where a list would hide them. The left and right keys choose.</summary>
public sealed class SegmentedChoice : UniformGrid
{
    private readonly List<RadioButton> buttons = [];
    private bool setting;

    /// <summary>Initializes a new instance of the <see cref="SegmentedChoice"/> class.</summary>
    /// <param name="name">The automation name of the group.</param>
    /// <param name="segments">The choices.</param>
    /// <param name="selected">The one that is on, or -1.</param>
    public SegmentedChoice(string name, IReadOnlyList<Segment> segments, int selected)
    {
        ArgumentNullException.ThrowIfNull(segments);
        Rows = 1;
        HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(this, name);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        for (int i = 0; i < segments.Count; i++)
        {
            int at = i;
            RadioButton button = new() { Content = segments[i].Text, ToolTip = segments[i].Tip, Padding = new Thickness(8, 1, 8, 1), MinHeight = 22, Margin = new Thickness(i == 0 ? 0 : -1, 0, 0, 0) };
            button.SetResourceReference(StyleProperty, typeof(ToggleButton));
            AutomationProperties.SetName(button, name + ": " + segments[i].Text);
            button.Checked += (_, _) =>
            {
                if (!setting) Chosen?.Invoke(at);
            };
            buttons.Add(button);
            Children.Add(button);
        }

        SelectedIndex = selected;
        PreviewKeyDown += Moved;
    }

    /// <summary>Side by side while every word fits, else one under the other: a choice is never cut off.</summary>
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        double widest = 0;
        foreach (RadioButton button in buttons)
        {
            button.Measure(new Size(double.PositiveInfinity, constraint.Height));
            widest = Math.Max(widest, button.DesiredSize.Width);
        }

        (int rows, int across) = widest * buttons.Count <= constraint.Width ? (1, buttons.Count) : (buttons.Count, 1);
        if (Rows != rows) Rows = rows;
        if (Columns != across) Columns = across;
        return base.MeasureOverride(constraint);
    }

    /// <summary>Raised when the person chose another one.</summary>
    public event Action<int>? Chosen;

    /// <summary>Gets or sets the choice that is on; setting it raises nothing.</summary>
    public int SelectedIndex
    {
        get => buttons.FindIndex(b => b.IsChecked == true);
        set
        {
            setting = true;
            try
            {
                for (int i = 0; i < buttons.Count; i++) buttons[i].IsChecked = i == value;
            }
            finally
            {
                setting = false;
            }
        }
    }

    private void Moved(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
        int to = Math.Clamp(SelectedIndex + (e.Key == Key.Right ? 1 : -1), 0, buttons.Count - 1);
        buttons[to].IsChecked = true;
        buttons[to].Focus();
    }
}

/// <summary>The sign on a <see cref="StateButton"/>.</summary>
public enum StateGlyph
{
    /// <summary>No sign.</summary>
    None,

    /// <summary>A dot: record.</summary>
    Record,

    /// <summary>A triangle: play.</summary>
    Play,

    /// <summary>Two bars: pause.</summary>
    Pause,

    /// <summary>A square: stop.</summary>
    Stop,

    /// <summary>An arrow that turns back: what was just played.</summary>
    Capture,

    /// <summary>A tick: keep.</summary>
    Keep,

    /// <summary>A cross: discard.</summary>
    Discard,

    /// <summary>A dot in a ring: MIDI Learn.</summary>
    Learn,
}

/// <summary>A button for an act with a state: a sign and a word that change together (Record becomes Stop with the time), lit while it runs.</summary>
public sealed class StateButton : Button
{
    private static readonly Dictionary<StateGlyph, string> Shapes = new()
    {
        [StateGlyph.Record] = "M5,0 A5,5 0 1 1 4.99,0 Z",
        [StateGlyph.Play] = "M1,0 L10,5 L1,10 Z",
        [StateGlyph.Pause] = "M1,0 H4 V10 H1 Z M6,0 H9 V10 H6 Z",
        [StateGlyph.Stop] = "M1,1 H9 V9 H1 Z",
        [StateGlyph.Capture] = "M0,4 L4,0 V3 H6 A3.5,3.5 0 0 1 6,10 H3 V8.4 H6 A1.9,1.9 0 0 0 6,4.6 H4 V8 Z",
        [StateGlyph.Keep] = "M0,5 L1.6,3.4 L4,5.8 L8.6,1 L10,2.5 L4,8.8 Z",
        [StateGlyph.Discard] = "M1.4,0 L5,3.6 L8.6,0 L10,1.4 L6.4,5 L10,8.6 L8.6,10 L5,6.4 L1.4,10 L0,8.6 L3.6,5 L0,1.4 Z",
        [StateGlyph.Learn] = "M5,0 A5,5 0 1 1 4.99,0 Z M5,1.5 A3.5,3.5 0 1 0 5.01,1.5 Z M5,3.4 A1.6,1.6 0 1 1 4.99,3.4 Z",
    };

    private readonly Path sign = new() { Width = 10, Height = 10, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock words = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private StateGlyph glyph;
    private bool primary;
    private bool lit;

    /// <summary>Initializes a new instance of the <see cref="StateButton"/> class.</summary>
    /// <param name="text">The word; it is the automation name too.</param>
    /// <param name="glyph">The sign.</param>
    public StateButton(string text, StateGlyph glyph)
    {
        SetResourceReference(StyleProperty, typeof(Button));
        Padding = new Thickness(9, 2, 9, 2);
        MinHeight = 24;
        DockPanel face = new();   // with less room than its words the button ends in three dots
        DockPanel.SetDock(sign, Dock.Left);
        face.Children.Add(sign);
        face.Children.Add(words);
        Content = face;
        Text = text;
        Glyph = glyph;
        Paint();
    }

    /// <summary>Gets or sets the word.</summary>
    public string Text
    {
        get => words.Text;
        set
        {
            words.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>Gets or sets the sign.</summary>
    public StateGlyph Glyph
    {
        get => glyph;
        set
        {
            glyph = value;
            sign.Visibility = value == StateGlyph.None ? Visibility.Collapsed : Visibility.Visible;
            if (Shapes.TryGetValue(value, out string? shape)) sign.Data = Geometry.Parse(shape);
            Paint();
        }
    }

    /// <summary>Gets or sets a value indicating whether this is the one main act of its panel.</summary>
    public bool IsPrimary
    {
        get => primary;
        set
        {
            primary = value;
            Paint();
        }
    }

    /// <summary>Gets or sets a value indicating whether what it started runs now.</summary>
    public bool IsLit
    {
        get => lit;
        set
        {
            lit = value;
            AutomationProperties.SetItemStatus(this, value ? "on" : string.Empty);
            Paint();
        }
    }

    // a take that runs is filled red with a dark word; the main act is a frame in the accent: the words of the others keep their contrast in every theme
    private void Paint()
    {
        bool onRed = lit && glyph is (StateGlyph.Record or StateGlyph.Stop);
        SetResourceReference(BackgroundProperty, onRed ? "Error" : lit ? "Selection" : "Field");
        SetResourceReference(BorderBrushProperty, primary || lit ? "Accent" : "Line");
        SetResourceReference(ForegroundProperty, onRed ? "Back" : "Text");
        sign.SetResourceReference(Shape.FillProperty, onRed ? "Back" : glyph == StateGlyph.Record ? "Error" : "Text");
    }
}

/// <summary>What an <see cref="InlineMessage"/> is about.</summary>
public enum MessageKind
{
    /// <summary>A fact.</summary>
    Info,

    /// <summary>Something was done.</summary>
    Done,

    /// <summary>Something does not work as asked, the rest does.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>A message at the place it is about: a sign, what is wrong and what to do, with one act. It takes no room while there is nothing to say.</summary>
public sealed class InlineMessage : DockPanel
{
    private readonly TextBlock sign = NeonParts.Label(string.Empty, "Muted", 12, bold: true);
    private readonly PathTextBlock words = NeonParts.PathLabel(string.Empty, "Text", 12);
    private readonly Button button = NeonParts.Small(string.Empty, string.Empty, string.Empty);
    private readonly Button cross = NeonParts.Small("×", "Close the message", "Close");
    private readonly DispatcherTimer timer = new();
    private Action? act;

    /// <summary>Initializes a new instance of the <see cref="InlineMessage"/> class.</summary>
    public InlineMessage()
    {
        Margin = new Thickness(0, 4, 0, 4);
        HorizontalAlignment = HorizontalAlignment.Left;   // the button stands right after the words, not at the far edge of a wide panel
        Visibility = Visibility.Collapsed;
        (sign.Margin, button.Margin) = (new Thickness(0, 0, 8, 0), new Thickness(8, 0, 0, 0));
        NeonParts.OnLines(words);
        NeonParts.OnLines(sign);   // level with the first line
        sign.VerticalAlignment = VerticalAlignment.Top;
        SetDock(sign, Dock.Left);
        SetDock(button, Dock.Right);
        SetDock(cross, Dock.Right);
        cross.Visibility = Visibility.Collapsed;
        cross.Margin = new Thickness(4, 0, 0, 0);
        cross.Click += (_, _) =>
        {
            Clear();
            Dismissed?.Invoke();
        };
        Children.Add(sign);
        Children.Add(cross);
        Children.Add(button);
        Children.Add(words);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        button.Click += (_, _) =>
        {
            Action? done = act;
            Clear();
            done?.Invoke();
        };
        timer.Tick += (_, _) => Clear();
    }

    /// <summary>Raised when the person closed the message with its cross.</summary>
    public event Action? Dismissed;

    /// <summary>Gets or sets a value indicating whether the message has a cross that closes it.</summary>
    public bool CanDismiss
    {
        get => cross.Visibility == Visibility.Visible;
        set => cross.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gets what it is about.</summary>
    public MessageKind Kind { get; private set; }

    /// <summary>Gets the text, empty while nothing is said.</summary>
    public string Text => Visibility == Visibility.Visible ? words.Text : string.Empty;

    /// <summary>Says something; it takes the place of what was said.</summary>
    /// <param name="kind">What it is about.</param>
    /// <param name="text">What, where and what to do.</param>
    /// <param name="action">The word on the button, or null for no button.</param>
    /// <param name="run">What the button does; the message goes first.</param>
    /// <param name="until">How long it stays, or null until <see cref="Clear"/>.</param>
    public void Show(MessageKind kind, string text, string? action = null, Action? run = null, TimeSpan? until = null)
    {
        timer.Stop();
        Kind = kind;
        words.Text = text;
        (sign.Text, string brush) = kind switch
        {
            MessageKind.Done => ("✓", "StatusGood"),
            MessageKind.Warning => ("⚠", "Warning"),
            MessageKind.Error => ("✕", "Error"),
            _ => ("i", "Muted"),
        };
        sign.SetResourceReference(TextBlock.ForegroundProperty, brush);
        act = run;
        button.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        button.Content = action;
        button.ToolTip = null;
        AutomationProperties.SetName(button, action ?? string.Empty);
        AutomationProperties.SetName(this, kind is MessageKind.Info or MessageKind.Done ? text : kind + ": " + text);
        Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (until is not { } time) return;
        timer.Interval = time;
        timer.Start();
    }

    /// <summary>Says nothing any more.</summary>
    public void Clear()
    {
        timer.Stop();
        act = null;
        Visibility = Visibility.Collapsed;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}

/// <summary>A table with a head line and columns that can be made wider; only the rows in view are drawn, so thousands of rows cost nothing.</summary>
public sealed class DataTable : ListView
{
    /// <summary>The narrowest a column gets.</summary>
    public const double SmallestColumn = 32;

    private readonly GridView columns = new() { AllowsColumnReorder = false };

    /// <summary>Initializes a new instance of the <see cref="DataTable"/> class.</summary>
    /// <param name="name">The automation name.</param>
    public DataTable(string name)
    {
        SetResourceReference(StyleProperty, typeof(ListView));
        View = columns;
        BorderThickness = new Thickness(0);
        AutomationProperties.SetName(this, name);
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(this, true);
    }

    /// <summary>Adds a column.</summary>
    /// <param name="head">Its head.</param>
    /// <param name="path">The property of a row it shows.</param>
    /// <param name="width">Its width.</param>
    /// <param name="number">Whether it holds numbers: at the right, in a font with digits of one width.</param>
    public void AddColumn(string head, string path, double width, bool number = false)
    {
        FrameworkElementFactory text = new(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneWay });
        text.SetBinding(ToolTipProperty, new Binding(path) { Mode = BindingMode.OneWay });   // a cell that is cut off is read in its tooltip
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        if (number)
        {
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
        }

        GridViewColumn column = new() { Header = head, Width = Math.Max(SmallestColumn, width), CellTemplate = new DataTemplate { VisualTree = text } };
        ((System.ComponentModel.INotifyPropertyChanged)column).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GridViewColumn.Width) && column.Width < SmallestColumn) column.Width = SmallestColumn;
        };
        columns.Columns.Add(column);
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        HideCorner(this);
        if (stretched is not var (at, least) || !sizeInfo.WidthChanged) return;
        columns.Columns[at].Width = StretchWidth(ActualWidth, Widths().Where((_, i) => i != at).Sum(), least);
    }

    private (int Column, double Least)? stretched;

    /// <summary>Lets one column take the room the others leave, at every new width of the table.</summary>
    /// <param name="column">The column, 0 for the first.</param>
    /// <param name="least">The narrowest it gets.</param>
    public void Stretch(int column, double least) => stretched = (column, least);

    /// <summary>The width of the column that takes the room: what the others and the scroll bar leave, and never under the least.</summary>
    /// <param name="table">The width of the table.</param>
    /// <param name="others">The widths of the other columns together.</param>
    /// <param name="least">The narrowest.</param>
    /// <returns>The width.</returns>
    internal static double StretchWidth(double table, double others, double least) => Math.Max(least, table - others - SystemParameters.VerticalScrollBarWidth - 8);

    // the template of Windows draws two white lines in the corner between the scroll bars, in every theme
    private static void HideCorner(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(at, i);
            if (child is Rectangle { Fill: SolidColorBrush { Color: var colour } } line && colour == Colors.White && (line.Width is 1 || line.Height is 1)) line.Fill = Brushes.Transparent;
            else if (child is not ItemsPresenter) HideCorner(child);
        }
    }

    /// <summary>Gets the widths of the columns, for the settings.</summary>
    /// <returns>The widths.</returns>
    public IReadOnlyList<double> Widths() => [.. columns.Columns.Select(c => c.Width)];

    /// <summary>Puts widths of the settings back; what is no width of a column is left out.</summary>
    /// <param name="widths">The widths, or null.</param>
    public void UseWidths(IReadOnlyList<double>? widths)
    {
        if (widths is null) return;
        for (int i = 0; i < Math.Min(widths.Count, columns.Columns.Count); i++)
        {
            if (double.IsFinite(widths[i])) columns.Columns[i].Width = Math.Clamp(widths[i], SmallestColumn, 2000);
        }
    }
}
