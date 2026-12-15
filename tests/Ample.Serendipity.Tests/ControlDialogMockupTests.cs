using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>Draws four mockups of the control dialog in the look of the controls (when AMPLE_SHOTS_DIR is set).</summary>
public sealed class ControlDialogMockupTests
{
    private static readonly Color Pink = Color.FromRgb(0xFF, 0x4F, 0xB8), Cyan = Color.FromRgb(0x2D, 0xE2, 0xFF);

    private static SolidColorBrush Br(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static TextBlock Text(string text, double size = 12, bool bold = false, Brush? brush = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = brush ?? Br(0xE6, 0xDC, 0xF5),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border Inset(UIElement child, double pad = 8) => new()
    {
        Child = child,
        Padding = new Thickness(pad),
        CornerRadius = new CornerRadius(7),
        BorderThickness = new Thickness(1),
        Background = new LinearGradientBrush(Color.FromRgb(0x10, 0x08, 0x20), Color.FromRgb(0x1E, 0x12, 0x38), 90),
        BorderBrush = new LinearGradientBrush(Color.FromRgb(0x05, 0x02, 0x0C), Color.FromRgb(0x45, 0x30, 0x70), 90),
    };

    private static Border Chip(string text, bool on, Color? accent = null)
    {
        Color a = accent ?? Pink;
        Border b = new()
        {
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 5, 5),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = on ? new LinearGradientBrush(Color.FromArgb(0xB0, a.R, a.G, a.B), Color.FromArgb(0x50, a.R, a.G, a.B), 90)
                : new LinearGradientBrush(Color.FromRgb(0x34, 0x26, 0x54), Color.FromRgb(0x22, 0x16, 0x3C), 90),
            BorderBrush = on ? new SolidColorBrush(a) : Br(0x5A, 0x46, 0x88),
            Child = Text(text, 11.5, on, on ? Brushes.White : Br(0xB8, 0xA8, 0xD8)),
        };
        if (on) b.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = a, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.55 };
        return b;
    }

