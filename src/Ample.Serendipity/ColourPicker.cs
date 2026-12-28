using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>Chooses any colour: a field for the strength and the light, a bar for the hue, and the colour as <c>#rrggbb</c>.</summary>
internal sealed class ColourPicker : StackPanel
{
    private const double Wide = 256, FieldHeight = 132, BarHeight = 16;
    private readonly Area field, bar;
    private readonly TextBlock problem;
    private readonly Border shown;
    private double hue, strength, light;   // kept beside the colour: grey and black have no hue of their own
    private bool typing;

    /// <summary>Initializes a new instance of the <see cref="ColourPicker"/> class.</summary>
    public ColourPicker()
    {
        Width = Wide;
        HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(this, "Colour picker");
        field = new Area("Strength and light", Wide, FieldHeight, DrawField, (x, y) => Pick(hue, x, 1 - y));
        bar = new Area("Hue", Wide, BarHeight, DrawBar, (x, _) => Pick(x * 360, strength, light)) { Margin = new Thickness(0, 6, 0, 6) };
        field.Step = (dx, dy) => Pick(hue, strength + dx, light - dy);
        bar.Step = (dx, dy) => Pick(hue + ((dx - dy) * 360), strength, light);
        shown = new Border { Width = 44, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0) };
        Code = new TextBox { Width = 84, MaxLength = 9, Padding = new Thickness(4, 2, 4, 2), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(Code, "Colour code");
        Code.TextChanged += (_, _) => Typed();
        Code.LostKeyboardFocus += (_, _) => PutBack();
        Code.PreviewKeyDown += (_, e) =>
        {
            if (Problem is null || e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;   // Enter does not close the window over a code that is none, Escape puts the colour back
            if (e.Key == Key.Escape) PutBack();
        };
        problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        StackPanel line = new() { Orientation = Orientation.Horizontal };
        line.Children.Add(shown);
        line.Children.Add(Code);
        Children.Add(field);
        Children.Add(bar);
        Children.Add(line);
        Children.Add(problem);
        Colour = Color.FromRgb(0xEC, 0x6A, 0xB2);
    }

    /// <summary>Raised when another colour was chosen.</summary>
    public event Action? Changed;

    /// <summary>Gets the box with the colour as text.</summary>
    internal TextBox Code { get; }

    /// <summary>Gets why the text is no colour, or null.</summary>
    internal string? Problem { get; private set; }

    /// <summary>Gets or sets the colour.</summary>
    public Color Colour
    {
        get => FromHsv(hue, strength, light);
        set
        {
            Take(value);
            Show();
        }
    }

    /// <summary>The colour of a hue (0 to 360), a strength and a light (0 to 1).</summary>
    /// <param name="hue">The hue.</param>
    /// <param name="strength">The strength.</param>
    /// <param name="light">The light.</param>
    /// <returns>The colour.</returns>
    internal static Color FromHsv(double hue, double strength, double light)
    {
        double turn = (((hue % 360) + 360) % 360) / 60;
        byte Part(double at)
        {
            double k = (at + turn) % 6;
            return (byte)Math.Round(255 * (light - (light * strength * Math.Clamp(Math.Min(k, 4 - k), 0, 1))));
        }

        return Color.FromRgb(Part(5), Part(3), Part(1));
    }

    /// <summary>The hue, the strength and the light of a colour.</summary>
    /// <param name="colour">The colour.</param>
    /// <returns>The hue is 0 for a grey.</returns>
    internal static (double Hue, double Strength, double Light) ToHsv(Color colour)
    {
        double r = colour.R / 255.0, g = colour.G / 255.0, b = colour.B / 255.0;
        double most = Math.Max(r, Math.Max(g, b)), span = most - Math.Min(r, Math.Min(g, b));
        double hue = span == 0 ? 0 : most == r ? 60 * ((g - b) / span) : most == g ? 60 * (((b - r) / span) + 2) : 60 * (((r - g) / span) + 4);
        return (hue < 0 ? hue + 360 : hue, most == 0 ? 0 : span / most, most);
    }

    /// <summary>Reads a colour as a person writes it: with or without the #.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The colour, or null.</returns>
    internal static Color? Read(string text)
    {
        string code = text.Trim();
        return NameColourWindow.Read(code.StartsWith('#') ? code : "#" + code);
    }

    private void Take(Color colour)
    {
        (double h, double s, double v) = ToHsv(colour);
        if (s > 0 && v > 0) hue = h;
        if (v > 0) strength = s;
        light = v;
    }

    private void Pick(double toHue, double toStrength, double toLight)
    {
        (hue, strength, light) = (Math.Clamp(toHue, 0, 360), Math.Clamp(toStrength, 0, 1), Math.Clamp(toLight, 0, 1));
        Show();
        Changed?.Invoke();
    }

    private void Typed()
    {
        if (typing) return;
        if (Read(Code.Text) is not { } colour)
        {
            Say("A colour is written as #rrggbb, for example #ff8800.");
            return;
        }

        Say(null);
        Take(colour);
        Draw();
        Changed?.Invoke();
    }

    private void PutBack()
    {
        if (Problem is not null) Show();
    }

    private void Say(string? why)
    {
        Problem = why;
        problem.Text = why ?? string.Empty;
        problem.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Show()
    {
        typing = true;
        try
        {
            Code.Text = BlockTints.Hex(Colour);
        }
        finally
        {
            typing = false;
        }

        Say(null);
        Draw();
    }

    private void Draw()
    {
        shown.Background = new SolidColorBrush(Colour);
        AutomationProperties.SetItemStatus(this, BlockTints.Hex(Colour));
        field.InvalidateVisual();
        bar.InvalidateVisual();
    }

    private void DrawField(DrawingContext dc, Rect all)
    {
        dc.DrawRectangle(new SolidColorBrush(FromHsv(hue, 1, 1)), null, all);
        dc.DrawRectangle(new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0), null, all);
        dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, all);
        Mark(dc, new Point(strength * all.Width, (1 - light) * all.Height), new SolidColorBrush(Colour));
    }

