using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ample.Serendipity.Startup;

/// <summary>
/// A window without a bar in the colours it is given. It asks nothing of the resources of the App (<see cref="InheritanceBehavior"/>), so it can live on a thread of its own.
/// </summary>
internal abstract class StartFrameWindow : Window
{
    private const int CornerPreference = 33;

    /// <summary>Initializes a new instance of the <see cref="StartFrameWindow"/> class.</summary>
    /// <param name="colours">The colours.</param>
    protected StartFrameWindow(StartColours colours)
    {
        InheritanceBehavior = InheritanceBehavior.SkipToThemeNext;
        Title = Product.Title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        (Width, Height) = (640, 424);
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 15;
        UseLayoutRounding = true;
        Ink = new StartInk(colours);
        Foreground = Ink.Text;
        Background = new LinearGradientBrush(new GradientStopCollection(colours.Ground.Select(g => new GradientStop(g.Colour, g.At))), new Point(0.2, 0), new Point(0.8, 1));
        BorderBrush = Ink.Line;
        BorderThickness = new Thickness(1);
        Resources = StartStyles.Read(colours);
        SourceInitialized += (_, _) =>
        {
            int round = 2;   // Windows 11; another Windows keeps the corners as they are
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, CornerPreference, ref round, sizeof(int));
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
        };
    }

    /// <summary>Gets what the pictures draw with.</summary>
    protected StartInk Ink { get; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>The looks of the controls of the start: read for each window from plain colours.</summary>
internal static class StartStyles
{
    private const string Text = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="Ring"><Setter Property="Control.Template"><Setter.Value><ControlTemplate>
            <Border BorderBrush="{Link}" BorderThickness="2" CornerRadius="7" Margin="-3" />
          </ControlTemplate></Setter.Value></Setter></Style>
          <Style TargetType="Button">
            <Setter Property="Background" Value="{Chrome}" />
            <Setter Property="BorderBrush" Value="{Edge}" />
            <Setter Property="Foreground" Value="{Text}" />
            <Setter Property="Padding" Value="16,6,16,7" />
            <Setter Property="Margin" Value="10,0,0,0" />
            <Setter Property="FocusVisualStyle" Value="{StaticResource Ring}" />
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
              <Border x:Name="Face" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="5"
                      Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" /></Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Face" Property="BorderBrush" Value="{Text}" /></Trigger>
                <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Face" Property="Opacity" Value="0.45" /></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style x:Key="Main" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
            <Setter Property="Background" Value="{Accent}" />
            <Setter Property="BorderBrush" Value="{Accent}" />
            <Setter Property="Foreground" Value="{OnAccent}" />
          </Style>
          <Style x:Key="LinkButton" TargetType="Button">
            <Setter Property="Foreground" Value="{Link}" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{StaticResource Ring}" />
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
              <Border Background="Transparent"><TextBlock Text="{TemplateBinding Content}" TextDecorations="Underline" /></Border>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="CheckBox">
            <Setter Property="Foreground" Value="{Text}" />
            <Setter Property="FocusVisualStyle" Value="{StaticResource Ring}" />
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox">
              <StackPanel Orientation="Horizontal" Background="Transparent">
                <Border x:Name="Box" Width="20" Height="20" Background="{Back}" BorderBrush="{Muted}" BorderThickness="1" CornerRadius="4" VerticalAlignment="Center">
                  <Path x:Name="Tick" Data="M3 8.5L6.2 11.7 13 4.8" Stroke="{OnAccent}" StrokeThickness="2.4" Visibility="Collapsed" Margin="1,1,0,0" />
                </Border>
                <ContentPresenter Margin="10,0,2,0" VerticalAlignment="Center" />
              </StackPanel>
              <ControlTemplate.Triggers>
                <Trigger Property="IsChecked" Value="True">
                  <Setter TargetName="Box" Property="Background" Value="{Accent}" />
                  <Setter TargetName="Box" Property="BorderBrush" Value="{Accent}" />
                  <Setter TargetName="Tick" Property="Visibility" Value="Visible" />
                </Trigger>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="{Text}" /></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="ListBoxItem">
            <Setter Property="HorizontalContentAlignment" Value="Stretch" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBoxItem">
              <Border x:Name="Row" Background="Transparent" BorderBrush="Transparent" BorderThickness="4,0,0,0" Padding="12,6,14,7"><ContentPresenter /></Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Row" Property="Background" Value="{Panel}" /></Trigger>
                <Trigger Property="IsSelected" Value="True">
                  <Setter TargetName="Row" Property="Background" Value="{Chosen}" />
                  <Setter TargetName="Row" Property="BorderBrush" Value="{Accent}" />
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="ListBox">
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBox">
              <Border x:Name="Edge" Background="{Back}" BorderBrush="{Line}" BorderThickness="1" CornerRadius="5" Padding="1">
                <ScrollViewer Focusable="False" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled"><ItemsPresenter /></ScrollViewer>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Edge" Property="BorderBrush" Value="{Link}" /></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style x:Key="Thumb" TargetType="Thumb"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Thumb">
            <Border Background="{Muted}" CornerRadius="3" Margin="2" />
          </ControlTemplate></Setter.Value></Setter></Style>
          <Style x:Key="Page" TargetType="RepeatButton"><Setter Property="Focusable" Value="False" /><Setter Property="Template"><Setter.Value>
            <ControlTemplate TargetType="RepeatButton"><Border Background="Transparent" /></ControlTemplate>
          </Setter.Value></Setter></Style>
          <Style TargetType="ScrollBar">
            <Setter Property="Width" Value="10" />
            <Setter Property="MinWidth" Value="10" />
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
              <Track x:Name="PART_Track" IsDirectionReversed="True">
                <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageUpCommand" /></Track.DecreaseRepeatButton>
                <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource Page}" Command="ScrollBar.PageDownCommand" /></Track.IncreaseRepeatButton>
                <Track.Thumb><Thumb Style="{StaticResource Thumb}" /></Track.Thumb>
              </Track>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
        </ResourceDictionary>
        """;

    /// <summary>Makes the styles.</summary>
    /// <param name="colours">The colours.</param>
    /// <returns>The styles, of the thread that asks.</returns>
    internal static ResourceDictionary Read(StartColours colours)
    {
        string xaml = Text;
        (string Name, Color Colour)[] all =
        [
            ("Link", colours.Link), ("Chrome", colours.Chrome), ("Edge", colours.Edge), ("Text", colours.Text), ("Accent", colours.Accent), ("OnAccent", colours.OnAccent),
            ("Back", colours.Back), ("Muted", colours.Muted), ("Panel", colours.Panel), ("Chosen", colours.Chosen), ("Line", colours.Line),
        ];
        foreach ((string name, Color colour) in all)
        {
            string value = colour.ToString(System.Globalization.CultureInfo.InvariantCulture);
            xaml = xaml.Replace("\"{" + name + "}\"", "\"" + value + "\"", StringComparison.Ordinal);
        }

        return (ResourceDictionary)XamlReader.Parse(xaml);
    }
}
