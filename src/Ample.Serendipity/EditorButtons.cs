using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The buttons of the editor windows in the look the project chooses (<c>settings.look</c>): <c>default</c> are hardware keys (a dark gradient, a light top
/// edge, a shadow; pressed or on they sink in), <c>metal</c> is brushed metal with dark text. A button's own Background or BorderBrush still wins.
/// </summary>
public static class EditorButtons
{
    // normal top, normal bottom, pressed top, pressed bottom, border, text, text when on, top edge
    private static readonly Dictionary<string, string[]> Plain = new(StringComparer.Ordinal)
    {
        [ProjectLooks.Default] = ["#FF4D4358", "#FF2C2533", "#FF221B28", "#FF2F2738", "#FF0A070D", "#FFF2EAFF", "#FFFFD0EA", "#33FFFFFF"],
        [ProjectLooks.Metal] = ["#FFE9E5EE", "#FF9D95A8", "#FF9D95A8", "#FFC8C2CF", "#FF2A2330", "#FF1D1724", "#FF6A1040", "#FFFFFFFF"],
    };

    private static readonly Dictionary<string, string[]> Main = new(StringComparer.Ordinal)
    {
        [ProjectLooks.Default] = ["#FFFF5FB0", "#FFB52D78", "#FFB52D78", "#FFD94A97", "#FF3A0B26", "#FFFFFFFF", "#FFFFFFFF", "#66FFFFFF"],
        [ProjectLooks.Metal] = ["#FFFF8FCA", "#FFC23382", "#FFC23382", "#FFF06AB4", "#FF3A0B26", "#FFFFFFFF", "#FFFFFFFF", "#AAFFFFFF"],
    };

    /// <summary>Gives a window's buttons and toggle buttons the look.</summary>
    /// <param name="window">The window.</param>
    /// <param name="look">A name of <see cref="ProjectLooks.All"/>; an unknown one is the default.</param>
    public static void Apply(FrameworkElement window, string look)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.Resources[typeof(Button)] = Make("Button", Colours(Plain, look));
        window.Resources[typeof(ToggleButton)] = Make("ToggleButton", Colours(Plain, look));
    }

    // the text colour sits on the template's content, not on Foreground: a button with a template of its own (a lit card toggle) keeps the app's text colour;
    // a button without a border (a colour dot, a bare icon) gets no top edge and no shadow
    private static Style? appButton, appToggle;

    /// <summary>Gets the look of the open project (the default before one opens): the option cards draw their choice strips in it.</summary>
    public static string Current { get; private set; } = ProjectLooks.Default;

    private static readonly Dictionary<string, ControlTemplate> SegmentTemplates = new(StringComparer.Ordinal);

    /// <summary>
    /// A strip of choices (one word is chosen), compact: the default look is a row of keys with a led on top, the chosen one sunk in with its led lit (S2);
    /// metal is a slot with a metal slider on the chosen word (S3).
    /// </summary>
    /// <param name="choices">The toggle buttons, one per choice; their template is set here.</param>
    /// <param name="into">The border to fill (made when left out).</param>
    /// <returns>The strip.</returns>
    public static Border Strip(IEnumerable<ToggleButton> choices, Border? into = null)
    {
        ArgumentNullException.ThrowIfNull(choices);
        bool metal = Current == ProjectLooks.Metal;
        WrapPanel row = new();   // wraps in a narrow card: a word is never cut off at the edge
        foreach (ToggleButton b in choices)
        {
            b.Template = SegmentTemplate(Current);
            b.Padding = new Thickness(10, 3, 10, 3);
            b.FontSize = 11;
            b.MinHeight = 0;
            row.Children.Add(b);
        }

        Border strip = into ?? new Border();
        strip.Child = row;
        strip.HorizontalAlignment = HorizontalAlignment.Left;
        strip.VerticalAlignment = VerticalAlignment.Top;   // a taller cell must not stretch the strip below its keys
        if (metal)
        {
            strip.Background = Groove;   // a milled groove: dark at the top, the panel's light edge at the bottom
            strip.BorderBrush = GrooveEdge;
            strip.BorderThickness = new Thickness(1);
            strip.CornerRadius = new CornerRadius(10);
            strip.Padding = new Thickness(1);
        }
        else
        {
            strip.BorderBrush = Brush("#FF000000");
            strip.BorderThickness = new Thickness(1, 1, 0, 1);
            strip.CornerRadius = new CornerRadius(3);
        }

        return strip;
    }

    /// <summary>
    /// A drop-down of an option card in the look of the project: an LCD window with the value in light pink (D1), or a metal key with dark text (D2).
    /// The arrow stays the one of the app's drop-down, at the right end.
    /// </summary>
    /// <param name="box">The drop-down.</param>
    public static void Choice(ComboBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.MinHeight = 22;
        box.FontSize = 11;
        box.Padding = new Thickness(8, 2, 24, 2);
        if (Current == ProjectLooks.Metal)
        {
            box.Background = Gradient("#FFE9E5EE", "#FF9D95A8");
            box.BorderBrush = Brush("#FF4A4250");
            box.Foreground = Brush("#FF1D1724");
            box.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            box.Background = Brush("#FF07050A");
            box.BorderBrush = Brush("#FF3A3045");
            box.Foreground = Brush("#FFFFD6EE");
            box.FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas");
        }
    }

    /// <summary>A text box of an option card in the look of the project: the LCD window of the drop-downs (D1), or metal with dark text (D2); 22 px high.</summary>
    /// <param name="box">The text box.</param>
    public static void Field(TextBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.MinHeight = 22;
        box.FontSize = 11;
        box.Padding = new Thickness(6, 1, 6, 1);
        box.BorderThickness = new Thickness(1);
        bool metal = Current == ProjectLooks.Metal;
        box.Background = metal ? Gradient("#FFE9E5EE", "#FFC9C3D0") : Brush("#FF07050A");
        box.BorderBrush = Brush(metal ? "#FF4A4250" : "#FF3A3045");
        box.Foreground = Brush(metal ? "#FF1D1724" : "#FFFFD6EE");
        box.CaretBrush = box.Foreground;
        box.FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas");
    }

    private static readonly Dictionary<string, ControlTemplate> PowerTemplates = new(StringComparer.Ordinal);

    /// <summary>A small power key for a card's header: round with a pink ring when on (P1), or a grey metal key with a lit led when on (P2, metal).</summary>
    /// <returns>The key; IsChecked is on.</returns>
    public static ToggleButton Power()
    {
        if (!PowerTemplates.TryGetValue(Current, out ControlTemplate? template))
        {
            const string Glyph = """
                <Path x:Name="Glyph" Data="M8.2,7.45 A4.6,4.6 0 1 0 13.8,7.45 M11,5.1 L11,10.5" StrokeThickness="1.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round"
                      Width="22" Height="22" Stretch="None" Stroke="#FF6F6380" />
                """;
            string round = $"""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
                  <Grid Width="22" Height="22" Background="Transparent">
                    <Ellipse x:Name="Ring" Stroke="#FF000000" StrokeThickness="1">
                      <Ellipse.Fill><RadialGradientBrush GradientOrigin="0.4,0.3"><GradientStop Color="#FF4D4358" Offset="0"
                          /><GradientStop Color="#FF221B28" Offset="1" /></RadialGradientBrush></Ellipse.Fill>
                    </Ellipse>
                    GLYPH
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True">
                      <Setter TargetName="Ring" Property="Stroke" Value="#FFFF4FA8" />
                      <Setter TargetName="Ring" Property="StrokeThickness" Value="1.5" />
                      <Setter TargetName="Ring" Property="Effect"><Setter.Value><DropShadowEffect ShadowDepth="0" BlurRadius="8" Color="#FFFF4FA8" Opacity="1" /></Setter.Value></Setter>
                      <Setter TargetName="Glyph" Property="Stroke" Value="#FFFFD0EA" />
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Ring" Property="Opacity" Value="0.85" /></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
                """;
            string key = $"""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
                  <Grid Width="22" Height="22">
                    <Border x:Name="Face" CornerRadius="4" BorderBrush="#FF4A4250" BorderThickness="1">
                      <Border.Background><LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFD9D5DE" Offset="0"
                          /><GradientStop Color="#FF8E8698" Offset="1" /></LinearGradientBrush></Border.Background>
                      <Border.Effect><DropShadowEffect ShadowDepth="1" BlurRadius="3" Opacity="0.7" Color="Black" /></Border.Effect>
                    </Border>
                    <Border x:Name="Led" Height="1.5" VerticalAlignment="Top" Margin="4,1.5,4,0" CornerRadius="1" Background="#FF6F6878" />
                    GLYPH
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True">
                      <Setter TargetName="Led" Property="Background" Value="#FFFF4FA8" />
                      <Setter TargetName="Led" Property="Effect"><Setter.Value><DropShadowEffect ShadowDepth="0" BlurRadius="6" Color="#FFFF4FA8" Opacity="1" /></Setter.Value></Setter>
                      <Setter TargetName="Glyph" Property="Stroke" Value="#FF1D1724" />
                      <Setter TargetName="Face" Property="Background"><Setter.Value><LinearGradientBrush StartPoint="0,0"
                          EndPoint="0,1"><GradientStop Color="#FFB8B2BF" Offset="0" /><GradientStop Color="#FFA59EAE" Offset="1"
                          /></LinearGradientBrush></Setter.Value></Setter>
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Face" Property="Opacity" Value="0.9" /></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
                """;
            template = (ControlTemplate)XamlReader.Parse(Current == ProjectLooks.Metal
                ? key.Replace("GLYPH", Glyph.Replace(" />", " RenderTransform=\"1,0,0,1,0,1.5\" />", StringComparison.Ordinal), StringComparison.Ordinal)   // below the led
                : round.Replace("GLYPH", Glyph, StringComparison.Ordinal));
            template.Seal();
            PowerTemplates[Current] = template;
        }

        return new ToggleButton { Template = template, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
    }

    private static readonly System.Windows.Media.Brush Groove = Gradient("#FF120D17", "#FF231B2B");
    private static readonly System.Windows.Media.Brush GrooveEdge = Gradient("#FF050307", "#FF4A4055");

    private static System.Windows.Media.Brush Gradient(string top, string bottom)
    {
        System.Windows.Media.LinearGradientBrush b = new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(top),
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(bottom), 90);
        b.Freeze();
        return b;
    }

    private static System.Windows.Media.Brush Brush(string hex)
    {
        System.Windows.Media.SolidColorBrush b = new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static ControlTemplate SegmentTemplate(string look)
    {
        if (SegmentTemplates.TryGetValue(look, out ControlTemplate? made)) return made;
        string key = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
              <Grid>
                <Border x:Name="Face" BorderBrush="#FF000000" BorderThickness="0,0,1,0">
                  <Border.Background><LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FF4D4358" Offset="0"
                      /><GradientStop Color="#FF2C2533" Offset="1" /></LinearGradientBrush></Border.Background>
                </Border>
                <Border x:Name="Down" BorderBrush="#FF000000" BorderThickness="0,0,1,0" Visibility="Collapsed">
                  <Border.Background><LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FF1B1520" Offset="0"
                      /><GradientStop Color="#FF2F2738" Offset="1" /></LinearGradientBrush></Border.Background>
                </Border>
                <Border x:Name="Led" Height="2" VerticalAlignment="Top" Margin="0,0,1,0" Background="#FF3A3045" />
                <Border x:Name="Hover" Background="#14FFFFFF" Visibility="Collapsed" />
                <ContentPresenter x:Name="Text" Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center" TextElement.Foreground="#FFE6DCF2" />
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Hover" Property="Visibility" Value="Visible" /></Trigger>
                <Trigger Property="IsChecked" Value="True">
                  <Setter TargetName="Down" Property="Visibility" Value="Visible" />
                  <Setter TargetName="Led" Property="Background" Value="#FFFF4FA8" />
                  <Setter TargetName="Led" Property="Effect"><Setter.Value><DropShadowEffect ShadowDepth="0" BlurRadius="6" Color="#FFFF4FA8" Opacity="1" /></Setter.Value></Setter>
                  <Setter TargetName="Text" Property="TextElement.Foreground" Value="#FFFFD0EA" />
                  <Setter TargetName="Text" Property="RenderTransform"><Setter.Value><TranslateTransform Y="1" /></Setter.Value></Setter>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        string slider = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
              <Grid>
                <Border x:Name="Slide" CornerRadius="8" Visibility="Collapsed">
                  <Border.Background><LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="#FFE9E5EE" Offset="0"
                      /><GradientStop Color="#FF9D95A8" Offset="1" /></LinearGradientBrush></Border.Background>
                  <Border.Effect><DropShadowEffect ShadowDepth="1" BlurRadius="3" Opacity="0.8" Color="Black" /></Border.Effect>
                </Border>
                <Border x:Name="Hover" CornerRadius="8" Background="#12FFFFFF" Visibility="Collapsed" />
                <ContentPresenter x:Name="Text" Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center" TextElement.Foreground="#FF8D80A0" />
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Hover" Property="Visibility" Value="Visible" /></Trigger>
                <Trigger Property="IsChecked" Value="True">
                  <Setter TargetName="Slide" Property="Visibility" Value="Visible" />
                  <Setter TargetName="Text" Property="TextElement.Foreground" Value="#FF1D1724" />
                  <Setter TargetName="Text" Property="TextElement.FontWeight" Value="Bold" />
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        made = (ControlTemplate)XamlReader.Parse(look == ProjectLooks.Metal ? slider : key);
        made.Seal();
        SegmentTemplates[look] = made;
        return made;
    }

    /// <summary>
    /// Gives every plain button and toggle button of the app the look of the project (a project is the workspace): the app's own button styles
    /// stay underneath (padding, focus), and a button with a style or template of its own (tool bars, cards) keeps it.
    /// </summary>
    /// <param name="look">A name of <see cref="ProjectLooks.All"/>; an unknown one is the default.</param>
    public static void ApplyApp(string look)
    {
        Current = ProjectLooks.All.Contains(look) ? look : ProjectLooks.Default;
        if (Application.Current is not { } app) return;
        appButton ??= app.Resources[typeof(Button)] as Style;
        appToggle ??= app.Resources[typeof(ToggleButton)] as Style;
        app.Resources[typeof(Button)] = Make("Button", Colours(Plain, look), appButton);
        app.Resources[typeof(ToggleButton)] = Make("ToggleButton", Colours(Plain, look), appToggle);
    }

    /// <summary>
    /// Gives a key the Studio's own style, where what is on shows it in the colour of the theme (under AMPLE Metal a line of light), and not the
    /// look of the project, where it only sinks in.
    /// </summary>
    /// <param name="key">A button or a toggle button.</param>
    internal static void OwnKey(ButtonBase key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Application.Current is not { } app) return;
        if ((key is ToggleButton ? appToggle ?? app.Resources[typeof(ToggleButton)] as Style : appButton ?? app.Resources[typeof(Button)] as Style) is { } own) key.Style = own;
    }

    /// <summary>The style of the main button of a bar (one per bar: the action used most).</summary>
    /// <param name="look">A name of <see cref="ProjectLooks.All"/>.</param>
    /// <returns>The style.</returns>
    public static Style Primary(string look) => Make("Button", Colours(Main, look));

    // AMPLE Metal has keys of its own metal, whatever the look of the project is
    private static readonly string[] StudioPlain = ["#FF706A7B", "#FF332F3A", "#FF24212A", "#FF3B3743", "#FF0A090C", "#FFF4F1F8", "#FFFF9CC0", "#59FFFFFF"];
    private static readonly string[] StudioMain = ["#FFC23069", "#FF7F1C43", "#FF5E1431", "#FF8E2850", "#FF0A090C", "#FFFFFFFF", "#FFFFFFFF", "#66FFFFFF"];

    private static string[] Colours(Dictionary<string, string[]> table, string look) =>
        StudioMaterials.On ? ReferenceEquals(table, Main) ? StudioMain : StudioPlain : table.TryGetValue(look, out string[]? c) ? c : table[ProjectLooks.Default];

    private static Style Make(string target, string[] c, Style? under = null)
    {
        string xaml = """
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TARGET">
              <Setter Property="BorderBrush" Value="EDGE" />
              SIZE
              <Setter Property="FontWeight" Value="SemiBold" />
              <Setter Property="Cursor" Value="Hand" />
              <Setter Property="Background">
                <Setter.Value>
                  <LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="TOP" Offset="0" /><GradientStop Color="BOTTOM" Offset="1" /></LinearGradientBrush>
                </Setter.Value>
              </Setter>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="TARGET">
                    <Grid x:Name="Key" UseLayoutRounding="True">
                      <Border x:Name="Body" CornerRadius="6" BorderThickness="{TemplateBinding BorderThickness}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}">
                        <Border.Effect><DropShadowEffect ShadowDepth="2" BlurRadius="5" Opacity="0.65" Color="Black" /></Border.Effect>
                      </Border>
                      <Border x:Name="Pressed" CornerRadius="6" BorderThickness="1" BorderBrush="{TemplateBinding BorderBrush}" Visibility="Collapsed">
                        <Border.Background>
                          <LinearGradientBrush StartPoint="0,0" EndPoint="0,1"><GradientStop Color="DOWNTOP" Offset="0" /><GradientStop Color="DOWNBOTTOM" Offset="1" /></LinearGradientBrush>
                        </Border.Background>
                      </Border>
                      <Border x:Name="Edge" Height="1" VerticalAlignment="Top" Margin="5,1,5,0" Background="SHINE" />
                      <Border x:Name="Hover" CornerRadius="6" Background="#16FFFFFF" Visibility="Collapsed" />
                      <ContentPresenter x:Name="Text" Margin="{TemplateBinding Padding}" VerticalAlignment="Center" RecognizesAccessKey="True" TextElement.Foreground="FG"
                                        HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}">
                        <ContentPresenter.RenderTransform><TranslateTransform x:Name="Sink" Y="0" /></ContentPresenter.RenderTransform>
                      </ContentPresenter>
                    </Grid>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Hover" Property="Visibility" Value="Visible" /></Trigger>
                      <Trigger Property="IsPressed" Value="True">
                        <Setter TargetName="Pressed" Property="Visibility" Value="Visible" />
                        <Setter TargetName="Edge" Property="Visibility" Value="Collapsed" />
                        <Setter TargetName="Text" Property="RenderTransform"><Setter.Value><TranslateTransform Y="1" /></Setter.Value></Setter>
                      </Trigger>
                      CHECKED
                      <Trigger Property="BorderThickness" Value="0">
                        <Setter TargetName="Edge" Property="Visibility" Value="Collapsed" />
                        <Setter TargetName="Body" Property="Effect" Value="{x:Null}" />
                      </Trigger>
                      <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Key" Property="Opacity" Value="0.45" /></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """;
        string on = target == "ToggleButton"
            ? """
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="Pressed" Property="Visibility" Value="Visible" />
                <Setter TargetName="Edge" Property="Visibility" Value="Collapsed" />
                <Setter TargetName="Text" Property="TextElement.Foreground" Value="ON" />
                <Setter TargetName="Text" Property="RenderTransform"><Setter.Value><TranslateTransform Y="1" /></Setter.Value></Setter>
              </Trigger>
              """
            : string.Empty;
        xaml = xaml.Replace("CHECKED", on, StringComparison.Ordinal).Replace("TARGET", target, StringComparison.Ordinal)
            .Replace("DOWNTOP", c[2], StringComparison.Ordinal).Replace("DOWNBOTTOM", c[3], StringComparison.Ordinal)
            .Replace("TOP", c[0], StringComparison.Ordinal).Replace("BOTTOM", c[1], StringComparison.Ordinal)
            .Replace("EDGE", c[4], StringComparison.Ordinal).Replace("FG", c[5], StringComparison.Ordinal)
            .Replace("ON", c[6], StringComparison.Ordinal).Replace("SHINE", c[7], StringComparison.Ordinal);
        // an editor's bar gets roomier keys; across the app the padding of the app's own style stays, so dense rows keep their size
        xaml = xaml.Replace("SIZE", under is null ? """<Setter Property="Padding" Value="12,4,12,4" /><Setter Property="MinHeight" Value="28" />""" : string.Empty, StringComparison.Ordinal);
        if (StudioMaterials.On) xaml = xaml.Replace("CornerRadius=\"6\"", "CornerRadius=\"4\"", StringComparison.Ordinal).Replace("Value=\"0.45\"", "Value=\"0.7\"", StringComparison.Ordinal);
        Style style = (Style)XamlReader.Parse(xaml);
        if (under is not null) style.BasedOn = under;
        style.Setters.Add(new Setter(ContentControl.ContentTemplateSelectorProperty, KeySigns.Selector));
        style.Seal();
        return style;
    }
}
