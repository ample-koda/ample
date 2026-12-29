using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity.MidiLive;

/// <summary>A step on the way from a key to the sound, in Audio Setup.</summary>
public enum PathPart
{
    /// <summary>The effects on what is played.</summary>
    Effects,

    /// <summary>The buffer of the output.</summary>
    Buffer,

    /// <summary>The device.</summary>
    Output,

    /// <summary>The whole way out and back in, measured with a cable. It is no part of the total.</summary>
    RoundTrip,
}

/// <summary>What a step shows.</summary>
/// <param name="Value">Its milliseconds, or "-".</param>
/// <param name="Word">One word for how the number is known, next to it; empty without a number.</param>
/// <param name="How">The same in full; a screen reader and the tooltip say it.</param>
/// <param name="Note">The choice that is on, or what is wrong.</param>
/// <param name="Warns">Whether something is wrong here.</param>
/// <param name="Tip">What is said in full in the details, or null.</param>
public sealed record PathState(string Value, string Word, string How, string Note, bool Warns = false, string? Tip = null);

/// <summary>The steps from a key to the sound as arrows, and the round trip beside them. One is chosen; the left and right keys go to the next one.</summary>
public sealed class SignalPath : Grid
{
    private readonly PathStep[] steps =
    [
        new("Effects", ArrowKind.First, "PathEffects"), new("Buffer", ArrowKind.Middle, "PathBuffer"),
        new("Output", ArrowKind.Middle, "PathOutput"), new("Round trip", ArrowKind.Box, null),
    ];

    private bool setting;

    /// <summary>Initializes a new instance of the <see cref="SignalPath"/> class.</summary>
    /// <param name="chosen">The step that is chosen.</param>
    public SignalPath(PathPart chosen)
    {
        AutomationProperties.SetName(this, "The way from key to sound");
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        for (int i = 0; i < steps.Length; i++)
        {
            PathPart part = (PathPart)i;
            ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(steps[i], i);
            if (part != PathPart.Effects) steps[i].Margin = new Thickness(part == PathPart.RoundTrip ? 8 : -8, 0, 0, 0);   // the point of an arrow lies in the next one
            steps[i].Checked += (_, _) =>
            {
                Chosen = part;
                if (!setting) Changed?.Invoke(part);
            };
            Children.Add(steps[i]);
        }

        Choose(chosen);
        PreviewKeyDown += Moved;
    }

    /// <summary>Raised when the person chose another step.</summary>
    public event Action<PathPart>? Changed;

    /// <summary>Gets the chosen step.</summary>
    public PathPart Chosen { get; private set; }

    /// <summary>Gets what a step shows.</summary>
    /// <param name="part">The step.</param>
    /// <returns>Its state.</returns>
    public PathState this[PathPart part] => steps[(int)part].State;

    /// <summary>Chooses a step; it raises nothing.</summary>
    /// <param name="part">The step.</param>
    public void Choose(PathPart part)
    {
        setting = true;
        try
        {
            steps[(int)part].IsChecked = true;
        }
        finally
        {
            setting = false;
        }
    }

    /// <summary>Shows a step as it is now.</summary>
    /// <param name="part">The step.</param>
    /// <param name="state">What it shows.</param>
    public void Show(PathPart part, PathState state) => steps[(int)part].Show(state);

    private void Moved(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
        PathStep to = steps[Math.Clamp((int)Chosen + (e.Key == Key.Right ? 1 : -1), 0, steps.Length - 1)];
        to.IsChecked = true;
        to.Focus();
    }
}

/// <summary>The share of each step in the total, as a bar with the colours of the steps. A total under 60 ms leaves room, so a short way looks short.</summary>
public sealed class ShareBar : Grid
{
    /// <summary>The milliseconds of a full bar; a longer way fills it.</summary>
    public const double FullMs = 60;

