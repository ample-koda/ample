using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A colour that can be chosen for a sound.</summary>
/// <param name="Label">Its name for the person.</param>
/// <param name="Colour">What is drawn.</param>
/// <param name="Value">What the song says.</param>
internal sealed record ColourChoice(string Label, Color Colour, string Value);

/// <summary>What was chosen in <see cref="NameColourWindow"/>.</summary>
/// <param name="Name">The name, trimmed.</param>
/// <param name="Colour">The value of the colour, or null for none.</param>
internal sealed record NameColour(string Name, string? Colour);

/// <summary>The name and the colour of a channel, a block or a line in one small window. Enter is OK, Escape is Cancel.</summary>
internal sealed class NameColourWindow : Window
{
    private const int PerRow = 8;
    private const double Dot = 32;

    // made per window: a template belongs to the thread that made it
    private const string DotTemplate = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='RadioButton'>"
        + "<Border x:Name='Ring' CornerRadius='15' BorderThickness='2' BorderBrush='Transparent' Background='Transparent'><Ellipse Margin='3' Fill='{TemplateBinding Background}' /></Border>"
        + "<ControlTemplate.Triggers>"
        + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Ring' Property='BorderBrush' Value='{DynamicResource Muted}' /></Trigger>"
        + "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Ring' Property='BorderBrush' Value='{DynamicResource Accent}' /></Trigger>"
        + "<Trigger Property='IsChecked' Value='True'><Setter TargetName='Ring' Property='BorderBrush' Value='{DynamicResource Text}' /></Trigger>"
        + "</ControlTemplate.Triggers></ControlTemplate>";

    // a ring with a line through it
    private static readonly string ResetTemplate = DotTemplate.Replace(
        "<Ellipse Margin='3' Fill='{TemplateBinding Background}' />",
        "<Grid Margin='4'><Ellipse Stroke='{DynamicResource Muted}' StrokeThickness='1.5' Fill='Transparent' />"
            + "<Path Data='M4 16L16 4' Stroke='{DynamicResource Muted}' StrokeThickness='1.5' /></Grid>",
        StringComparison.Ordinal);

    // all hues, with the chosen colour in the middle
    private static readonly string CustomTemplate = DotTemplate.Replace(
        "<Ellipse Margin='3' Fill='{TemplateBinding Background}' />",
        "<Grid Margin='3'><Ellipse><Ellipse.Fill><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='#FF4D4D' Offset='0' /><GradientStop Color='#FFD24D' Offset='0.25' />"
            + "<GradientStop Color='#4DDB7A' Offset='0.5' /><GradientStop Color='#4DA3FF' Offset='0.75' /><GradientStop Color='#C44DFF' Offset='1' /></LinearGradientBrush></Ellipse.Fill></Ellipse>"
            + "<Ellipse Margin='6' Fill='{TemplateBinding Background}' /></Grid>",
        StringComparison.Ordinal);

    private readonly List<(RadioButton Button, string? Value)> dots = [];
    private readonly string? before;