    private void DrawBar(DrawingContext dc, Rect all)
    {
        dc.DrawRoundedRectangle(Hues(), null, all, 3, 3);
        Mark(dc, new Point(hue / 360 * all.Width, all.Height / 2), new SolidColorBrush(FromHsv(hue, 1, 1)));
    }

    /// <summary>All hues from left to right.</summary>
    /// <returns>The brush.</returns>
    internal static LinearGradientBrush Hues() =>
        new(new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(FromHsv(i * 60, 1, 1), i / 6.0))), 0);

    private static void Mark(DrawingContext dc, Point at, Brush fill)
    {
        dc.DrawEllipse(fill, new Pen(Brushes.Black, 3.5), at, 5.5, 5.5);
        dc.DrawEllipse(fill, new Pen(Brushes.White, 1.8), at, 5.5, 5.5);
    }

    // a field that is dragged in: it gives the place as shares of its size
    private sealed class Area : FrameworkElement
    {
        private readonly Action<DrawingContext, Rect> draw;
        private readonly Action<double, double> pick;

        public Area(string name, double width, double height, Action<DrawingContext, Rect> draw, Action<double, double> pick)
        {
            this.draw = draw;
            this.pick = pick;
            Width = width;
            Height = height;
            Focusable = true;
            ClipToBounds = true;
            Cursor = Cursors.Cross;
            AutomationProperties.SetName(this, name);
            GotKeyboardFocus += (_, _) => InvalidateVisual();
            LostKeyboardFocus += (_, _) => InvalidateVisual();
        }

        public Action<double, double>? Step { get; set; }

        protected override void OnRender(DrawingContext drawingContext)
        {
            Rect all = new(0, 0, ActualWidth, ActualHeight);
            draw(drawingContext, all);
            if (IsKeyboardFocused) drawingContext.DrawRectangle(null, new Pen(Brushes.White, 1), Rect.Inflate(all, -0.5, -0.5));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            CaptureMouse();
            At(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) At(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double by = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.1 : 0.01;
            (double X, double Y)? to = e.Key switch { Key.Left => (-by, 0), Key.Right => (by, 0), Key.Up => (0, -by), Key.Down => (0, by), _ => null };
            if (to is not { } step) return;
            Step?.Invoke(step.X, step.Y);
            e.Handled = true;
        }

        private void At(Point p) => pick(Math.Clamp(p.X / Math.Max(1, ActualWidth), 0, 1), Math.Clamp(p.Y / Math.Max(1, ActualHeight), 0, 1));
    }
}

/// <summary>The colour picker in a small window of its own.</summary>
internal sealed class ColourPickerWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="ColourPickerWindow"/> class.</summary>
    /// <param name="start">The colour to start from, or null.</param>
    public ColourPickerWindow(Color? start)
    {
        Title = "Custom colour";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        AutomationProperties.SetName(this, Title);
        if (start is { } colour) Picker.Colour = colour;
        Button ok = new() { Content = "OK", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) }, cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        ok.Click += (_, _) => DialogResult = true;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        StackPanel all = new() { Margin = new Thickness(14) };
        all.Children.Add(Picker);
        all.Children.Add(buttons);
        Content = all;
    }

    /// <summary>Gets the picker.</summary>
    internal ColourPicker Picker { get; } = new();

    /// <summary>Asks for a colour.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="start">The colour to start from, or null.</param>
    /// <returns>The colour as <c>#rrggbb</c>, or null when the person cancelled.</returns>
    public static string? Ask(Window? owner, Color? start)
    {
        ColourPickerWindow window = new(start) { Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
        return window.ShowDialog() == true ? BlockTints.Hex(window.Picker.Colour) : null;
    }
}