    /// <summary>Initializes a new instance of the <see cref="ShareBar"/> class.</summary>
    public ShareBar()
    {
        Height = 6;
        SetResourceReference(BackgroundProperty, "Back");
        foreach (string? colour in new[] { "PathEffects", "PathBuffer", "PathOutput", null })
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
            if (colour is null) continue;
            Rectangle part = new() { Margin = new Thickness(0, 0, 1, 0) };
            part.SetResourceReference(Shape.FillProperty, colour);
            SetColumn(part, ColumnDefinitions.Count - 1);
            Children.Add(part);
        }

        Show(null, null, null);
    }

    /// <summary>Shows the parts; without a buffer nothing is played, and the bar is empty.</summary>
    /// <param name="effects">The milliseconds of the effects, or null.</param>
    /// <param name="buffer">The milliseconds of the buffer, or null.</param>
    /// <param name="output">The milliseconds of the device, or null.</param>
    public void Show(double? effects, double? buffer, double? output)
    {
        double[] ms = buffer is null ? [0, 0, 0] : [.. new[] { effects, buffer, output }.Select(v => Math.Max(0, v ?? 0))];
        double[] all = [.. ms, Math.Max(0, FullMs - ms.Sum())];
        for (int i = 0; i < all.Length; i++) ColumnDefinitions[i].Width = new GridLength(all[i], GridUnitType.Star);
    }
}

/// <summary>The outline of a step.</summary>
internal enum ArrowKind
{
    /// <summary>A flat back and a point.</summary>
    First,

    /// <summary>A notch for the point before it, and a point.</summary>
    Middle,

    /// <summary>A box with a dashed line.</summary>
    Box,
}

/// <summary>Draws the outline of a step in the size it gets.</summary>
internal sealed class ArrowFace(ArrowKind kind) : FrameworkElement
{
    /// <summary>The width of a point.</summary>
    public const double Point = 14;

    /// <summary>The colour inside.</summary>
    public static readonly DependencyProperty FillProperty = Register("Fill");

    /// <summary>The colour of the line.</summary>
    public static readonly DependencyProperty StrokeProperty = Register("Stroke");

    /// <summary>The width of the line.</summary>
    public static readonly DependencyProperty ThicknessProperty =
        DependencyProperty.Register("Thickness", typeof(double), typeof(ArrowFace), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double thick = (double)GetValue(ThicknessProperty), at = thick / 2, right = ActualWidth - at, bottom = ActualHeight - at, middle = ActualHeight / 2;
        if (right <= Point * 2 || bottom <= at) return;
        Pen line = new((Brush?)GetValue(StrokeProperty), thick);
        if (kind == ArrowKind.Box && thick == 1) line.DashStyle = new DashStyle([3, 3], 0);
        Point[] corners = kind == ArrowKind.Box
            ? [new(right, at), new(right, bottom), new(at, bottom)]
            : [new(right - Point, at), new(right, middle), new(right - Point, bottom), new(at, bottom), .. kind == ArrowKind.Middle ? [new Point(at + Point, middle)] : Array.Empty<Point>()];
        StreamGeometry shape = new();
        using (StreamGeometryContext draw = shape.Open())
        {
            draw.BeginFigure(new Point(at, at), isFilled: true, isClosed: true);
            draw.PolyLineTo(corners, isStroked: true, isSmoothJoin: false);
        }

        shape.Freeze();
        drawingContext.DrawGeometry((Brush?)GetValue(FillProperty), line, shape);
    }

