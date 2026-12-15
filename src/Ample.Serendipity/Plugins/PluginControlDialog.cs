using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Ample.Language;
using Ample.Plugins.Standard;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Plugins;

/// <summary>What the control dialog decided: where to write, and the words of the line (null removes the line of that level).</summary>
/// <param name="Level">block, song or project.</param>
/// <param name="Words">The words, or null to remove the line.</param>
internal sealed record ControlChoice(string Level, string? Words);

/// <summary>
/// The dialog of one control: a gallery of the controls, the style, the tint, the label, group, scale and bounds, with a preview and the line that gets written.
/// The level (block, song, project) is chosen at the top and decides where the line goes.
/// </summary>
internal sealed class PluginControlDialog : Window
{
    private readonly PluginParam param;
    private readonly string pluginId;
    private readonly Func<string, string> wordsAt;
    private readonly TextBox label = new(), group = new(), min = new(), max = new(), hex = new() { Width = 70, Height = 24 };
    private readonly StackPanel levels = new() { Orientation = Orientation.Horizontal };
    private readonly Border preview = new() { Padding = new Thickness(10), MinHeight = 64, CornerRadius = new CornerRadius(7) };
    private readonly WrapPanel gallery = new(), styles = new();
    private readonly FaderControl scaleFader = new() { Horizontal = true, Width = 170 };
    private readonly TextBlock scaleText = new() { Width = 36 };
    private readonly TextBlock code = new() { FontFamily = new FontFamily("Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private string level = "block";
    private string? kind, style, color;
    private double? scale;
    private bool filling;

    internal PluginControlDialog(PluginParam param, string pluginId, Func<string, string> wordsAt)
    {
        this.param = param;
        this.pluginId = pluginId;
        this.wordsAt = wordsAt;
        Title = "Control · " + param.Name;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 400;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        error.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        hex.ToolTip = "Own color: #RRGGBB";
        scaleFader.Committed += v =>
        {
            scale = Math.Round(PluginUi.MinScale + (v * (PluginUi.MaxScale - PluginUi.MinScale)), 2);
            Refresh();
        };
        foreach (TextBox box in new[] { label, group, min, max, hex })
        {
            Lcd(box);
            box.TextChanged += (_, _) =>
            {
                if (!filling) Refresh();
            };
        }

        StackPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(levels);
        root.Children.Add(Spaced(preview, 10));
        root.Children.Add(Spaced(gallery, 10));
        root.Children.Add(Row("Style", styles));
        root.Children.Add(Row("Color", Colors(), WithHint(hex, "#RRGGBB")));
        root.Children.Add(Row("Label", Tip(label, 200, "The name above the control")));
        root.Children.Add(Row("Group", Tip(group, 200, "The title it is shown under")));
        root.Children.Add(Row("Scale", scaleFader, Readout(scaleText), Chip("Reset", false, () => SetScale(null), "Back to the size of the plugin")));
        root.Children.Add(Row("Range", Tip(min, 70, $"Lowest, not below {Number(param.Min)}"), To(),
            Tip(max, 70, $"Highest, not above {Number(param.Max)}")));
        Border codeBox = new()
        {
            Child = code,
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 10, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)),
        };
        code.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xF0, 0xB8));
        root.Children.Add(codeBox);
        root.Children.Add(error);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Chip("Apply", true, Apply));
        buttons.Children.Add(Chip("Default", false, () => Done(new ControlChoice(level, "default")), "The plugin's own look: what the levels below say is dropped"));
        buttons.Children.Add(Chip("Remove", false, () => Done(new ControlChoice(level, null)), "Take the line of this level away"));
        buttons.Children.Add(Chip("Cancel", false, () => DialogResult = false));
        root.Children.Add(buttons);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) DialogResult = false;
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) Apply();
        };
        Load("block");
    }

    internal ControlChoice? Choice { get; private set; }

    // a recessed display with lit text, like the readouts of the controls; the template is made per box (a template belongs to its thread)
    private static void Lcd(TextBox box)
    {
        box.Template = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>"
            + "<Border x:Name='b' CornerRadius='5' BorderThickness='1' Background='#FF0A0516' BorderBrush='#FF3A2A60' Padding='6,3'>"
            + "<ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border>"
            + "<ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#FF7AF0FF'/></Trigger>"
            + "</ControlTemplate.Triggers></ControlTemplate>");
        box.Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0xF0, 0xFF));
        box.CaretBrush = box.Foreground;
        box.FontFamily = new FontFamily("Consolas");
        box.FontSize = 12;
        box.Height = 26;
        box.VerticalContentAlignment = VerticalAlignment.Center;
    }

    private static Border Readout(TextBlock text)
    {
        text.Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0xF0, 0xFF));
        text.FontFamily = new FontFamily("Consolas");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Child = text,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(10, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x05, 0x16)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x60)),
        };
    }

    // a faint word in an empty box
    private static Grid WithHint(TextBox box, string hint)
    {
        TextBlock h = new()
        {
            Text = hint,
            IsHitTestVisible = false,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Opacity = 0.4,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        box.TextChanged += (_, _) => h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return new Grid { VerticalAlignment = VerticalAlignment.Top, Children = { box, h } };
    }

    private static TextBlock To()
    {
        TextBlock t = new() { Text = " to ", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return t;
    }

    private static string Number(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static FrameworkElement Spaced(FrameworkElement e, double top)
    {
        e.Margin = new Thickness(0, top, 0, 0);
        return e;
    }

    private static TextBox Tip(TextBox box, double width, string tip)
    {
        box.Width = width;
        box.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(box, tip);
        return box;
    }

    private static StackPanel Row(string name, params UIElement[] items)
    {
        StackPanel p = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        TextBlock t = new() { Text = name, Width = 56, FontSize = 11.5, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        p.Children.Add(t);
        foreach (UIElement i in items) p.Children.Add(i);
        return p;
    }

    private Color Accent() => Skin.ThemeAccent(this);

    // a pill the person can click: lit with the accent when chosen
    private Border Chip(string text, bool on, Action click, string? tip = null)
    {
        Color a = Accent();
        Border b = new()
        {
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 5, 5),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Background = new SolidColorBrush(on ? Color.FromArgb(0x70, a.R, a.G, a.B) : Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),
            BorderBrush = on ? new SolidColorBrush(a) : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            ToolTip = tip,
            Child = new TextBlock { Text = text, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal },
        };
        ((TextBlock)b.Child).SetResourceReference(TextBlock.ForegroundProperty, "Text");
        b.MouseLeftButtonUp += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        return b;
    }

    private Border Tile(UIElement control, string name, string chosen)
    {
        bool fits = PluginControlHints.Fits(name, param), on = chosen == name;
        Color a = Accent();
        control.IsHitTestVisible = false;
        TextBlock caption = new() { Text = name, FontSize = 10.5, Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Border b = new()
        {
            Width = 66,
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 6, 6),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(on ? 2 : 1),
            Opacity = fits ? 1 : 0.3,
            Cursor = fits ? Cursors.Hand : Cursors.No,
            BorderBrush = on ? new SolidColorBrush(a) : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            Background = new SolidColorBrush(on ? Color.FromArgb(0x50, a.R, a.G, a.B) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            ToolTip = fits ? name : name + ": " + Why(name),
            Child = new StackPanel { Children = { new Viewbox { Width = 56, Height = 48, Child = control, Stretch = Stretch.Uniform }, caption } },
        };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        if (fits)
        {
            b.MouseLeftButtonUp += (_, _) =>
            {
                kind = on ? null : name;
                Refresh();
            };
        }

        return b;
    }

    private static string Why(string kind) => kind switch
    {
        "toggle" => "needs two labels, or a range of 0 to 1 in whole steps",
        "rotary" or "wave" => "needs two or more labels",
        _ => "not for a parameter with two labels",
    };

    private WrapPanel Colors()
    {
        WrapPanel w = new() { Width = 240 };
        foreach (string name in PluginUi.Palette.Keys) w.Children.Add(Swatch(name));
        return w;
    }

    private Border Swatch(string name)
    {
        (byte r, byte g, byte b) = PluginUi.Palette[name];
        Color c = Color.FromRgb(r, g, b);
        bool on = color == name;
        Border s = new()
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 0, 7, 5),
            BorderThickness = new Thickness(on ? 2 : 1),
            Cursor = Cursors.Hand,
            BorderBrush = on ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)),
            ToolTip = name,
            Tag = name,
            Background = new RadialGradientBrush(Color.FromRgb((byte)Math.Min(255, r + 70), (byte)Math.Min(255, g + 70), (byte)Math.Min(255, b + 70)), c) { GradientOrigin = new Point(0.35, 0.3) },
            Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { Color = c, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 } : null,
        };
        System.Windows.Automation.AutomationProperties.SetName(s, name);
        s.MouseLeftButtonUp += (_, _) =>
        {
            color = on ? null : name;
            filling = true;
            try
            {
                hex.Text = string.Empty;
            }
            finally
            {
                filling = false;
            }

            Refresh();
        };
        return s;
    }

    private void SetScale(double? value)
    {
        scale = value;
        Refresh();
    }

    // takes the line of a level into the fields
    private void Load(string next)
    {
        level = next;
        UiSpec spec = PluginUi.Parse(wordsAt(next), out _);
        filling = true;
        kind = spec.Kind is { } k && PluginControlHints.Fits(k, param) ? k : null;
        style = spec.Style;
        scale = spec.Scale;
        label.Text = spec.Label ?? string.Empty;
        group.Text = spec.Group ?? string.Empty;
        min.Text = spec.Min is { } lo ? Number(lo) : string.Empty;
        max.Text = spec.Max is { } hi ? Number(hi) : string.Empty;
        bool named = spec.Color is { } c && PluginUi.Palette.ContainsKey(c);
        color = named ? spec.Color : null;
        hex.Text = !named && spec.Color is { } own ? own : string.Empty;
        filling = false;
        Refresh();
    }

    // the words of the line: only what was chosen
    private string? Words(out string? problem)
    {
        problem = null;
        List<string> words = [];
        if (kind is not null) words.Add(kind);
        if (style is not null) words.Add(style);
        foreach ((string word, string text) in new[] { ("label", label.Text), ("group", group.Text) })
        {
            string t = text.Trim();
            if (t.Length == 0) continue;
            if (t.IndexOfAny(['"', ';', '{', '}']) >= 0) problem = $"{word}: no quote, semicolon or brace.";
            words.Add($"{word} \"{t}\"");
        }

        if (scale is { } z) words.Add("scale " + Number(z));
        foreach ((string word, string text) in new[] { ("min", min.Text), ("max", max.Text) })
        {
            string t = text.Trim();
            if (t.Length == 0) continue;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) problem = $"{word}: {t} is not a number.";
            words.Add($"{word} {t}");
        }

        string tint = color ?? (hex.Text.Trim().Length > 0 ? "\"" + hex.Text.Trim() + "\"" : string.Empty);
        if (hex.Text.Trim().Length > 0 && color is null && !PluginUi.TryColor(hex.Text, out _)) problem = "Color: a name of the palette or #RRGGBB.";
        if (tint.Length > 0) words.Add("color " + tint);
        if (words.Count == 0) return null;
        string line = string.Join(' ', words);
        problem ??= PluginUi.Problem(param.ToSchema(), line);
        return line;
    }

    private string CodeLine(string? words) => (level switch
    {
        "song" => $"ui \"{pluginId}\" {{ {param.Id} {words} }}",
        "project" => $"\"parameterUi\": {{ \"{pluginId}/{param.Id}\": \"{words}\" }}",
        _ => $"ui {{ {param.Id} {words} }}",
    }).Replace("  ", " ", StringComparison.Ordinal);

    private void Refresh()
    {
        string? words = Words(out string? problem);
        string chosen = kind ?? string.Empty;
        levels.Children.Clear();
        foreach ((string name, string key, string tip) in new[]
        {
            ("Block", "block", "This block only"), ("Song", "song", "Every block of this plugin in the song"), ("Project", "project", "Every song of the project"),
        })
        {
            levels.Children.Add(Chip(name, level == key, () => Load(key), tip));
        }

        gallery.Children.Clear();
        gallery.Children.Add(Tile(new Knob(string.Empty, 0.6, 0, 1, string.Empty, 1), "knob", chosen));
        gallery.Children.Add(Tile(new FaderControl { Horizontal = true, Position = 0.5, Width = 90 }, "fader", chosen));
        gallery.Children.Add(Tile(new ToggleControl { IsOn = true }, "toggle", chosen));
        gallery.Children.Add(Tile(new RotarySwitchControl { Labels = ["a", "b", "c"], Index = 1 }, "rotary", chosen));
        gallery.Children.Add(Tile(new WaveSelectControl { Shapes = [WaveShape.Sine, WaveShape.Saw], Index = 1 }, "wave", chosen));
        styles.Children.Clear();
        styles.Children.Add(Chip("standard", style == "standard", () => ToggleStyle("standard")));
        styles.Children.Add(Chip("alt", style == "alt", () => ToggleStyle("alt")));
        scaleFader.Position = ((scale ?? 1) - PluginUi.MinScale) / (PluginUi.MaxScale - PluginUi.MinScale);
        scaleText.Text = scale is { } z ? Number(z) : "1";
        preview.Child = PluginControls.Preview(param, PluginUi.Parse(words ?? string.Empty, out _));
        preview.Background = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0));
        code.Text = words is null ? "(nothing chosen)" : CodeLine(words);
        error.Text = problem ?? string.Empty;
        RefreshSwatches();
    }

    private void ToggleStyle(string value)
    {
        style = style == value ? null : value;
        Refresh();
    }

    private void RefreshSwatches()
    {
        foreach (Border s in FindSwatches(this))
        {
            bool on = (string)s.Tag == color;
            s.BorderThickness = new Thickness(on ? 2 : 1);
            s.BorderBrush = on ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
        }
    }

    private static IEnumerable<Border> FindSwatches(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { Tag: string } b) yield return b;
            foreach (Border inner in FindSwatches(child)) yield return inner;
        }
    }

    private void Apply()
    {
        string? words = Words(out string? problem);
        if (problem is not null)
        {
            error.Text = problem;
            return;
        }

        if (words is null)
        {
            error.Text = "Nothing chosen. Use Default or Remove.";
            return;
        }

        Done(new ControlChoice(level, words));
    }

    private void Done(ControlChoice choice)
    {
        if (choice.Level == "project" && !StudioMessage.Confirm(this, "Write in the project",
            "Every song of this project that uses the plugin shows the control this way. A song or a block can still override it.",
            "OK", "Cancel")) return;
        Choice = choice;
        DialogResult = true;
    }
}
