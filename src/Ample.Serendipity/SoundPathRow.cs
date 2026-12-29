using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The way of the chosen sound to the master, above the mixer in AMPLE Metal: a plate for each block with a cable between them. It draws and chooses, it changes nothing; a click or the
/// left and right arrow choose a block, a double click or Enter opens it, and the wheel moves a way that is wider than the row.
/// </summary>
internal sealed class SoundPathRow : FrameworkElement
{
    /// <summary>The height of the row.</summary>
    public const double RowHeight = StudioSizes.Path;

    private const double Label = 124, PlateWidth = 96, Step = 112, HeadHeight = 19, Top = 6;
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Color Plain = Color.FromRgb(0x94, 0x8E, 0xA0);
    private IReadOnlyList<SoundStep> steps = [];
    private GroupColours groups = GroupColours.None;
    private string? chosen;
    private double scroll;
    private (SoundStep Step, string? Before)? pressed;   // what the first click was on: it chooses a block, and then the row can show another way
    private int hovered = -1;

    /// <summary>Initializes a new instance of the <see cref="SoundPathRow"/> class.</summary>
    public SoundPathRow()
    {
        Height = RowHeight;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AutomationProperties.SetName(this, "The way of the chosen sound to the master");
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    /// <summary>Raised with the block that was chosen.</summary>
    public event Action<string>? Chosen;

    /// <summary>Raised with the block to open and the one before it on the way, or null.</summary>
    public event Action<SoundStep, string?>? Opened;

    /// <summary>Gets or sets what tells the thing that opening a block shows ("piano roll"); it gets the block and the one before it.</summary>
    public Func<SoundStep, string?, string>? OpensOf { get; set; }

    /// <summary>Shows a way.</summary>
    /// <param name="way">The blocks.</param>
    /// <param name="block">The chosen block.</param>
    /// <param name="colours">The colours of the groups.</param>
    public void Show(IReadOnlyList<SoundStep> way, string? block, GroupColours colours)
    {
        bool same = way.Select(s => s.Name).SequenceEqual(steps.Select(s => s.Name));
        steps = way;
        chosen = block;
        groups = colours;
        Height = StudioSizes.Path + (StudioSizes.PathSend * Math.Min(2, way.Select(s => s.Sends.Count).DefaultIfEmpty(0).Max()));
        if (!same) scroll = 0;
        hovered = -1;
        Reveal();
        AutomationProperties.SetItemStatus(this, way.Count == 0 ? "nothing chosen" : $"{block}: {string.Join(", ", way.Select(s => s.Name))}");
        InvalidateVisual();
    }

    private double Room => Math.Max(0, ActualWidth - Label);

    private void Reveal()
    {
        int at = Index();
        if (at >= 0 && ActualWidth > 0)
        {
            if ((at * Step) - scroll < 0) scroll = at * Step;
            else if ((at * Step) + PlateWidth + 8 - scroll > Room) scroll = (at * Step) + PlateWidth + 8 - Room;
        }

        scroll = Math.Clamp(scroll, 0, Math.Max(0, (steps.Count * Step) - Room));
    }

    private int Index()
    {
        for (int i = 0; i < steps.Count; i++) if (steps[i].Name == chosen) return i;
        return -1;
    }

    private int At(Point p) => p.X < Label ? -1 : (int)Math.Floor((p.X - Label + scroll) / Step) is >= 0 and var i && i < steps.Count && ((p.X - Label + scroll) % Step) <= PlateWidth ? i : -1;

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Reveal();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        scroll = Math.Clamp(scroll - (e.Delta / 120.0 * 60), 0, Math.Max(0, (steps.Count * Step) - Room));
        e.Handled = true;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton == MouseButton.Left) Click(e.GetPosition(this), e.ClickCount);
        e.Handled = true;
    }

    /// <summary>A click chooses the block under it; the second one of a double click opens the block of the first.</summary>
    /// <param name="at">The place.</param>
    /// <param name="count">Which click it is, from 1.</param>
    internal void Click(Point at, int count)
    {
        if (count == 2)
        {
            if (pressed is { } first) Opened?.Invoke(first.Step, first.Before);
            pressed = null;
            return;
        }

        pressed = null;
        if (count > 2 || At(at) is not (>= 0 and var i)) return;
        pressed = (steps[i], BeforeOf(i));
        Chosen?.Invoke(steps[i].Name);
    }

    private string? BeforeOf(int index) => index > 0 ? steps[index - 1].Name : null;

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        int at = At(e.GetPosition(this));
        if (at == hovered) return;
        hovered = at;
        ToolTip = at < 0 ? null : Tip(steps[at], BeforeOf(at), OpensOf?.Invoke(steps[at], BeforeOf(at)));
    }

    /// <summary>What is said of a block: its name, what it is, what goes in and out beside the way, and what a double click shows.</summary>
    /// <param name="step">The block.</param>
    /// <param name="before">The block before it, or null.</param>
    /// <param name="opens">What opening it shows, or null.</param>
    /// <returns>One line.</returns>
    internal static string Tip(SoundStep step, string? before, string? opens)
    {
        List<string> parts = [step.Name, step.Type == "midi-clip" ? "notes" : step.Type];
        if (step.More > 0) parts.Add(Inputs(step, before is null ? 0 : 1));
        if (step.Sends.Count > 0) parts.Add("also into " + string.Join(", ", step.Sends));
        if (opens is { Length: > 0 }) parts.Add("double-click: " + opens);
        return string.Join(" · ", parts);
    }

    private static string Inputs(SoundStep step, int before) => step.More + before == 1 ? "1 input" : (step.More + before).ToString(CultureInfo.InvariantCulture) + " inputs";

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || steps.Count == 0) return;
        if (e.Key == Key.Enter && Index() is >= 0 and var at)
        {
            Opened?.Invoke(steps[at], BeforeOf(at));
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Left or Key.Right)) return;
        int next = Math.Clamp(Index() + (e.Key == Key.Right ? 1 : -1), 0, steps.Count - 1);
        Chosen?.Invoke(steps[next].Name);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "SoundPathRow");

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        DrawingContext dc = drawingContext;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(StudioMaterials.RowBack, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (steps.Count == 0)
        {
            dc.DrawText(Text("No sound chosen", 12, StudioMaterials.DimInkBrush, dpi, Math.Max(20, ActualWidth - 24), Face), new Point(12, 12));
            return;
        }

        Color own = ColourOf(chosen);
        dc.DrawRectangle(StudioMaterials.Solid(own), null, new Rect(8, Top, 4, 36));
        dc.DrawText(Text(chosen ?? string.Empty, 12, StudioMaterials.LightInkBrush, dpi, Label - 28, Bold), new Point(18, Top));
        dc.DrawText(Text(steps.Count == 1 ? "1 block" : steps.Count.ToString(CultureInfo.InvariantCulture) + " blocks", 11, StudioMaterials.DimInkBrush, dpi, Label - 28, Face), new Point(18, Top + 18));
        dc.PushClip(new RectangleGeometry(new Rect(Label, 0, Room, ActualHeight)));
        double mid = Top + 10;
        for (int i = 0; i + 1 < steps.Count; i++)
        {
            double x = Label + (i * Step) - scroll + PlateWidth;
            dc.DrawRectangle(StudioMaterials.Solid(ColourOf(steps[i].Name)), null, new Rect(x, mid - 1.5, Step - PlateWidth, 3));
        }

        for (int i = 0; i < steps.Count; i++)
        {
            double x = Label + (i * Step) - scroll;
            if (x > ActualWidth || x + PlateWidth < Label) continue;
            SoundStep step = steps[i];
            int sends = Math.Min(2, step.Sends.Count);
            Rect plate = new(x, Top, PlateWidth, 38 + (sends * 13));
            Color colour = ColourOf(step.Name);
            StudioMaterials.Plate(dc, plate, StudioMaterials.StripFace(null));
            StudioMaterials.Head(dc, new Rect(plate.X, plate.Y, plate.Width, HeadHeight), colour);
            dc.DrawText(Text(step.Name, 11.5, StudioMaterials.DarkInkBrush, dpi, PlateWidth - 12, Bold), new Point(x + 6, Top + 1.5));
            string kind = step.More > 0 ? $"{step.Type}, {Inputs(step, i > 0 ? 1 : 0)}" : step.Type;
            dc.DrawText(Text(kind, 10.5, StudioMaterials.DimInkBrush, dpi, PlateWidth - 10, Face), new Point(x + 6, Top + HeadHeight + 2));
            for (int k = 0; k < sends; k++)
            {
                string into = k == 1 && step.Sends.Count > 2 ? $"and {step.Sends.Count - 1} more" : "→ " + step.Sends[k];
                dc.DrawText(Text(into, 10, StudioMaterials.SoftPinkBrush, dpi, PlateWidth - 10, Face), new Point(x + 6, Top + HeadHeight + 17 + (k * 13)));
            }

            if (step.Name == chosen) dc.DrawRoundedRectangle(null, StudioMaterials.Line(StudioMaterials.LightInk, 2), plate, 3, 3);
        }

        dc.Pop();
        if (IsKeyboardFocused) dc.DrawRectangle(null, StudioMaterials.Chosen, new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)));
    }

    private Color ColourOf(string? block) => groups.OfBlock(block) ?? (steps.Count > 0 && steps[^1].Type == "master" && steps[^1].Name == block ? StudioMaterials.Pink : Plain);

    private static FormattedText Text(string text, double size, Brush brush, double dpi, double room, Typeface face) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi) { MaxTextWidth = Math.Max(1, room), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
}
