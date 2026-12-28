using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Ample.Serendipity;

/// <summary>The look of the dashboard cards: raised panels, insets, lit buttons and the accent colour per kind of section. Brushes are built once and frozen.</summary>
public static class Skin
{
    private static readonly Dictionary<string, double> HueShift = new(StringComparer.Ordinal)
    {
        ["op"] = 0,
        ["osc"] = 0,
        ["filter"] = 130,
        ["shaper"] = 20,
        ["env"] = 205,
        ["amp"] = 205,
        ["lfo"] = 275,
        ["loop"] = 165,
        ["zone"] = 320,
        ["link"] = 40,
    };

    private static readonly Dictionary<string, string> Icons = new(StringComparer.Ordinal)
    {
        ["op"] = "M0,8 C3,-2 6,-2 9,8 C12,18 15,18 18,8",
        ["osc"] = "M0,8 C3,-2 6,-2 9,8 C12,18 15,18 18,8",
        ["lfo"] = "M0,8 C3,-2 6,-2 9,8 C12,18 15,18 18,8",
        ["env"] = "M0,16 L4,1 L9,9 L13,9 L18,16",
        ["amp"] = "M0,16 L4,1 L9,9 L13,9 L18,16",
        ["filter"] = "M0,4 L9,4 C13,4 13,14 18,16",
        ["shaper"] = "M0,16 L5,12 C8,8 7,3 9,3 L11,3 C13,3 12,8 15,12 L18,16",
        ["link"] = "M0,14 L18,3 M13,3 L18,3 L16,8",
        ["main"] = "M0,3 L18,3 M0,9 L18,9 M0,15 L18,15 M5,1 L5,5 M12,7 L12,11 M7,13 L7,17",
        ["panel"] = "M0,16 L0,1 M0,16 L18,16 M2,12 L6,6 L10,10 L17,2",
        ["over"] = "M0,10 L4,10 L8,3 L12,15 L18,8",
        ["room"] = "M1,2 L17,2 L17,16 L1,16 Z M1,9 L9,9",
        ["tone"] = "M0,9 L3,9 L5,2 L8,16 L11,5 L14,13 L18,9",
        ["reflections"] = "M1,15 L6,3 L11,13 L17,5",
        ["image"] = "M2,9 L7,9 M11,9 L16,9 M9,2 L9,16 M5,5 L2,9 L5,13 M13,5 L16,9 L13,13",
        ["modulation"] = "M0,12 C3,2 6,2 9,9 C12,16 15,16 18,6",
        ["loop"] = "M3,6 C3,2 15,2 15,6 L15,9 M12,6 L15,9 L18,6 M15,12 C15,16 3,16 3,12 L3,9 M0,12 L3,9 L6,12",
        ["echo"] = "M2,2 L2,16 M7,5 L7,13 M12,7 L12,11 M16,8 L16,10",
        ["wobble"] = "M0,9 C2,3 4,3 6,9 C8,15 10,15 12,9 C14,3 16,3 18,9",
        ["duck"] = "M0,4 L5,4 L7,14 L11,14 L13,4 L18,4",
        ["play"] = "M4,2 L15,9 L4,16 Z",
        ["tracking"] = "M0,16 L18,2",
        ["velocity"] = "M3,16 L3,10 M8,16 L8,6 M13,16 L13,2",
        ["slices"] = "M1,2 L1,16 M6,2 L6,16 M12,2 L12,16 M17,2 L17,16",
        ["zone"] = "M1,3 L9,3 L9,9 L1,9 Z M9,9 L17,9 L17,15 L9,15 Z",
        ["sfz"] = "M3,1 L12,1 L16,5 L16,17 L3,17 Z M12,1 L12,5 L16,5",
        ["choke"] = "M2,2 L16,16 M16,2 L2,16",
        ["unison"] = "M2,4 C5,0 8,0 11,4 M2,9 C5,5 8,5 11,9 M2,14 C5,10 8,10 11,14",
        ["macro"] = "M9,2 L9,9 M3,10 A6,6 0 1 0 15,10 A6,6 0 1 0 3,10",
        ["mod"] = "M0,12 C3,2 6,2 9,9 C12,16 15,16 18,6",
    };