    /// <summary>Initializes a new instance of the <see cref="NameColourWindow"/> class.</summary>
    /// <param name="title">The title.</param>
    /// <param name="name">The name now.</param>
    /// <param name="hint">What a name can be.</param>
    /// <param name="palette">The colours.</param>
    /// <param name="colour">The value of the colour now, or null.</param>
    /// <param name="rename">Whether the name can change.</param>
    public NameColourWindow(string title, string name, string hint, IReadOnlyList<ColourChoice> palette, string? colour, bool rename = true)
    {
        ArgumentNullException.ThrowIfNull(palette);
        before = string.IsNullOrEmpty(colour) ? null : colour;
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        AutomationProperties.SetName(this, title);

        StackPanel all = new() { Margin = new Thickness(14) };
        all.Children.Add(Label("Name"));
        NameBox = new TextBox { Text = name, MaxLength = 64, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(4, 2, 4, 2) };
        NameBox.IsEnabled = rename;
        AutomationProperties.SetName(NameBox, "Name");
        all.Children.Add(NameBox);
        TextBlock says = Label(hint);
        says.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        says.Margin = new Thickness(0, 0, 0, 10);
        all.Children.Add(says);

        all.Children.Add(Label("Colour"));
        ControlTemplate dot = (ControlTemplate)XamlReader.Parse(DotTemplate);
        WrapPanel row = new() { Width = PerRow * Dot, Margin = new Thickness(0, 2, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (ColourChoice choice in palette)
        {
            RadioButton button = new()
            {
                GroupName = "colour",
                Template = dot,
                Width = Dot,
                Height = Dot,
                Background = new SolidColorBrush(choice.Colour),
                ToolTip = choice.Label,
                IsChecked = string.Equals(choice.Value, before, StringComparison.OrdinalIgnoreCase),
            };
            AutomationProperties.SetName(button, choice.Label);
            dots.Add((button, choice.Value));
            row.Children.Add(button);
        }

        // a colour of one's own, and the default colour
        Color? own = dots.Exists(d => d.Button.IsChecked == true) ? null : Read(before);
        Custom = new RadioButton
        {
            GroupName = "colour",
            Template = (ControlTemplate)XamlReader.Parse(CustomTemplate),
            Width = Dot,
            Height = Dot,
            Background = Brushes.Transparent,
            ToolTip = "Custom colour",
        };
        AutomationProperties.SetName(Custom, "Custom colour");
        row.Children.Add(Custom);
        RadioButton none = new()
        {
            GroupName = "colour",
            Template = (ControlTemplate)XamlReader.Parse(ResetTemplate),
            Width = Dot,
            Height = Dot,
            ToolTip = "Default colour",
            IsChecked = before is null,
        };
        AutomationProperties.SetName(none, "Default colour");
        dots.Add((none, null));
        row.Children.Add(none);
        Picker = new ColourPicker { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 4) };
        Picker.Changed += () => Custom.Background = new SolidColorBrush(Picker.Colour);
        Color? last = own ?? (dots.Find(d => d.Button.IsChecked == true).Button?.Background as SolidColorBrush)?.Color;   // the picker starts from the colour of now
        foreach ((RadioButton button, string? value) in dots) if (value is not null) button.Checked += (_, _) => last = ((SolidColorBrush)button.Background).Color;
        Custom.Checked += (_, _) =>
        {
            if (last is { } start) Picker.Colour = start;
            Custom.Background = new SolidColorBrush(Picker.Colour);
            Picker.Visibility = Visibility.Visible;
        };
        Custom.Unchecked += (_, _) => Picker.Visibility = Visibility.Collapsed;
        if (own is not null) Custom.IsChecked = true;

        all.Children.Add(row);
        all.Children.Add(Picker);

        Button ok = new() { Content = "OK", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) }, cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => DialogResult = true;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        all.Children.Add(buttons);
        Content = all;
        Loaded += (_, _) =>
        {
            if (!rename)
            {
                (Custom.IsChecked == true ? Custom : dots.Find(d => d.Button.IsChecked == true).Button ?? dots[0].Button).Focus();
                return;
            }

            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>Gets the colours a block can have: those that the language knows.</summary>
    internal static IReadOnlyList<ColourChoice> BlockColours { get; } = [.. BlockTints.All.Select(t => new ColourChoice(BlockTints.LabelOf(t.Name), t.Colour, t.Name))];

    /// <summary>Gets the colours a channel of a sequencer can have: those of the blocks, as a sequence writes them.</summary>
    internal static IReadOnlyList<ColourChoice> ChannelColours { get; } =
        [.. BlockTints.All.Select(t => new ColourChoice(BlockTints.LabelOf(t.Name), t.Colour, BlockTints.Hex(t.Colour)))];

    /// <summary>Gets the field with the name.</summary>
    internal TextBox NameBox { get; }

    /// <summary>Gets the dot of a colour of one's own.</summary>
    internal RadioButton Custom { get; }

    /// <summary>Gets the picker of that colour, which shows while its dot is chosen.</summary>
    internal ColourPicker Picker { get; }

    /// <summary>Gets the buttons of the colours with their values; the last one is the default colour.</summary>
    internal IReadOnlyList<(RadioButton Button, string? Value)> Dots => dots;

    /// <summary>Gets what is chosen now; a colour that is none of the palette stays until another one is chosen.</summary>
    internal NameColour Chosen
    {
        get
        {
            if (Custom.IsChecked == true) return new NameColour(NameBox.Text.Trim(), BlockTints.Hex(Picker.Colour));
            int at = dots.FindIndex(d => d.Button.IsChecked == true);
            return new NameColour(NameBox.Text.Trim(), at < 0 ? before : dots[at].Value);
        }
    }

    /// <summary>Asks a name and a colour.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="name">The name now.</param>
    /// <param name="hint">What a name can be.</param>
    /// <param name="palette">The colours.</param>
    /// <param name="colour">The value of the colour now, or null.</param>
    /// <param name="rename">Whether the name can change.</param>
    /// <returns>The choice, or null when the person cancelled.</returns>
    public static NameColour? Ask(Window? owner, string title, string name, string hint, IReadOnlyList<ColourChoice> palette, string? colour, bool rename = true)
    {
        NameColourWindow window = new(title, name, hint, palette, colour, rename)
        {
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        return window.ShowDialog() == true ? window.Chosen : null;
    }

    /// <summary>Reads a colour as a sequence writes it.</summary>
    /// <param name="written">The text (<c>#rrggbb</c>).</param>
    /// <returns>The colour, or null.</returns>
    internal static Color? Read(string? written) =>
        written is { Length: 7 } && written[0] == '#' && int.TryParse(written.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;

    private static TextBlock Label(string text)
    {
        TextBlock label = new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = PerRow * Dot, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return label;
    }
}