    private static DependencyProperty Register(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(ArrowFace), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>One step: its name, its milliseconds and the choice that is on.</summary>
internal sealed class PathStep : RadioButton
{
    private readonly string title;
    private readonly ArrowKind kind;
    private readonly ArrowFace face;
    private readonly TextBlock value = NeonParts.Label("-", "Text", 18, bold: true);
    private readonly TextBlock word = NeonParts.Label(string.Empty, "Text", 11), note = NeonParts.Label(string.Empty, "Text", 11);
    private readonly Rectangle mark = new() { Width = 9, Height = 9, Margin = new Thickness(0, 1, 6, 0) };
    private readonly Ellipse warning = new() { Width = 9, Height = 9, Margin = new Thickness(0, 1, 6, 0), Visibility = Visibility.Collapsed };

    /// <summary>Initializes a new instance of the <see cref="PathStep"/> class.</summary>
    /// <param name="title">Its name.</param>
    /// <param name="kind">Its outline.</param>
    /// <param name="colour">The key of its colour in the share bar, or null when it is not in the total.</param>
    public PathStep(string title, ArrowKind kind, string? colour)
    {
        (this.title, this.kind) = (title, kind);
        face = new ArrowFace(kind);
        Template = new ControlTemplate(typeof(RadioButton)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        FocusVisualStyle = null;   // the outline shows the focus
        (MinHeight, Cursor) = (88, Cursors.Hand);
        if (colour is null) mark.Visibility = Visibility.Collapsed;
        else mark.SetResourceReference(Shape.FillProperty, colour);
        warning.SetResourceReference(Shape.FillProperty, "Warning");
        StackPanel head = new() { Orientation = Orientation.Horizontal };
        head.Children.Add(mark);
        head.Children.Add(warning);
        head.Children.Add(NeonParts.Label(title));
        StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(kind == ArrowKind.Middle ? 22 : 12, 8, kind == ArrowKind.Box ? 6 : 10, 8) };
        words.Children.Add(head);
        // the word stands next to the number, and under it when the step is too narrow for both
        WrapPanel number = new() { Margin = new Thickness(0, 4, 0, 4) };
        value.Margin = new Thickness(0, 0, 5, 0);
        word.VerticalAlignment = VerticalAlignment.Bottom;
        word.Margin = new Thickness(0, 0, 0, 3);   // on the line of the number, which is larger
        number.Children.Add(value);
        number.Children.Add(word);
        words.Children.Add(number);
        words.Children.Add(note);
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        Grid all = new();
        all.Children.Add(face);
        all.Children.Add(words);
        Content = all;
        Checked += (_, _) => Paint();
        Unchecked += (_, _) => Paint();
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        IsKeyboardFocusedChanged += (_, _) => Paint();
        Show(State);
        Paint();
    }

    /// <summary>Gets what it shows.</summary>
    public PathState State { get; private set; } = new("-", string.Empty, "not known yet", string.Empty);

    /// <summary>Shows it as it is now.</summary>
    /// <param name="state">What it shows.</param>
    public void Show(PathState state)
    {
        bool news = state.Warns && state != State;
        State = state;
        value.Text = state.Value;
        word.Text = state.Word;
        word.Visibility = state.Word.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        note.Text = state.Note;
        note.SetResourceReference(TextBlock.ForegroundProperty, state.Warns ? "Warning" : "Text");
        warning.Visibility = state.Warns ? Visibility.Visible : Visibility.Collapsed;
        mark.Visibility = state.Warns || kind == ArrowKind.Box ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = state.Tip ?? string.Create(CultureInfo.InvariantCulture, $"{title}: {state.Value}, {state.How}");
        AutomationProperties.SetName(this, $"{title}: {state.Value}, {state.How}. {state.Note}");
        // the message itself is in the details, which can be of another step
        if (news) UIElementAutomationPeer.CreatePeerForElement(note)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Paint()
    {
        bool on = IsChecked == true;
        face.SetResourceReference(ArrowFace.FillProperty, on ? "Selection" : IsMouseOver ? "Hover" : kind == ArrowKind.Box ? "Chrome" : "Field");
        face.SetResourceReference(ArrowFace.StrokeProperty, IsKeyboardFocused ? "FocusLine" : on ? "Accent" : "Line");
        face.SetValue(ArrowFace.ThicknessProperty, IsKeyboardFocused ? 2.0 : 1.0);
    }
}