    private const string LitXaml =
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToggleButton'>"
        + "<Border x:Name='b' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' CornerRadius='6' BorderThickness='1' Padding='8,4,8,4' MinHeight='40'>"
        + "<Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#2EFFFFFF' Offset='0'/><GradientStop Color='#14000000' Offset='1'/>"
        + "</LinearGradientBrush></Border.Background>"
        + "<Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#55FFFFFF' Offset='0'/><GradientStop Color='#88000000' Offset='1'/>"
        + "</LinearGradientBrush></Border.BorderBrush>"
        + "<Grid><Ellipse x:Name='led' Width='6' Height='6' HorizontalAlignment='Left' VerticalAlignment='Top' Margin='-4,-2,0,0' Fill='#33000000'/>"
        + "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' TextElement.Foreground='{TemplateBinding Foreground}'/></Grid></Border>"
        + "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'>"
        + "<Setter TargetName='led' Property='Fill' Value='{DynamicResource Accent}'/>"
        + "<Setter TargetName='led' Property='Effect'><Setter.Value><DropShadowEffect ShadowDepth='0' BlurRadius='8' Color='White' Opacity='0.9'/></Setter.Value></Setter>"
        + "<Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>"
        + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.88'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";

    // a WPF template belongs to the thread that made it: one per thread (the Studio has one UI thread; the picture tests have several)
    private static readonly ThreadLocal<ControlTemplate> LitTemplate = new(() => (ControlTemplate)XamlReader.Parse(LitXaml));

    /// <summary>The accent colour of a kind of section: the theme accent turned in hue by a fixed amount per kind (0 for an unknown kind).</summary>
    /// <param name="kind">The kind (<c>op</c>, <c>filter</c>).</param>
    /// <param name="theme">The accent of the theme.</param>
    /// <returns>The colour.</returns>
    public static Color Accent(string kind, Color theme) => Shift(theme, HueShift.TryGetValue(kind ?? string.Empty, out double d) ? d : 0);

