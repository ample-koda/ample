using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The fade editor (plan/native-studio-gaps.md I6, web fade-editor.js): fade in or out, where it starts, how long it takes (bars or seconds) and the shape, with a
/// picture of the curve over the bars. It gives the same <c>fadein(...)</c> or <c>fadeout(...)</c> text the source holds; the caller writes it as one change.
/// </summary>
public sealed class FadeEditorWindow : Window
{
    private readonly ComboBox direction = new() { MinWidth = 210 };
    private readonly ComboBox shape = new() { MinWidth = 170 };
    private readonly TextBox startValue = new() { MinWidth = 70 };
    private readonly ComboBox startUnit = Units();
    private readonly TextBox lengthValue = new() { MinWidth = 70 };
    private readonly ComboBox lengthUnit = Units();
    private readonly FadeCurve curve;
    private readonly TextBlock source = new() { FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock readout = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button apply;

    /// <summary>Creates the editor for a fade text (an empty or other text starts with a fade out at bar 5 over 2 bars).</summary>
    /// <param name="title">What is faded (the block and the parameter).</param>
    /// <param name="text">The text of the parameter now.</param>
    /// <param name="bars">The bars of the song (the picture shows at least 16).</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    public FadeEditorWindow(string title, string? text, int bars, double tempo, double beatsPerBar = 4)
    {
        Title = "Fade " + title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        FadeSpec current = FadeModel.Parse(text) ?? new FadeSpec(false, new FadePosition(5_000_000, false), new FadePosition(2_000_000, false), FadeShape.Linear);
        curve = new FadeCurve(Math.Max(16, bars), 60.0 / Math.Max(20, tempo) * beatsPerBar) { Width = 680, Height = 190, Margin = new Thickness(0, 10, 0, 0) };
        direction.Items.Add(new ComboBoxItem { Content = "Fade in (silent, then full)", Tag = "in" });
        direction.Items.Add(new ComboBoxItem { Content = "Fade out (full, then silent)", Tag = "out" });
        direction.SelectedIndex = current.In ? 0 : 1;
        foreach ((string id, string label) in FadeModel.Shapes) shape.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        shape.SelectedIndex = Math.Max(0, FadeModel.Shapes.ToList().FindIndex(s => s.Id == FadeModel.ShapeId(current.Shape)));
        startValue.Text = FadeModel.Value(current.Start);
        startUnit.SelectedIndex = current.Start.Seconds ? 1 : 0;
        lengthValue.Text = FadeModel.Value(current.Length);
        lengthUnit.SelectedIndex = current.Length.Seconds ? 1 : 0;
        Named(direction, "Fade in or out");
        Named(shape, "Shape");
        Named(startValue, "Start");
        Named(startUnit, "Start unit");
        Named(lengthValue, "Length");
        Named(lengthUnit, "Length unit");
        Named(source, "Fade text");

        WrapPanel fields = new();
        fields.Children.Add(Field("Direction", direction));
        fields.Children.Add(Field("Shape", shape));
        fields.Children.Add(Field("Starts at", startValue, startUnit));
        fields.Children.Add(Field("Lasts", lengthValue, lengthUnit));
        Button cancel = new() { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
        Button clear = new() { Content = "Back to a plain value", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
        apply = new Button { Content = "Apply", IsDefault = true, Padding = new Thickness(12, 3, 12, 3) };
        clear.Click += (_, _) => { Result = string.Empty; DialogResult = true; };
        apply.Click += (_, _) =>
        {
            if (Written() is not { } written) return;
            Result = written;
            DialogResult = true;
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(clear);
        buttons.Children.Add(apply);
        TextBlock sourceLabel = new() { Text = "Source", Margin = new Thickness(0, 8, 0, 0) };
        foreach (TextBlock t in new[] { readout, sourceLabel }) t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        source.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(fields);
        body.Children.Add(curve);
        body.Children.Add(readout);
        body.Children.Add(sourceLabel);
        body.Children.Add(source);
        body.Children.Add(buttons);
        Content = body;
        foreach (ComboBox c in new[] { direction, shape, startUnit, lengthUnit }) c.SelectionChanged += (_, _) => Draw();
        foreach (TextBox t in new[] { startValue, lengthValue }) t.TextChanged += (_, _) => Draw();
        readoutTail = $" The picture shows {Math.Max(16, bars)} bars at {Math.Round(tempo).ToString(CultureInfo.InvariantCulture)} BPM.";
        Draw();
    }

    /// <summary>Gets the text to write after Apply, an empty text for "back to a plain value", or null when the editor was cancelled.</summary>
    public string? Result { get; private set; }

    private readonly string readoutTail;

    /// <summary>Opens the editor as a dialog and gives its result (see <see cref="Result"/>).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">What is faded.</param>
    /// <param name="text">The text now.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The text, an empty text, or null.</returns>
    public static string? Ask(Window? owner, string title, string? text, int bars, double tempo, double beatsPerBar = 4)
    {
        FadeEditorWindow window = new(title, text, bars, tempo, beatsPerBar) { Owner = owner };
        return window.ShowDialog() == true ? window.Result : null;
    }

    /// <summary>Gets the text the fields make now, or null when it is not a fade yet.</summary>
    public string? Written() => FadeModel.FromFields(
        TagOf(direction) == "in", startValue.Text, startUnit.SelectedIndex == 1, lengthValue.Text, lengthUnit.SelectedIndex == 1, TagOf(shape) ?? "lin");

    private void Draw()
    {
        if (curve is null || source is null) return;
        string? written = Written();
        curve.Show(FadeModel.Parse(written));
        apply.IsEnabled = written is not null;
        source.Text = written ?? "(not a fade yet)";
        readout.Text = written is null
            ? "Not a fade yet: the start is 1 or more (bars) or seconds (12s), and the length is above zero."
            : "Bars count from bar 1 (5.5 is half way through bar 5); seconds count from the start of the song." + readoutTail;
    }

    private static string? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private static ComboBox Units()
    {
        ComboBox box = new() { MinWidth = 80, Margin = new Thickness(4, 0, 0, 0) };
        box.Items.Add(new ComboBoxItem { Content = "bars", Tag = "bars" });
        box.Items.Add(new ComboBoxItem { Content = "seconds", Tag = "s" });
        box.SelectedIndex = 0;
        return box;
    }

    private static void Named(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    private static StackPanel Field(string label, params FrameworkElement[] controls)
    {
        StackPanel field = new() { Margin = new Thickness(0, 0, 14, 6) };
        TextBlock t = new() { Text = label, Margin = new Thickness(0, 0, 0, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        field.Children.Add(t);
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        foreach (FrameworkElement c in controls) row.Children.Add(c);
        field.Children.Add(row);
        return field;
    }

    /// <summary>The curve of a fade over the bars: a line at every bar, full at the top and silent at the bottom.</summary>
    internal sealed class FadeCurve : FrameworkElement
    {
        private const double Left = 58, Bottom = 26, Top = 10, Right = 10;
        private static readonly Brush Area = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush Label = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Pen Grid = StaticFrozen.Of(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), 1));
        private static readonly Pen Strong = StaticFrozen.Of(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly int bars;
        private readonly double secondsPerBar;
        private FadeSpec? spec;

        public FadeCurve(int bars, double secondsPerBar)
        {
            this.bars = bars;
            this.secondsPerBar = secondsPerBar;
            System.Windows.Automation.AutomationProperties.SetName(this, "Fade over the bars");
        }

        public void Show(FadeSpec? next)
        {
            spec = next;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, plotW = w - Left - Right, plotH = h - Bottom - Top;
            dc.DrawRoundedRectangle(Area, null, new Rect(Left, Top, plotW, plotH), 6, 6);
            double X(double bar) => Left + ((bar - 1) / Math.Max(1, bars - 1) * plotW);
            FormattedText Text(string t) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Label, dpi);
            int step = new[] { 1, 2, 4, 8, 16 }.FirstOrDefault(s => s * (plotW / Math.Max(1, bars - 1)) >= 34, 32);
            for (int bar = 1; bar <= bars; bar++)
            {
                bool strong = (bar - 1) % step == 0;
                dc.DrawLine(strong ? Strong : Grid, new Point(X(bar), Top), new Point(X(bar), h - Bottom));
                if (strong)
                {
                    FormattedText t = Text(bar.ToString(CultureInfo.InvariantCulture));
                    dc.DrawText(t, new Point(X(bar) - (t.Width / 2), h - Bottom + 6));
                }
            }

            foreach ((string label, double y) in new[] { ("full", Top), ("silent", h - Bottom) })
            {
                dc.DrawLine(Strong, new Point(Left, y), new Point(w - Right, y));
                FormattedText t = Text(label);
                dc.DrawText(t, new Point(Left - 8 - t.Width, y - 7));
            }

            if (spec is null) return;
            double total = Math.Max(1, bars - 1) * secondsPerBar;   // the same scale as the bar lines: bar 1 at the left, the last bar at the right
            const int Steps = 160;
            StreamGeometry line = new(), fill = new();
            Point[] points = [.. Enumerable.Range(0, Steps + 1).Select(i => new Point(
                Left + ((double)i / Steps * plotW), Top + ((1 - FadeModel.AmountAt(spec, (double)i / Steps * total, secondsPerBar)) * plotH)))];
            using (StreamGeometryContext c = line.Open())
            {
                c.BeginFigure(points[0], false, false);
                c.PolyLineTo(points[1..], true, true);
            }

            using (StreamGeometryContext c = fill.Open())
            {
                c.BeginFigure(new Point(Left, h - Bottom), true, true);
                c.PolyLineTo([.. points, new Point(w - Right, h - Bottom)], true, true);
            }

            LinearGradientBrush stroke = new(StudioTheme.Rgb(0x2D, 0xE2, 0xFF), StudioTheme.Rgb(0xFF, 0x4F, 0xD8), 0);
            LinearGradientBrush soft = new(StudioTheme.Argb(0x48, 0x2D, 0xE2, 0xFF), StudioTheme.Argb(0x05, 0xFF, 0x4F, 0xD8), 90);
            dc.DrawGeometry(soft, null, fill);
            dc.DrawGeometry(null, new Pen(stroke, 2.5), line);
        }
    }
}
