using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Stairway.Playback;

namespace Ample.Stairway;

/// <summary>
/// The listening bar above the source of a song (J1, the twin of the web's Live Preview bar): Listen on or off, what to hear (the block under the cursor, the song,
/// bars a to b) and a line that says what plays and whether a newer build is on its way. It only holds the choices; the main window builds and plays.
/// </summary>
public sealed class ListenBar : Border
{
    private readonly ToggleButton listen = new() { Content = "Listen", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox target = new() { Width = 170, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox silence = new() { Width = 150, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Silence in a block preview" };
    private readonly ComboBox quality = new() { Width = 92, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Preview builds faster; Full is what Build makes" };
    private readonly TextBox first = new() { Text = "1", Width = 34, Margin = new Thickness(0, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox last = new() { Text = "4", Width = 34, Margin = new Thickness(4, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel bars = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>Initializes a new instance of the <see cref="ListenBar"/> class.</summary>
    public ListenBar()
    {
        Padding = new Thickness(6, 3, 6, 3);
        BorderThickness = new Thickness(0, 0, 0, 1);
        SetResourceReference(BackgroundProperty, "ToolbarBack");
        SetResourceReference(BorderBrushProperty, "Line");
        target.Items.Add(new ComboBoxItem { Content = "The block under the cursor", Tag = ListenTarget.Cursor });
        target.Items.Add(new ComboBoxItem { Content = "The song", Tag = ListenTarget.Song });
        target.Items.Add(new ComboBoxItem { Content = "Bars", Tag = ListenTarget.Bars });
        target.SelectedIndex = 0;
        silence.Items.Add(new ComboBoxItem { Content = "Trim silent edges", Tag = Ample.Stairway.Playback.ListenSilence.Edges });
        silence.Items.Add(new ComboBoxItem { Content = "Original timing", Tag = Ample.Stairway.Playback.ListenSilence.Original });
        silence.Items.Add(new ComboBoxItem { Content = "Also skip long silences", Tag = Ample.Stairway.Playback.ListenSilence.Gaps });
        silence.SelectedIndex = 0;
        quality.Items.Add(new ComboBoxItem { Content = "Preview", Tag = "preview" });
        quality.Items.Add(new ComboBoxItem { Content = "Full", Tag = "bake" });
        quality.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(silence, "Silence in a block preview");
        System.Windows.Automation.AutomationProperties.SetName(quality, "Listen quality");
        listen.ToolTip = "Hear what you edit: it is built again after a short pause in typing and comes in when the loop comes round";
        System.Windows.Automation.AutomationProperties.SetName(listen, "Listen while editing");
        System.Windows.Automation.AutomationProperties.SetName(target, "What to listen to");
        System.Windows.Automation.AutomationProperties.SetName(first, "First bar");
        System.Windows.Automation.AutomationProperties.SetName(last, "Last bar");
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bars.Children.Add(first);
        bars.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center });
        bars.Children.Add(last);
        DockPanel row = new() { LastChildFill = true };
        row.Children.Add(listen);
        row.Children.Add(target);
        row.Children.Add(bars);
        row.Children.Add(silence);
        row.Children.Add(quality);
        row.Children.Add(status);
        foreach (UIElement e in row.Children) DockPanel.SetDock(e, Dock.Left);
        Child = row;
        listen.Checked += (_, _) => Changed?.Invoke();
        listen.Unchecked += (_, _) => Changed?.Invoke();
        target.SelectionChanged += (_, _) =>
        {
            bars.Visibility = Target == ListenTarget.Bars ? Visibility.Visible : Visibility.Collapsed;
            Changed?.Invoke();
        };
        first.LostFocus += (_, _) => Changed?.Invoke();
        silence.SelectionChanged += (_, _) => Changed?.Invoke();
        quality.SelectionChanged += (_, _) => Changed?.Invoke();
        last.LostFocus += (_, _) => Changed?.Invoke();
        ShowStatus(string.Empty);
    }

    /// <summary>Listen was switched, or what to hear changed.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets whether listening is on.</summary>
    public bool IsOn
    {
        get => listen.IsChecked == true;
        set => listen.IsChecked = value;
    }

    /// <summary>Gets or sets what to hear.</summary>
    public ListenTarget Target
    {
        get => target.SelectedItem is ComboBoxItem { Tag: ListenTarget t } ? t : ListenTarget.Cursor;
        set => target.SelectedIndex = (int)value;
    }

    /// <summary>Gets the first bar of the range (at least 1).</summary>
    public int FirstBar => Read(first.Text, 1);

    /// <summary>Gets how silence in a block preview is heard (J1.1).</summary>
    public Ample.Stairway.Playback.ListenSilence Silence => silence.SelectedItem is ComboBoxItem { Tag: Ample.Stairway.Playback.ListenSilence s } ? s : Ample.Stairway.Playback.ListenSilence.Edges;

    /// <summary>Gets the build intent of listening: "preview" (faster) or "bake" (what Build makes).</summary>
    public string Quality => quality.SelectedItem is ComboBoxItem { Tag: string q } ? q : "preview";

    /// <summary>Gets the last bar of the range (at least the first).</summary>
    public int LastBar => Math.Max(FirstBar, Read(last.Text, FirstBar));

    /// <summary>Sets the bars of the range (a picture, or the arrangement's loop).</summary>
    /// <param name="a">The first bar.</param>
    /// <param name="b">The last bar.</param>
    public void SetBars(int a, int b)
    {
        first.Text = Math.Max(1, a).ToString(CultureInfo.InvariantCulture);
        last.Text = Math.Max(a, b).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Shows what plays or what happens.</summary>
    /// <param name="text">The line (empty: a hint when listening is off).</param>
    public void ShowStatus(string text) =>
        status.Text = text.Length > 0 ? text : IsOn ? string.Empty : "Listen plays what you edit, in a loop, while you type.";

    private static int Read(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 1 ? Math.Min(v, 9999) : fallback;
}