    private static Border Swatch(Color c, bool on) => new()
    {
        Width = 22,
        Height = 22,
        CornerRadius = new CornerRadius(11),
        Margin = new Thickness(0, 0, 7, 5),
        BorderThickness = new Thickness(on ? 2 : 1),
        BorderBrush = on ? Brushes.White : Br(0x20, 0x10, 0x38),
        Background = new RadialGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 70)), c)
        { GradientOrigin = new Point(0.35, 0.3) },
        Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { Color = c, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 } : null,
    };

    private static Border Lcd(string text, double width = 70) => new()
    {
        Width = width,
        Padding = new Thickness(6, 2, 6, 2),
        CornerRadius = new CornerRadius(4),
        BorderThickness = new Thickness(1),
        Background = Br(0x0A, 0x05, 0x16),
        BorderBrush = Br(0x3A, 0x2A, 0x60),
        Child = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Br(0x7A, 0xF0, 0xFF), HorizontalAlignment = HorizontalAlignment.Center },
    };

    private static StackPanel Row(params UIElement[] items)
    {
        StackPanel p = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement i in items) p.Children.Add(i);
        return p;
    }

    private static Border Wrap(string title, string caption, params UIElement[] body)
    {
        StackPanel s = new() { Margin = new Thickness(14) };
        s.Children.Add(Text(title, 14, true));
        s.Children.Add(Text(caption, 11, false, Br(0x9A, 0x88, 0xC0)));
        foreach (UIElement b in body)
        {
            if (b is FrameworkElement f) f.Margin = new Thickness(0, 8, 0, 0);
            s.Children.Add(b);
        }

        Border outer = new()
        {
            Width = 380,
            Margin = new Thickness(0, 0, 14, 0),
            CornerRadius = new CornerRadius(10),
            VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x1A, 0x4A), Color.FromRgb(0x1A, 0x10, 0x30), 90),
            BorderBrush = Br(0x5A, 0x46, 0x88),
            BorderThickness = new Thickness(1),
            Child = s,
        };
        return outer;
    }

    private static Border Preview(Color accent, bool alt = true) => Inset(Row(
        new FaderControl { Horizontal = true, Alt = alt, Position = 0.42, Width = 180, Accent = accent },
        new Border { Width = 18 },
        Text("Decay time", 13, true)));

    private static StackPanel Labelled(string name, UIElement control)
    {
        StackPanel p = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        p.Children.Add(new TextBlock { Text = name, Width = 64, VerticalAlignment = VerticalAlignment.Center, Foreground = Br(0xB8, 0xA8, 0xD8), FontSize = 12 });
        p.Children.Add(control);
        return p;
    }

    private static StackPanel Buttons() => Row(Chip("Apply", true), Chip("Default", false), Chip("Remove", false), Chip("Cancel", false));

    private static Border A()
    {
        StackPanel kinds = Row(Chip("knob", false), Chip("fader", true), Chip("toggle", false), Chip("rotary", false), Chip("wave", false));
        WrapPanel colours = new();
        foreach (Color c in new[] { Pink, Cyan, Color.FromRgb(0xA8, 0x7B, 0xFF), Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0x5B, 0xE5, 0x9A), Color.FromRgb(0xFF, 0x5C, 0x5C) })
            colours.Children.Add(Swatch(c, c == Cyan));
        return Wrap("A  Preview, chips and swatches", "The control as it will be drawn; chips for the choices.",
            Preview(Cyan), Labelled("Control", kinds), Labelled("Style", Row(Chip("standard", false), Chip("alt", true))), Labelled("Color", colours),
            Labelled("Label", Lcd("Decay time", 180)), Labelled("Scale", new FaderControl { Horizontal = true, Position = 0.33, Width = 170, Accent = Cyan }),
            Labelled("Write in", Row(Chip("Block", true), Chip("Song", false), Chip("Project", false))), Buttons());
    }

    private static Border B()
    {
        UIElement KnobBox(string name, string value) => new StackPanel
        {
            Margin = new Thickness(0, 0, 14, 0),
            Children = { new Knob(name, 0.5, 0, 1, string.Empty, 2) { Tint = Cyan }, Text(value, 10, false, Br(0x7A, 0xF0, 0xFF)) }
        };
        return Wrap("B  Hardware panel", "Knobs and LCDs for the numbers, a rotary for the level.",
            Preview(Cyan), Row(KnobBox("Scale", "1.25"), KnobBox("Lowest", "0.5"), KnobBox("Highest", "5.0"),
                new StackPanel { Children = { new RotarySwitchControl { Labels = ["Block", "Song", "Project"], Index = 0, Accent = Cyan }, Text("Write in", 10, false, Br(0x9A, 0x88, 0xC0)) } }),
            Labelled("Control", Row(Chip("knob", false), Chip("fader", true), Chip("toggle", false))), Labelled("Style", Row(Chip("standard", false), Chip("alt", true))),
            Labelled("Label", Lcd("Decay time", 180)), Buttons());
    }

    private static Border C()
    {
        UIElement Card(string title, params UIElement[] rows)
        {
            StackPanel s = new() { Children = { Text(title, 11, true, Br(0x9A, 0x88, 0xC0)) } };
            foreach (UIElement x in rows) s.Children.Add(x);
            return Inset(s, 9);
        }

        WrapPanel colours = new();
        foreach (Color c in new[] { Pink, Cyan, Color.FromRgb(0xA8, 0x7B, 0xFF), Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0x5B, 0xE5, 0x9A) }) colours.Children.Add(Swatch(c, c == Pink));
        return Wrap("C  Cards", "Four inset cards: Look, Text, Range, Scope.",
            Card("LOOK", Preview(Cyan), Row(Chip("fader", true), Chip("alt", true), new Border { Width = 8 }, colours)),
            Card("TEXT", Row(Lcd("Decay time", 150), new Border { Width = 10 }, Lcd("Envelope", 110))),
            Card("RANGE", Row(Text("Scale ", 11), Lcd("1.25", 56), new Border { Width = 10 }, Text("Low ", 11), Lcd("0.5", 50), new Border { Width = 10 }, Text("High ", 11), Lcd("5", 50))),
            Card("SCOPE", Row(Chip("Block", true), Chip("Song", false), Chip("Project", false))), Buttons());
    }

    private static Border D()
    {
        ToggleControl on = new() { IsOn = true, Accent = Cyan };
        UIElement Line(string name, UIElement control) => Labelled(name, control);
        WaveSelectControl wave = new() { Shapes = [WaveShape.Sine, WaveShape.Triangle, WaveShape.Saw, WaveShape.Square], Index = 2, Accent = Cyan };
        return Wrap("D  Live strip", "The preview is the first row; every choice changes it at once.",
            Preview(Pink, false), Line("Control", wave), Line("Alt style", on), Line("Scale", new FaderControl { Horizontal = true, Position = 0.5, Width = 170, Accent = Pink }),
            Line("Color", Row(Swatch(Pink, true), Swatch(Cyan, false), Swatch(Color.FromRgb(0xA8, 0x7B, 0xFF), false), Swatch(Color.FromRgb(0xFF, 0xB3, 0x47), false))),
            Line("Label", Lcd("Decay time", 180)), Line("Write in", new RotarySwitchControl { Labels = ["Block", "Song", "Project"], Index = 1, Accent = Pink }), Buttons());
    }

    private static Border Tile(UIElement control, string name, bool on, bool fits = true)
    {
        Viewbox box = new() { Width = 64, Height = 52, Child = control, Stretch = Stretch.Uniform };
        StackPanel p = new()
        {
            Children = { box, new TextBlock { Text = name, FontSize = 10.5, Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = on ? Brushes.White : Br(0xB8, 0xA8, 0xD8) } }
        };
        return new Border
        {
            Width = 78,
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 6, 6),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(on ? 2 : 1),
            Child = p,
            Opacity = fits ? 1 : 0.3,
            BorderBrush = on ? new SolidColorBrush(Pink) : Br(0x4A, 0x38, 0x74),
            Background = on ? Br(0x3A, 0x1E, 0x58) : Br(0x20, 0x14, 0x3A),
            Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { Color = Pink, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.5 } : null,
        };
    }

    private static StackPanel Kinds(string on)
    {
        WrapPanel w = new();
        w.Children.Add(Tile(new Knob("", 0.6, 0, 1, "", 1) { Tint = null }, "knob", on == "knob"));
        w.Children.Add(Tile(new FaderControl { Horizontal = true, Position = 0.5, Width = 90 }, "fader", on == "fader"));
        w.Children.Add(Tile(new ToggleControl { IsOn = true }, "toggle", on == "toggle", false));
        w.Children.Add(Tile(new RotarySwitchControl { Labels = ["a", "b", "c"], Index = 1 }, "rotary", on == "rotary", false));
        w.Children.Add(Tile(new WaveSelectControl { Shapes = [WaveShape.Sine, WaveShape.Saw], Index = 1 }, "wave", on == "wave", false));
        return new StackPanel { Children = { w } };
    }

    private static Border Code(string text) => new()
    {
        Padding = new Thickness(8),
        CornerRadius = new CornerRadius(6),
        Background = Br(0x08, 0x04, 0x12),
        BorderBrush = Br(0x3A, 0x2A, 0x60),
        BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Foreground = Br(0x9A, 0xF0, 0xB8) },
    };

    private static Border Tabs(string on) => Inset(Row(Chip("Block", on == "Block"), Chip("Song", on == "Song"), Chip("Project", on == "Project")), 6);

    private static Border E()
    {
        StackPanel rail = new() { Width = 92, Margin = new Thickness(0, 8, 12, 0) };
        foreach ((string n, bool on) in new[] { ("Look", true), ("Text", false), ("Range", false), ("Scope", false) }) rail.Children.Add(Chip(n, on));
        StackPanel body = new() { Children = { Preview(Cyan), Kinds("fader"), Labelled("Style", Row(Chip("standard", false), Chip("alt", true))) } };
        WrapPanel c = new();
        foreach (Color col in new[] { Pink, Cyan, Color.FromRgb(0xA8, 0x7B, 0xFF), Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0x5B, 0xE5, 0x9A) }) c.Children.Add(Swatch(col, col == Cyan));
        body.Children.Add(Labelled("Color", c));
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(body, 1);
        g.Children.Add(rail);
        g.Children.Add(body);
        return Wrap("E  Side rail", "Sections on the left; one page at a time.", g, Buttons());
    }

    private static Border G()
    {
        WrapPanel c = new();
        foreach (Color col in new[] { Pink, Cyan, Color.FromRgb(0xA8, 0x7B, 0xFF), Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0x5B, 0xE5, 0x9A) }) c.Children.Add(Swatch(col, col == Pink));
        return Wrap("G  Popover on the control", "Opens next to the control; no window. Changes show on the control at once.",
            Row(Chip("knob", false), Chip("fader", true), Chip("alt", true)), c, new FaderControl { Horizontal = true, Position = 0.4, Width = 200, Accent = Pink },
            Row(Chip("Block", true), Chip("Song", false), Chip("Project", false)), Row(Chip("Default", false), Chip("Remove", false), Chip("More…", false)));
    }

    private static Border H()
    {
        WrapPanel c = new();
        foreach (Color col in new[] { Pink, Cyan, Color.FromRgb(0xA8, 0x7B, 0xFF), Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0x5B, 0xE5, 0x9A) }) c.Children.Add(Swatch(col, col == Cyan));
        return Wrap("H  Control gallery", "The five controls drawn as tiles; the ones that do not fit this parameter are dimmed.",
            Kinds("fader"), Row(Chip("standard", false), Chip("alt", true), new Border { Width = 10 }, c), Labelled("Label", Lcd("Decay time", 170)),
            Labelled("Scale", new FaderControl { Horizontal = true, Position = 0.33, Width = 170, Accent = Cyan }), Tabs("Block"), Buttons());
    }

    private static Border I()
    {
        return Wrap("I  Level tabs and the code", "Block, Song and Project are tabs; the line that gets written is shown as code.",
            Tabs("Song"), Preview(Cyan), Row(Chip("fader", true), Chip("alt", true), Chip("cyan", true, Cyan)),
            Labelled("Scale", new FaderControl { Horizontal = true, Position = 0.5, Width = 170, Accent = Cyan }),
            Code("ui \"a.b\" { decay fader alt color cyan scale 1.25 }"), Text("Written in the song. Every block of this plugin follows it.", 11, false, Br(0x9A, 0x88, 0xC0)),
            Buttons());
    }

    [ShotFact]
    public void The_second_round_of_mockups_is_drawn_when_a_picture_folder_is_set()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            StudioTheme.Apply(Application.Current.Resources, "neon");
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14), Background = Br(0x14, 0x0C, 0x26) };
            foreach (Border v in new[] { E(), G(), H(), I() }) row.Children.Add(v);
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            row.Arrange(new Rect(row.DesiredSize));
            row.UpdateLayout();
            RenderTargetBitmap bmp = new((int)Math.Ceiling(row.ActualWidth), (int)Math.Ceiling(row.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(row);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream file = File.Create(Path.Combine(dir, "dialog-mockups-2.png"));
            png.Save(file);
        });
    }

    [ShotFact]
    public void The_mockups_are_drawn_when_a_picture_folder_is_set()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        WpfThread.Run(() =>
        {
            StudioTheme.Apply(Application.Current.Resources, "neon");
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14), Background = Br(0x14, 0x0C, 0x26) };
            foreach (FrameworkElement v in new[] { A(), B(), C(), D() }) row.Children.Add(v);
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            row.Arrange(new Rect(row.DesiredSize));
            row.UpdateLayout();
            RenderTargetBitmap bmp = new((int)Math.Ceiling(row.ActualWidth), (int)Math.Ceiling(row.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(row);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using FileStream file = File.Create(Path.Combine(dir, "dialog-mockups.png"));
            png.Save(file);
        });
    }
}
