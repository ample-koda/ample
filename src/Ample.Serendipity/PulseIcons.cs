using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The icons of the four Pulse modes, drawn as paths in a 16 by 16 box: jam is three sliders, exact a target, dynamic a bolt followed by a check mark (fast, then right), quick a bolt.
/// An icon is a button: hover shows what it means, and a click or a tap opens the same words (touch has no hover).
/// </summary>
internal static class PulseIcons
{
    private const double Box = 16;

    private static string Lines(string mode) => mode switch
    {
        "jam" => "M3,1.5 L3,14.5 M8,1.5 L8,14.5 M13,1.5 L13,14.5 M1,10.5 L5,10.5 M6,4.5 L10,4.5 M11,8.5 L15,8.5",
        "exact" => "M1.5,8 A6.5,6.5 0 1 1 14.5,8 A6.5,6.5 0 1 1 1.5,8 Z M5,8 A3,3 0 1 1 11,8 A3,3 0 1 1 5,8 Z M8,8 L8,8.01",
        "dynamic" => "M8.5,11 L10.8,13.5 L15,7",   // the check mark; the bolt before it is filled, see Solid
        "quick" => "M9.5,1 L3,9 L7.5,9 L6.5,15 L13,7 L8.5,7 Z",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Not a Pulse mode."),
    };

    // the filled part of a mode's drawing, apart from its lines: a fill would also close the check mark of dynamic
    private static string? Solid(string mode) => mode == "dynamic" ? "M6,1 L1,8 L4.2,8 L3.4,13.5 L8.6,6.6 L5.4,6.6 Z" : null;

    /// <summary>The name of a mode as a title.</summary>
    internal static string Name(string mode) => char.ToUpperInvariant(mode[0]) + mode[1..] + " mode";

    /// <summary>The one line that says what a mode does (from <see cref="PulseOptions"/>).</summary>
    internal static string About(string mode) => PulseOptions.Settings.First(s => s.Name == "mode").Values.First(v => v.Name == mode).Text;

    /// <summary>The drawing of a mode.</summary>
    /// <param name="mode">jam, exact, dynamic or quick.</param>
    /// <param name="brushKey">The theme brush to draw with.</param>
    /// <param name="size">Width and height.</param>
    internal static FrameworkElement Icon(string mode, string brushKey, double size = Box)
    {
        Path path = new()
        {
            Data = Geometry.Parse(Lines(mode)),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        path.SetResourceReference(Shape.StrokeProperty, brushKey);
        if (mode == "quick") path.SetResourceReference(Shape.FillProperty, brushKey);
        Canvas canvas = new() { Width = Box, Height = Box };
        canvas.Children.Add(path);
        if (Solid(mode) is { } solid)
        {
            Path filled = new() { Data = Geometry.Parse(solid), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
            filled.SetResourceReference(Shape.StrokeProperty, brushKey);
            filled.SetResourceReference(Shape.FillProperty, brushKey);
            canvas.Children.Add(filled);
        }

        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    /// <summary>The icon of a mode as a button with its explanation.</summary>
    internal static Button InfoButton(string mode, string brushKey, double size = Box)
    {
        Button button = new() { Template = Bare(), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        Popup popup = new() { PlacementTarget = button, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        MenuToggle.Of(popup);
        button.Click += (_, _) =>
        {
            if (button.ToolTip is ToolTip tip) tip.IsOpen = false;
            popup.IsOpen = true;
        };
        button.Unloaded += (_, _) => popup.IsOpen = false;
        button.Tag = popup;
        SetMode(button, mode, brushKey, size);
        return button;
    }

    /// <summary>Makes a button of <see cref="InfoButton"/> show a mode.</summary>
    internal static void SetMode(Button button, string mode, string brushKey, double size = Box)
    {
        Popup popup = (Popup)button.Tag;
        popup.IsOpen = false;
        popup.Child = Card(mode);
        button.Content = Icon(mode, brushKey, size);
        button.ToolTip = new ToolTip { Content = Words(mode) };
        AutomationProperties.SetName(button, Name(mode));
        AutomationProperties.SetHelpText(button, About(mode));
    }

    /// <summary>The name and the line of a mode, one under the other.</summary>
    internal static StackPanel Words(string mode)
    {
        StackPanel words = new() { MaxWidth = 300 };
        words.Children.Add(new TextBlock { Text = Name(mode), FontWeight = FontWeights.SemiBold, Padding = new Thickness(0, 0, 0, 2) });
        words.Children.Add(new TextBlock { Text = About(mode), TextWrapping = TextWrapping.Wrap, LineHeight = 18, Padding = new Thickness(0, 0, 0, 2) });
        return words;
    }

    // what a click or a tap opens, in the theme's colours
    internal static Border Card(string mode)
    {
        StackPanel words = Words(mode);
        foreach (TextBlock text in words.Children) text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Border card = new() { Child = words, Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "TipBack");
        card.SetResourceReference(Border.BorderBrushProperty, "TipLine");
        return card;
    }

    // no button chrome: the icon with a little room around it, so a finger can hit it
    private static ControlTemplate Bare()
    {
        FrameworkElementFactory back = new(typeof(Border));
        back.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        back.SetValue(Border.PaddingProperty, new Thickness(3, 1, 3, 1));
        back.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(Button)) { VisualTree = back };
    }
}
