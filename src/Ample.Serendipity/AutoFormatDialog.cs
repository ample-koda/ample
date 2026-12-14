using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// The chooser of "Auto format…": one raised card per kind (a small picture of the layout, the label and one line), in three columns. Arrows move, Enter or Format applies,
/// a double-click on a card applies it, Escape closes.
/// </summary>
public sealed class AutoFormatDialog : Window
{
    private readonly ListBox cards;
    private AutoFormatOption? result;

    private AutoFormatDialog(AutoFormatOption current, int blocks, string probe = "")
    {
        Title = "Auto format";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        UseLayoutRounding = true;

        Color chrome = ColorOf("Chrome", Color.FromRgb(0x2D, 0x2D, 0x30)), accent = ColorOf("Accent", Color.FromRgb(0x00, 0x7A, 0xCC));
        Color text = ColorOf("Text", Colors.White), muted = ColorOf("Muted", Color.FromRgb(0x9D, 0x9D, 0x9D));
        Brush face = Gradient(Mix(Mix(chrome, Colors.White, 0.11), accent, 0.06), Mix(chrome, Colors.White, 0.03));
        Brush chosenFace = Gradient(Mix(Mix(chrome, Colors.White, 0.10), accent, 0.26), Mix(Mix(chrome, Colors.White, 0.03), accent, 0.10));

        StackPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(new TextBlock { Text = blocks == 1 ? "1 block" : $"{blocks} blocks", Opacity = 0.8, Margin = new Thickness(6, 0, 0, 6), Padding = new Thickness(0, 2, 0, 2) });
        FrameworkElementFactory grid = new(typeof(UniformGrid));
        grid.SetValue(UniformGrid.ColumnsProperty, 3);
        cards = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemsPanel = new ItemsPanelTemplate(grid),
            ItemContainerStyle = CardStyle(accent),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(cards, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(cards, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(cards, "Kinds of Auto format");
        foreach (AutoFormatOption option in AutoFormat.Options)
        {
            StackPanel content = new() { Width = 196 };
            content.Children.Add(Picture(option.Kind, muted, accent));
            content.Children.Add(new TextBlock
            {
                Text = option.Label + probe,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(0, 1, 0, 3),
                Foreground = new SolidColorBrush(text),
                TextWrapping = TextWrapping.Wrap,
            });
            content.Children.Add(new TextBlock
            {
                Text = option.Description + probe,
                Foreground = new SolidColorBrush(muted),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                LineStackingStrategy = LineStackingStrategy.MaxHeight,
                Padding = new Thickness(0, 0, 0, 2),
            });
            ListBoxItem item = new() { Content = content, Tag = chosenFace, Background = face, DataContext = option };
            System.Windows.Automation.AutomationProperties.SetName(item, option.Label);
            item.MouseDoubleClick += (_, _) => Finish(option);
            cards.Items.Add(item);
            if (option.Id == current.Id) cards.SelectedItem = item;
        }

        if (cards.SelectedIndex < 0) cards.SelectedIndex = 0;
        root.Children.Add(cards);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 6, 0) };
        Button apply = new() { Content = "Format", IsDefault = true, Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(8, 0, 0, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(apply, "Format");
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel");
        apply.Click += (_, _) => Finish(Chosen());
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) =>
        {
            if (cards.ItemContainerGenerator.ContainerFromIndex(cards.SelectedIndex) is ListBoxItem card) ShotFocus.Pretend(card);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is ListBoxItem)
            {
                Finish(Chosen());
                e.Handled = true;
            }
            else if ((e.Key is Key.Left or Key.Right or Key.Up or Key.Down) && cards.IsKeyboardFocusWithin)
            {
                int step = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -3, _ => 3 };
                int next = cards.SelectedIndex + step;
                if (next >= 0 && next < cards.Items.Count)
                {
                    cards.SelectedIndex = next;
                    (cards.ItemContainerGenerator.ContainerFromIndex(next) as ListBoxItem)?.Focus();
                }

                e.Handled = true;
            }
        };
    }

    private AutoFormatOption Chosen() => (cards.SelectedItem as ListBoxItem)?.DataContext as AutoFormatOption ?? AutoFormat.Options[0];

    private Color ColorOf(string key, Color fallback) => TryFindResource(key) is SolidColorBrush b ? b.Color : fallback;

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)Math.Round(a.R + ((b.R - a.R) * t)), (byte)Math.Round(a.G + ((b.G - a.G) * t)), (byte)Math.Round(a.B + ((b.B - a.B) * t)));

    private static Brush Gradient(Color top, Color bottom)
    {
        LinearGradientBrush brush = new(top, bottom, new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    // a card: raised (shadow, light top edge), lifts under the mouse, and when chosen has the accent edge, a glow, a stronger tint and a check
    private static Style CardStyle(Color accent)
    {
        string glow = "#" + accent.R.ToString("X2", CultureInfo.InvariantCulture) + accent.G.ToString("X2", CultureInfo.InvariantCulture)
            + accent.B.ToString("X2", CultureInfo.InvariantCulture);
        string xaml = $$$"""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ListBoxItem">
              <Setter Property="FocusVisualStyle" Value="{x:Null}" />
              <Setter Property="Cursor" Value="Hand" />
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="ListBoxItem">
                    <Grid Margin="6">
                      <Border x:Name="Card" CornerRadius="9" BorderThickness="1.5" Padding="12,10,12,12" Background="{TemplateBinding Background}"
                              BorderBrush="{DynamicResource Line}" SnapsToDevicePixels="True">
                        <Border.Effect><DropShadowEffect BlurRadius="10" ShadowDepth="3" Direction="270" Opacity="0.5" Color="Black" /></Border.Effect>
                        <Grid>
                          <Border x:Name="Sheen" CornerRadius="8" Height="1" VerticalAlignment="Top" Margin="2,-9,2,0" Background="#33FFFFFF" />
                          <ContentPresenter />
                          <Border x:Name="Check" Visibility="Collapsed" Width="18" Height="18" CornerRadius="9" Background="{DynamicResource Accent}"
                                  HorizontalAlignment="Right" VerticalAlignment="Top" Margin="0,-2,-4,0">
                            <Path Data="M4,9 L7.5,12.5 L14,5.5" Stroke="White" StrokeThickness="2" StrokeEndLineCap="Round" StrokeStartLineCap="Round" />
                          </Border>
                        </Grid>
                      </Border>
                    </Grid>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Card" Property="RenderTransform"><Setter.Value><TranslateTransform Y="-2" /></Setter.Value></Setter>
                        <Setter TargetName="Card" Property="Effect">
                          <Setter.Value><DropShadowEffect BlurRadius="16" ShadowDepth="6" Direction="270" Opacity="0.55" Color="Black" /></Setter.Value>
                        </Setter>
                      </Trigger>
                      <Trigger Property="IsSelected" Value="True">
                        <Setter TargetName="Card" Property="BorderBrush" Value="{DynamicResource Accent}" />
                        <Setter TargetName="Card" Property="Background" Value="{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}" />
                        <Setter TargetName="Check" Property="Visibility" Value="Visible" />
                        <Setter TargetName="Card" Property="Effect">
                          <Setter.Value><DropShadowEffect BlurRadius="18" ShadowDepth="0" Opacity="0.75" Color="{{{glow}}}" /></Setter.Value>
                        </Setter>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """;
        return (Style)XamlReader.Parse(xaml);
    }

    // a small picture of the layout of a kind: blocks as rounded bars, links as thin lines
    private static FrameworkElement Picture(AutoFormatKind kind, Color muted, Color accent)
    {
        const double W = 196, H = 64;
        Canvas canvas = new() { Width = W, Height = H, ClipToBounds = true };
        Brush block = new SolidColorBrush(Color.FromArgb(0xCC, muted.R, muted.G, muted.B));
        Brush dim = new SolidColorBrush(Color.FromArgb(0x55, muted.R, muted.G, muted.B));
        Brush bright = new SolidColorBrush(accent);
        Brush wire = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));
        Brush band = new SolidColorBrush(Color.FromArgb(0x22, accent.R, accent.G, accent.B));
        void Box(double x, double y, double w = 22, double h = 9, Brush? fill = null) =>
            Add(new Rectangle { Width = w, Height = h, RadiusX = 2.5, RadiusY = 2.5, Fill = fill ?? block }, x, y);
        void Wire(double x1, double y1, double x2, double y2) => canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = wire, StrokeThickness = 1 });
        void Add(UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            canvas.Children.Add(e);
        }

        void Chain(double x, double y, int count)
        {
            for (int k = 0; k < count; k++)
            {
                if (k > 0) Wire(x + (k * 28) - 6, y + 4.5, x + (k * 28), y + 4.5);
                Box(x + (k * 28), y);
            }
        }

        switch (kind)
        {
            case AutoFormatKind.Fit:
                Add(new Rectangle { Width = W - 24, Height = H - 4, RadiusX = 4, RadiusY = 4, Stroke = wire, StrokeThickness = 1, StrokeDashArray = [3, 2] }, 12, 2);
                Chain(20, 8, 3);
                Chain(110, 8, 2);
                Chain(20, 27, 2);
                Chain(82, 27, 3);
                Chain(20, 46, 4);
                Chain(138, 46, 1);
                break;
            case AutoFormatKind.LeftToRight:
                {
                    double[][] columns = [[27], [12, 27, 42], [20, 35], [27]];
                    for (int c = 0; c < columns.Length; c++)
                    {
                        foreach (double y in columns[c])
                        {
                            Box(34 + (c * 36), y);
                            if (c > 0) foreach (double from in columns[c - 1]) Wire(34 + ((c - 1) * 36) + 22, from + 4.5, 34 + (c * 36), y + 4.5);
                        }
                    }

                    break;
                }

            case AutoFormatKind.TopToBottom:
                {
                    double[][] rows = [[87], [57, 87, 117], [72, 102], [87]];
                    for (int r = 0; r < rows.Length; r++)
                    {
                        foreach (double x in rows[r])
                        {
                            Box(x, 3 + (r * 16));
                            if (r > 0) foreach (double from in rows[r - 1]) Wire(from + 11, 3 + ((r - 1) * 16) + 9, x + 11, 3 + (r * 16));
                        }
                    }

                    break;
                }

            case AutoFormatKind.Grid:
                for (int r = 0; r < 4; r++) for (int c = 0; c < 6; c++) Box(26 + (c * 25), 4 + (r * 15), 20, 9);
                break;
            case AutoFormatKind.Lanes:
                for (int lane = 0; lane < 3; lane++)
                {
                    Add(new Rectangle { Width = W - 24, Height = 17, RadiusX = 3, RadiusY = 3, Fill = band }, 12, 3 + (lane * 21));
                    Chain(22, 7 + (lane * 21), 3 + (lane % 2));
                }

                break;
            default:
                Chain(28, 12, 4);
                foreach (Rectangle r in canvas.Children.OfType<Rectangle>()) r.Fill = dim;
                Box(28, 38, fill: dim);
                Box(56, 38, fill: dim);
                Wire(78, 42.5, 112, 42.5);
                Box(112, 36, 26, 13, bright);
                break;
        }

        return new Border { Child = canvas, HorizontalAlignment = HorizontalAlignment.Center };
    }

    private void Finish(AutoFormatOption option)
    {
        result = option;
        DialogResult = true;
    }

    /// <summary>The chooser without waiting for an answer, for a picture (a probe text after every label and line checks that no letter is cut).</summary>
    internal static Window ForPicture(Window? owner, AutoFormatOption current, int blocks, string probe = "") =>
        new AutoFormatDialog(current, blocks, probe) { Owner = owner };

    /// <summary>Asks for the kind of Auto format.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="current">The kind that is chosen at the start (the last one of the project).</param>
    /// <param name="blocks">How many blocks it formats.</param>
    /// <returns>The kind, or null when it was closed.</returns>
    public static AutoFormatOption? Ask(Window? owner, AutoFormatOption current, int blocks)
    {
        AutoFormatDialog dialog = new(current, blocks) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.result : null;
    }
}
