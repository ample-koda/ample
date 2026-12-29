using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>
/// PAT and SONG, and beside them how the song plays in plain words (issue 13): Live (Pulse) or Exact (Build). It stands in the place of Build, Fuse and Pulse where the person works with patterns
/// (<c>transport.modes</c>); Fuse stays in the menu Play. AMPLE Metal always has it, with Fuse in the menu of the mode. It holds no state: the window tells it what holds.
/// </summary>
public sealed class PatternSongSwitch : UserControl
{
    private readonly ToggleButton pattern = new() { Content = new TextBlock { Text = "PAT", VerticalAlignment = VerticalAlignment.Center }, MinWidth = 52 };
    private readonly ToggleButton song = new() { Content = new TextBlock { Text = "SONG", VerticalAlignment = VerticalAlignment.Center }, MinWidth = 58, IsChecked = true };
    private readonly Button how = new() { MinWidth = 68, Margin = new Thickness(4, 0, 0, 0) };
    private readonly TextBlock howText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button which = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock whichText = new() { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
    private bool built;
    private PlayMode shown = PlayMode.Pulse;

    /// <summary>Initializes a new instance of the <see cref="PatternSongSwitch"/> class.</summary>
    public PatternSongSwitch()
    {
        AutomationProperties.SetName(this, "Pattern or song");
        AutomationProperties.SetName(pattern, "Pattern");
        AutomationProperties.SetName(song, "Song");
        ToolTipService.SetShowOnDisabled(pattern, true);
        song.ToolTip = "Play the whole song (L)\nRight-click: show the Playlist";
        pattern.Click += (_, _) => Chosen?.Invoke(true);
        song.Click += (_, _) => Chosen?.Invoke(false);
        pattern.MouseRightButtonUp += (_, e) => Look(true, e);
        song.MouseRightButtonUp += (_, e) => Look(false, e);

        void Look(bool rack, System.Windows.Input.MouseButtonEventArgs e)
        {
            LookRequested?.Invoke(rack);
            e.Handled = true;
        }

        which.Click += (_, _) => PatternsRequested?.Invoke(which);
        which.MouseRightButtonUp += (_, e) =>
        {
            PatternsRequested?.Invoke(which);
            e.Handled = true;
        };
        which.PreviewMouseWheel += (_, e) =>
        {
            PatternStepped?.Invoke(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        };
        how.Content = howText;
        how.Click += (_, _) => OpenModes();
        Loaded += (_, _) => Build();
        ShowMode(PlayMode.Pulse);
    }

    /// <summary>Raised when PAT (true) or SONG (false) is chosen.</summary>
    public event Action<bool>? Chosen;

    /// <summary>Raised by a right click: PAT (true) shows the rack, SONG (false) the Playlist.</summary>
    public event Action<bool>? LookRequested;

    /// <summary>Raised by a click on the name of the pattern; the list opens under the element.</summary>
    public event Action<UIElement>? PatternsRequested;

    /// <summary>Raised by the wheel on the name of the pattern: 1 is the next one, -1 the one before.</summary>
    public event Action<int>? PatternStepped;

    /// <summary>Gets the name of the pattern on the button, or an empty text.</summary>
    public string PatternText => which.Visibility == Visibility.Visible ? whichText.Text : string.Empty;

    /// <summary>Shows the pattern that is open in the rack.</summary>
    /// <param name="name">Its name, or null when the song has none.</param>
    /// <param name="block">The block it is in.</param>
    public void ShowPattern(string? name, string? block)
    {
        which.Visibility = name is null || !StudioMaterials.On ? Visibility.Collapsed : Visibility.Visible;
        whichText.Text = name ?? string.Empty;
        which.ToolTip = name is null ? null : $"{name} of {block}\nClick for the list, turn the wheel for the next pattern";
        AutomationProperties.SetName(which, "Pattern " + name);
    }

    /// <summary>Raised when Live or Exact is chosen.</summary>
    public event Action<PlayMode>? ModeChosen;

    /// <summary>Gets the text on the button of the mode.</summary>
    public string ModeText => howText.Text;

    /// <summary>The words for a mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>Live, Exact or Fuse.</returns>
    public static string Word(PlayMode mode) => mode switch { PlayMode.Pulse => "Live", PlayMode.Build => "Exact", _ => "Fuse" };

    /// <summary>Shows what holds.</summary>
    /// <param name="playsPattern">Whether Play plays the pattern.</param>
    /// <param name="whyNot">Why there is no pattern to play, or null.</param>
    /// <param name="mode">The play mode.</param>
    public void Show(bool playsPattern, string? whyNot, PlayMode mode)
    {
        pattern.IsEnabled = whyNot is null;
        pattern.ToolTip = whyNot ?? "Play only the pattern (L)\nRight-click: show the channel rack";
        pattern.IsChecked = playsPattern && whyNot is null;
        song.IsChecked = !(playsPattern && whyNot is null);
        ShowMode(mode);
    }

    private const string LiveText = "Live: plays without a build. You hear your changes while it plays";
    private const string ExactText = "Exact: builds the song first and sounds like the export";

    private const string FuseText = "Fuse: plays the built sound. Blocks you change play live";

    private void ShowMode(PlayMode mode)
    {
        shown = mode;
        howText.Text = StudioMaterials.On ? Word(mode) : Word(mode) + " ▾";
        how.ToolTip = mode == PlayMode.Build ? ExactText : mode == PlayMode.Pulse
            ? LiveText : FuseText;
        AutomationProperties.SetName(how, "How it plays: " + Word(mode));
    }

    /// <summary>Makes the switch before it is loaded (a test).</summary>
    internal void BuildNow() => Build();

    // the looks are those of the segments of the bar, which are there when the window is
    private void Build()
    {
        if (built) return;
        built = true;
        pattern.SetResourceReference(StyleProperty, "BarSegment");
        song.SetResourceReference(StyleProperty, "BarSegment");
        how.SetResourceReference(StyleProperty, "BarButton");
        StackPanel two = new() { Orientation = Orientation.Horizontal, Children = { pattern, song } };
        RoundClip.SetRadius(two, 3);
        Border well = new() { Child = two };
        well.SetResourceReference(StyleProperty, "BarSwitch");
        which.SetResourceReference(StyleProperty, "BarButton");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { well, which, how } };
        if (StudioMaterials.On) Dress(well);
    }

    // AMPLE Metal writes the two words in full in a low well; the key of the mode has all three modes
    private void Dress(Border well)
    {
        howText.Text = Word(shown);
        howText.Margin = new Thickness(0, 0, 7, 0);
        whichText.Margin = new Thickness(0, 0, 7, 0);
        how.Content = null;   // the text gets another parent
        how.Content = WithArrow(howText);
        which.Content = WithArrow(whichText);
        foreach (Button key in new[] { which, how })
        {
            (key.MinHeight, key.Height, key.MinWidth, key.Padding, key.Margin) = (28, 28, 0, new Thickness(9, 0, 8, 0), new Thickness(5, 0, 2, 0));
        }

        static StackPanel WithArrow(TextBlock text) => new()
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                text,
                new System.Windows.Shapes.Path { Data = System.Windows.Media.Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = StudioMaterials.LightInkBrush, StrokeThickness = 1.4, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        well.Background = StudioMaterials.RowBack;
        well.BorderThickness = default;
        well.Padding = new Thickness(2);
        foreach ((ToggleButton key, string word) in new[] { (pattern, "Pattern"), (song, "Song") })
        {
            ((TextBlock)key.Content).Text = word;
            (key.Height, key.MinWidth, key.Padding) = (24, 44, new Thickness(9, 0, 9, 0));
            key.Resources["BarSegmentBack"] = System.Windows.Media.Brushes.Transparent;
            key.Resources["BarSegmentSeam"] = System.Windows.Media.Brushes.Transparent;
            key.Resources["BarButtonLine"] = System.Windows.Media.Brushes.Transparent;
        }
    }

    private void OpenModes()
    {
        ContextMenu menu = new() { PlacementTarget = how, Placement = PlacementMode.Bottom };
        foreach ((PlayMode mode, string text) in StudioMaterials.On
                     ? [(PlayMode.Pulse, LiveText), (PlayMode.Fuse, FuseText), (PlayMode.Build, ExactText)] : new[] { (PlayMode.Pulse, LiveText), (PlayMode.Build, ExactText) })
        {
            MenuItem item = new() { Header = text, IsCheckable = true, IsChecked = mode == shown };
            item.Click += (_, _) => ModeChosen?.Invoke(mode);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }
}