    /// <summary>Turns the hue of a colour.</summary>
    /// <param name="c">The colour.</param>
    /// <param name="degrees">The turn.</param>
    /// <returns>The new colour, same saturation and value.</returns>
    public static Color Shift(Color c, double degrees)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, h = 0;
        if (d > 0) h = max == r ? (((g - b) / d) % 6) : max == g ? (((b - r) / d) + 2) : (((r - g) / d) + 4);
        h = (((h * 60) + degrees) % 360 + 360) % 360;
        double s = max <= 0 ? 0 : d / max, v = max, x = d * (1 - Math.Abs((h / 60 % 2) - 1)), m = v - d;
        (double R, double G, double B) = (int)(h / 60) switch { 0 => (d, x, 0.0), 1 => (x, d, 0.0), 2 => (0.0, d, x), 3 => (0.0, x, d), 4 => (x, 0.0, d), _ => (d, 0.0, x) };
        _ = s;
        return Color.FromArgb(c.A, (byte)Math.Round((R + m) * 255), (byte)Math.Round((G + m) * 255), (byte)Math.Round((B + m) * 255));
    }

    /// <summary>The theme accent colour of an element.</summary>
    /// <param name="e">The element.</param>
    /// <returns>The colour (a cyan when the theme has none).</returns>
    public static Color ThemeAccent(FrameworkElement e) => e.TryFindResource("Accent") is SolidColorBrush b ? b.Color : Colors.DeepSkyBlue;

    /// <summary>A frozen vertical gradient.</summary>
    /// <param name="top">The colour at the top.</param>
    /// <param name="bottom">The colour at the bottom.</param>
    /// <returns>The brush.</returns>
    public static Brush Vertical(Color top, Color bottom)
    {
        LinearGradientBrush b = new(top, bottom, 90);
        b.Freeze();
        return b;
    }

    /// <summary>The style of a lit button: a gradient face with an LED that glows when on.</summary>
    /// <returns>The template for a toggle button.</returns>
    public static ControlTemplate Lit() => LitTemplate.Value!;

    /// <summary>A raised card: gradient face, light top edge and dark bottom edge, soft shadow, a header strip with the icon, the name and the actions.</summary>
    /// <param name="kind">The kind of section.</param>
    /// <param name="title">The name (<c>op1</c>).</param>
    /// <param name="actions">The buttons on the right of the header.</param>
    /// <param name="content">The body.</param>
    /// <param name="accent">The accent of the kind.</param>
    /// <param name="asWritten">Keeps the title as written (a block name is code), instead of in capitals.</param>
    /// <returns>The card.</returns>
    public static Border Card(string kind, string title, StackPanel actions, UIElement content, Color accent, bool asWritten = false)
    {
        ArgumentNullException.ThrowIfNull(actions);
        TextBlock name = new()
        {
            Text = asWritten ? title : title.ToUpperInvariant(),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Border icon = new()
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = Vertical(Color.FromArgb(0x66, accent.R, accent.G, accent.B), Color.FromArgb(0x22, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(accent),
            BorderThickness = new Thickness(1),
            Child = Icons.TryGetValue(kind, out string? path)
                ? new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(path),
                    Stroke = new SolidColorBrush(accent),
                    StrokeThickness = 1.6,
                    Stretch = Stretch.None,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
                : new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(accent) },
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Color = accent, Opacity = 0.5 },
        };
        DockPanel head = new() { Margin = new Thickness(10, 8, 8, 6), LastChildFill = true };
        StackPanel right = actions;
        right.Orientation = Orientation.Horizontal;
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(name);
        Border strip = new()
        {
            Child = head,
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Vertical(Color.FromArgb(0x55, 0, 0, 0), Color.FromArgb(0x22, 255, 255, 255)),
            Background = Vertical(Color.FromArgb(0x26, 255, 255, 255), Color.FromArgb(0x0A, 255, 255, 255)),
            CornerRadius = new CornerRadius(8, 8, 0, 0)
        };
        StackPanel body = new();
        body.Children.Add(strip);
        content.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 10, 8, 4));
        body.Children.Add(content);
        return new CardBorder
        {
            Child = body,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 12),
            BorderThickness = new Thickness(1),
            BorderBrush = Vertical(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0xB0, 0, 0, 0)),
            Background = Vertical(Color.FromArgb(0x2A, 255, 255, 255), Color.FromArgb(0x30, 0, 0, 0)),
            Effect = new DropShadowEffect { ShadowDepth = 3, BlurRadius = 12, Opacity = 0.45, Color = Colors.Black },
        };
    }

    /// <summary>A card that UI Automation lists as a group with the name set on it (a plain Border has no automation element, so its name is lost).</summary>
    public sealed class CardBorder : Border
    {
        /// <inheritdoc />
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new CardPeer(this);

        private sealed class CardPeer(CardBorder owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
        {
            protected override string GetClassNameCore() => "Card";

            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Group;

            protected override bool IsControlElementCore() => true;

            protected override bool IsContentElementCore() => true;
        }
    }

    /// <summary>The inset look of a display (envelope, wave) or an LCD: a dark gradient with a darker top edge.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="r">The rectangle.</param>
    public static void DrawInset(DrawingContext dc, Rect r)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Display(dc, r);
            return;
        }

        dc.DrawRoundedRectangle(InsetFill, new Pen(InsetEdge, 1), r, 5, 5);
        dc.DrawLine(InsetTop, new Point(r.Left + 4, r.Top + 1.5), new Point(r.Right - 4, r.Top + 1.5));
    }

    private static readonly Brush InsetFill = Vertical(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0x70, 0, 0, 0));
    private static readonly Brush InsetEdge = Vertical(Color.FromArgb(0xA0, 0, 0, 0), Color.FromArgb(0x50, 255, 255, 255));
    private static readonly Pen InsetTop = StaticFrozen.Of(new Pen(Vertical(Color.FromArgb(0x70, 0, 0, 0), Color.FromArgb(0x00, 0, 0, 0)), 3));
}
