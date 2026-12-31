using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The small pieces the side panels that follow the web share (the Templates panel and the Outline panel, 2026-11-27): text, a section heading, a chip, the energy
/// dots and a search box with a hint, all coloured by the theme keys (<c>Text</c>, <c>Muted</c>, <c>Accent</c>, <c>ChipBack</c>, <c>Field</c>, <c>Line</c>), so the
/// AMPLE Neon theme and a theme switch reach them. Every call makes new objects: nothing WPF is kept in a static (a WPF object belongs to the thread that made it).
/// </summary>
internal static class NeonParts
{
    /// <summary>A one-line text in a theme colour.</summary>
    /// <param name="text">The text.</param>
    /// <param name="brush">The theme key of its colour.</param>
    /// <param name="size">The font size.</param>
    /// <param name="bold">Whether it is bold.</param>
    /// <returns>The text block.</returns>
    public static TextBlock Label(string text, string brush = "Text", double size = 12, bool bold = false) => Dress(new TextBlock(), text, brush, size, bold);

    /// <summary>A label that may hold a path (a status, an error): see <see cref="Controls.PathTextBlock"/>.</summary>
    public static Controls.PathTextBlock PathLabel(string text, string brush = "Text", double size = 12, bool bold = false) =>
        Dress(new Controls.PathTextBlock(), text, brush, size, bold);

    private static T Dress<T>(T label, string text, string brush, double size, bool bold)
        where T : TextBlock
    {
        label.Text = text;
        label.FontSize = size;
        label.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    /// <summary>
    /// Lets a text take as many lines as it needs. A line is 1.4 times the letters, or what the font asks when that is more: a g and an É under it never touch,
    /// whatever the font.
    /// </summary>
    /// <param name="label">The text; its size is set already.</param>
    public static void OnLines(TextBlock label)
    {
        ArgumentNullException.ThrowIfNull(label);
        (label.TextWrapping, label.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
        (label.LineHeight, label.LineStackingStrategy) = (label.FontSize * 1.4, LineStackingStrategy.MaxHeight);
    }

    /// <summary>A section heading as the web draws its h5: small capitals in the muted colour.</summary>
    /// <param name="text">The heading.</param>
    /// <returns>The text block.</returns>
    public static TextBlock Heading(string text)
    {
        TextBlock heading = Label(text.ToUpperInvariant(), "Muted", 10.5, bold: true);
        heading.Margin = new Thickness(8, 10, 8, 4);
        AutomationProperties.SetName(heading, text);
        return heading;
    }

    /// <summary>A rounded chip with a text (a genre, a tag, the type of a block).</summary>
    /// <param name="text">The text.</param>
    /// <param name="brush">The theme key of its border and text.</param>
    /// <returns>The chip.</returns>
    public static Border Chip(string text, string brush = "Muted")
    {
        Border chip = new()
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 0, 6, 1),
            Margin = new Thickness(0, 2, 4, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Label(text, brush, 10.5),
        };
        chip.SetResourceReference(Border.BorderBrushProperty, brush);
        chip.SetResourceReference(Border.BackgroundProperty, "ChipBack");
        return chip;
    }

    /// <summary>A row of dots, <paramref name="on"/> of <paramref name="max"/> lit (the energy of a beat).</summary>
    /// <param name="on">How many are lit.</param>
    /// <param name="max">How many there are.</param>
    /// <returns>The dots.</returns>
    public static StackPanel Dots(int on, int max = 5)
    {
        StackPanel dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        for (int i = 0; i < max; i++)
        {
            Ellipse dot = new() { Width = 6, Height = 6, Margin = new Thickness(0, 0, 2, 0), StrokeThickness = 1 };
            dot.SetResourceReference(Shape.StrokeProperty, i < on ? "Accent" : "Line");
            if (i < on) dot.SetResourceReference(Shape.FillProperty, "Accent");
            dots.Children.Add(dot);
        }

        string said = $"{Math.Clamp(on, 0, max)} of {max}";
        dots.ToolTip = said;
        AutomationProperties.SetName(dots, said);
        return dots;
    }

    /// <summary>A search box with a hint while it is empty; <paramref name="changed"/> gets the trimmed text 200 ms after the last key (as the web waits).</summary>
    /// <param name="hint">The hint ("Search..").</param>
    /// <param name="name">The automation name.</param>
    /// <param name="changed">Gets the text.</param>
    /// <param name="box">The text box itself.</param>
    /// <returns>The box with its hint.</returns>
    public static Grid SearchBox(string hint, string name, Action<string> changed, out FindField box)
    {
        ArgumentNullException.ThrowIfNull(changed);
        FindField field = new() { Padding = new Thickness(4, 2, 4, 2), FontSize = 12, BorderThickness = new Thickness(1), VerticalContentAlignment = VerticalAlignment.Center };
        field.SetResourceReference(Control.BackgroundProperty, "Field");
        field.SetResourceReference(Control.ForegroundProperty, "Text");
        field.SetResourceReference(Control.BorderBrushProperty, "Line");
        field.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text");
        AutomationProperties.SetName(field, name);
        TextBlock shown = Label(hint, "Muted");
        shown.Margin = new Thickness(7, 0, 0, 0);
        shown.IsHitTestVisible = false;
        DispatcherTimer wait = new() { Interval = TimeSpan.FromMilliseconds(200) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            changed(field.Text.Trim());
        };
        field.TextChanged += (_, _) =>
        {
            shown.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            wait.Stop();
            wait.Start();
        };
        Grid host = new() { Margin = new Thickness(0, 0, 0, 6) };
        host.Children.Add(field);
        host.Children.Add(shown);
        box = field;
        return host;
    }

    /// <summary>A small button with a name for UI Automation and a tooltip.</summary>
    /// <param name="content">What it shows.</param>
    /// <param name="name">The automation name.</param>
    /// <param name="tip">The tooltip.</param>
    /// <returns>The button.</returns>
    public static Button Small(string content, string name, string tip)
    {
        Button button = new() { Content = content, Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>A brush from the theme keys of an element, or a grey when the key is not there (a test without the application's resources).</summary>
    /// <param name="from">The element.</param>
    /// <param name="key">The key.</param>
    /// <returns>The brush.</returns>
    public static Brush Brush(FrameworkElement from, string key) => from?.TryFindResource(key) as Brush ?? Brushes.Gray;
}
