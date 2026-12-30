using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A drawn part of the history views; its colours are theme keys, so a switch of the theme draws it again.</summary>
public abstract class HistoryDrawing : FrameworkElement
{
    private static readonly DependencyProperty TextProperty = Colour("TextBrush");
    private static readonly DependencyProperty MutedProperty = Colour("MutedBrush");
    private static readonly DependencyProperty LineProperty = Colour("LineBrush");
    private static readonly DependencyProperty BranchProperty = Colour("BranchBrush");
    private static readonly DependencyProperty StudioProperty = Colour("StudioBrush");

    /// <summary>Initializes a new instance of the <see cref="HistoryDrawing"/> class.</summary>
    protected HistoryDrawing()
    {
        SetResourceReference(TextProperty, "Text");
        SetResourceReference(MutedProperty, "Muted");
        SetResourceReference(LineProperty, "Line");
        SetResourceReference(BranchProperty, "Accent");
        SetResourceReference(StudioProperty, "Warning");
    }

    /// <summary>Gets the colour of text.</summary>
    protected Brush Text => (Brush)GetValue(TextProperty);

    /// <summary>Gets the colour of text beside it.</summary>
    protected Brush Muted => (Brush)GetValue(MutedProperty);

    /// <summary>Gets the colour of lines and of dropped branches.</summary>
    protected Brush Line => (Brush)GetValue(LineProperty);

    /// <summary>Gets the colour of a branch and of what is chosen.</summary>
    protected Brush Branch => (Brush)GetValue(BranchProperty);

    /// <summary>Gets the colour of studio.</summary>
    protected Brush Studio => (Brush)GetValue(StudioProperty);

    /// <summary>Gets the colour of a branch by its name.</summary>
    /// <param name="branch">The branch.</param>
    /// <returns>The colour.</returns>
    protected Brush Of(string? branch) => branch switch { "studio" => Studio, null or "" => Muted, _ => Branch };

    /// <summary>Draws a text.</summary>
    /// <param name="context">The drawing.</param>
    /// <param name="text">The text.</param>
    /// <param name="size">The font size.</param>
    /// <param name="brush">The colour.</param>
    /// <param name="at">The left end of its base line.</param>
    /// <param name="room">How wide it may be; longer text ends with an ellipsis.</param>
    /// <returns>Where it stands.</returns>
    protected Rect Write(DrawingContext context, string text, double size, Brush brush, Point at, double room = double.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(context);
        FormattedText shown = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (double.IsFinite(room)) (shown.MaxTextWidth, shown.MaxLineCount, shown.Trimming) = (room, 1, TextTrimming.CharacterEllipsis);
        Point corner = new(at.X, at.Y - shown.Baseline);
        context.DrawText(shown, corner);
        return new Rect(corner, new Size(shown.Width, shown.Height));
    }

    /// <summary>Draws a curve that leaves and arrives level (or upright, in the list).</summary>
    /// <param name="context">The drawing.</param>
    /// <param name="pen">The pen.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The end.</param>
    /// <param name="upright">Whether it leaves and arrives upright.</param>
    protected static void Curve(DrawingContext context, Pen pen, Point from, Point to, bool upright)
    {
        ArgumentNullException.ThrowIfNull(context);
        Point a = upright ? new Point(from.X, (from.Y + to.Y) / 2) : new Point((from.X + to.X) / 2, from.Y);
        Point b = upright ? new Point(to.X, (from.Y + to.Y) / 2) : new Point((from.X + to.X) / 2, to.Y);
        StreamGeometry path = new();
        using (StreamGeometryContext draw = path.Open())
        {
            draw.BeginFigure(from, isFilled: false, isClosed: false);
            draw.BezierTo(a, b, to, isStroked: true, isSmoothJoin: true);
        }

        path.Freeze();
        context.DrawGeometry(null, pen, path);
    }

    private static DependencyProperty Colour(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(HistoryDrawing), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>One place of the history graph: a revision with its marks and the lines to the next place. The graph sets the places side by side, the list below each other.</summary>
public sealed class RevisionCell : HistoryDrawing
{
    /// <summary>The width of a place in the graph.</summary>
    public const double Step = 56;

    /// <summary>The room after the last place of the graph: its label is wider than a place.</summary>
    public const double End = 90;

    /// <summary>The height of a lane in the graph.</summary>
    public const double LaneHeight = 74;

    /// <summary>The room above the first lane of the graph.</summary>
    public const double Top = 60;

    /// <summary>The height of a place in the list.</summary>
    public const double RowHeight = 44;

    /// <summary>The width of a lane in the list.</summary>
    public const double LaneWidth = 18;

    /// <summary>Whether the revision is chosen.</summary>
    public static readonly DependencyProperty ChosenProperty = DependencyProperty.Register(
        nameof(Chosen), typeof(bool), typeof(RevisionCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The revision.</summary>
    public static readonly DependencyProperty SlotProperty = DependencyProperty.Register(
        nameof(Slot), typeof(GraphSlot), typeof(RevisionCell), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether the place is a row of the list.</summary>
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(bool), typeof(RevisionCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What the view shows around the places (the ids, the revision that is looked at).</summary>
    public static readonly DependencyProperty MarksProperty = DependencyProperty.Register(
        nameof(Marks), typeof(RevisionMarks), typeof(RevisionCell), new FrameworkPropertyMetadata(RevisionMarks.None, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Gets or sets a value indicating whether the revision is chosen.</summary>
    public bool Chosen
    {
        get => (bool)GetValue(ChosenProperty);
        set => SetValue(ChosenProperty, value);
    }

    /// <summary>Gets or sets the revision.</summary>
    public GraphSlot? Slot
    {
        get => (GraphSlot?)GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the place is a row of the list.</summary>
    public bool Row
    {
        get => (bool)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    /// <summary>Gets or sets what the view shows around the places.</summary>
    public RevisionMarks Marks
    {
        get => (RevisionMarks)GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    /// <summary>Makes the template of a place.</summary>
    /// <param name="row">Whether it is a row of the list.</param>
    /// <param name="lanes">How many lanes there are.</param>
    /// <param name="marks">What the view shows around the places.</param>
    /// <returns>The template.</returns>
    internal static DataTemplate Template(bool row, int lanes, RevisionMarks marks)
    {
        FrameworkElementFactory cell = new(typeof(RevisionCell), "Cell");
        cell.SetBinding(SlotProperty, new Binding());
        cell.SetBinding(ChosenProperty, new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) });
        cell.SetValue(RowProperty, row);
        cell.SetValue(MarksProperty, marks);
        cell.SetValue(WidthProperty, row ? Math.Max(46, (lanes * LaneWidth) + 20) : Step);
        cell.SetValue(HeightProperty, row ? RowHeight : Top + (lanes * LaneHeight));
        if (!row)
        {
            cell.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);   // the names of the branches beside the graph count from the top too
            DataTemplate place = new() { VisualTree = cell };
            DataTrigger last = new() { Binding = new Binding(nameof(GraphSlot.Last)), Value = true };
            last.Setters.Add(new Setter(WidthProperty, Step + End, "Cell"));
            place.Triggers.Add(last);
            return place;
        }

        FrameworkElementFactory line = new(typeof(DockPanel));
        line.AppendChild(cell);
        FrameworkElementFactory texts = new(typeof(StackPanel));
        texts.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        texts.AppendChild(TextOf("Node.Message", 12.5, "Text"));
        texts.AppendChild(TextOf(nameof(GraphSlot.Meta), 11, "Muted"));
        line.AppendChild(texts);
        return new DataTemplate { VisualTree = line };
    }

    /// <inheritdoc/>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, (hitTestParameters ?? throw new ArgumentNullException(nameof(hitTestParameters))).HitPoint);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Slot is not { } slot) return;
        foreach (RevisionLink link in slot.Links)
        {
            Pen pen = new(Row || link.Merge ? Of(link.Branch) : Line, link.Merge ? 1.2 : 2);
            if (link.Dashed) pen.DashStyle = new DashStyle([2, 2], 0);
            pen.Freeze();
            Point from = Place(link.From), to = Place(link.To);
            if (Row) to.Y += RowHeight;
            else to.X += Step;
            Curve(drawingContext, pen, from, to, Row);   // it may run past the place, into the next one
        }

        Point dot = Place(slot.Lane);
        double size = (Row ? 5 : 9) * (slot.Automatic ? 0.6 : 1);
        drawingContext.PushOpacity(slot.Dropped ? 0.6 : 1);
        drawingContext.DrawEllipse(slot.Dropped ? Line : Of(slot.Branch), null, dot, size, size);
        drawingContext.Pop();
        if (Chosen) Ring(drawingContext, dot, size + 3, Branch, dashed: true);
        if (slot.Here) Ring(drawingContext, dot, size + (Row ? 5 : 6), Text, dashed: false);
        if (Marks.LookAt == slot.Node.NodeId) Ring(drawingContext, dot, size + (Row ? 5 : 9), Studio, dashed: false);
        if (!Row) Labels(drawingContext, slot, dot);
    }

    private static FrameworkElementFactory TextOf(string path, double size, string brush)
    {
        FrameworkElementFactory text = new(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        text.SetValue(TextBlock.FontSizeProperty, size);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return text;
    }

    private Point Place(int lane) => Row ? new Point(18 + (lane * LaneWidth), RowHeight / 2) : new Point(Step / 2, Top + (lane * LaneHeight));

    private static void Ring(DrawingContext context, Point at, double radius, Brush brush, bool dashed)
    {
        Pen pen = new(brush, 2);
        if (dashed) pen.DashStyle = new DashStyle([1.5, 1], 0);
        pen.Freeze();
        context.DrawEllipse(null, pen, at, radius, radius);
    }

    // inside the dot: beside it there is a text of this checkpoint or of the one before
    private void Star(DrawingContext context, Point dot, Brush on)
    {
        Color back = (on as SolidColorBrush)?.Color ?? Colors.Black;
        bool light = (0.299 * back.R) + (0.587 * back.G) + (0.114 * back.B) > 140;
        FormattedText star = new(
            "★", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"), 11, light ? Brushes.Black : Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawText(star, new Point(dot.X - (star.Width / 2), dot.Y - (star.Height / 2)));
    }

    /// <summary>Gets the texts that were drawn last, with their places.</summary>
    internal List<(string Text, Rect At)> Texts { get; } = [];

    private void Labels(DrawingContext context, GraphSlot slot, Point dot)
    {
        const double Room = (2 * Step) - 6;   // the next label at this height is two dots on
        Texts.Clear();
        void Put(string text, double size, Brush brush, Point at, double room) => Texts.Add((text, Write(context, text, size, brush, at, room)));
        if (slot.Studio) Star(context, dot, Of(slot.Branch));
        if (slot.Node.ReduxRef is { } record) Put(record, 9, Branch, new Point(dot.X + (slot.Here ? 18 : 10), dot.Y - 10), Step - 10);   // beside the ring of the open revision
        // the id stands with the labels of its own dot: on the other side it would lie over the label of the dot before it
        if (Marks.Ids) Put(HistoryModel.ShortId(slot.Node.NodeId), 9, Muted, new Point(dot.X - 8, LabelTop(slot, dot, slot.Labels.Count)), Room);
        for (int i = 0; i < slot.Labels.Count; i++)
        {
            Put(slot.Labels[i], 10, i == 0 ? Muted : Text, new Point(dot.X - 8, LabelTop(slot, dot, i)), Room);
        }
    }

    // the labels go away from the dot: up for one that has them above, down for the others
    private static double LabelTop(GraphSlot slot, Point dot, int index) => slot.Above ? dot.Y - 24 - (index * 12) : dot.Y + 27 + (index * 12);
}

/// <summary>What a history view shows around its places.</summary>
/// <param name="Ids">Whether the ids are drawn (the advanced view).</param>
/// <param name="LookAt">The revision that is looked at read-only, or null.</param>
public sealed record RevisionMarks(bool Ids, string? LookAt)
{
    /// <summary>Gets the marks of a view that shows nothing extra.</summary>
    public static RevisionMarks None { get; } = new(false, null);
}

/// <summary>The lines between the boxes of the Branches tab.</summary>
public sealed class BranchLines : HistoryDrawing
{
    private BranchTree? tree;

    /// <summary>Shows the lines of a tree.</summary>
    /// <param name="shown">The tree.</param>
    public void Show(BranchTree shown)
    {
        tree = shown ?? throw new ArgumentNullException(nameof(shown));
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (tree is null) return;
        Pen plain = new(Line, 2), path = new(Branch, 3);
        plain.Freeze();
        path.Freeze();
        foreach (BranchBox box in tree.Boxes.Where(b => b.Parent is not null).OrderBy(b => b.OnPath))   // the path to the chosen branch lies on top
        {
            BranchBox from = tree.Box(box.Parent)!;
            double middle = BranchTree.BoxHeight / 2;
            Curve(drawingContext, box.OnPath ? path : plain, new Point(from.X + BranchTree.BoxWidth, from.Y + middle), new Point(box.X, box.Y + middle), upright: false);
        }
    }
}

/// <summary>The lists of the history views: plain containers that draw their own choice, with a name for a screen reader.</summary>
internal static class HistoryLists
{
    /// <summary>Runs something when a toggle changes, however it is changed: a screen reader and UI Automation switch it without a click.</summary>
    /// <param name="toggle">The toggle.</param>
    /// <param name="changed">What follows.</param>
    public static void OnToggled(ToggleButton toggle, Action changed)
    {
        toggle.Checked += (_, _) => changed();
        toggle.Unchecked += (_, _) => changed();
    }

    private const string Containers = """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ListBoxItem">
          <Setter Property="Padding" Value="0" />
          <Setter Property="FocusVisualStyle" Value="{x:Null}" />
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="ListBoxItem">
                <Border x:Name="Face" Background="Transparent" BorderThickness="1" BorderBrush="Transparent">
                  <ContentPresenter />
                </Border>
                <ControlTemplate.Triggers>
                  __ROW__
                  <Trigger Property="IsKeyboardFocused" Value="True">
                    <Setter TargetName="Face" Property="BorderBrush" Value="{DynamicResource Accent}" />
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """;

    private const string RowTriggers = """
        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Face" Property="Background" Value="{DynamicResource Hover}" /></Trigger>
        <Trigger Property="IsSelected" Value="True"><Setter TargetName="Face" Property="Background" Value="{DynamicResource Selection}" /></Trigger>
        """;

    /// <summary>Makes the style of the containers (a new one per view: a style belongs to the thread that made it).</summary>
    /// <param name="rows">Whether they are rows, which show a hover and the choice with a background.</param>
    /// <returns>The style.</returns>
    public static Style Style(bool rows) => (Style)XamlReader.Parse(Containers.Replace("__ROW__", rows ? RowTriggers : string.Empty, StringComparison.Ordinal));

    /// <summary>Makes a list without a face of its own.</summary>
    /// <param name="name">Its name for a screen reader.</param>
    /// <param name="rows">Whether its items are rows.</param>
    /// <returns>The list.</returns>
    public static ListBox Make(string name, bool rows)
    {
        ListBox list = new() { BorderThickness = new Thickness(0), Padding = new Thickness(0), Background = Brushes.Transparent, ItemContainerStyle = Style(rows) };
        AutomationProperties.SetName(list, name);
        return list;
    }
}
