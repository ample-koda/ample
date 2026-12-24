using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>
/// PAT and SONG, and beside them how the song plays in plain words (issue 13): Live (Pulse) or Exact (Build). It stands in the place of Build, Fuse and Pulse where the person works with patterns
/// (<c>transport.modes</c>); Fuse stays in the menu Play. It holds no state: the window tells it what holds.
/// </summary>
public sealed class PatternSongSwitch : UserControl
{
    private readonly ToggleButton pattern = new() { Content = new TextBlock { Text = "PAT", VerticalAlignment = VerticalAlignment.Center }, MinWidth = 52 };
    private readonly ToggleButton song = new() { Content = new TextBlock { Text = "SONG", VerticalAlignment = VerticalAlignment.Center }, MinWidth = 58, IsChecked = true };
    private readonly Button how = new() { MinWidth = 68, Margin = new Thickness(4, 0, 0, 0) };
    private readonly TextBlock howText = new() { VerticalAlignment = VerticalAlignment.Center };
    private bool built;

    /// <summary>Initializes a new instance of the <see cref="PatternSongSwitch"/> class.</summary>
    public PatternSongSwitch()
    {
        AutomationProperties.SetName(this, "Pattern or song");
        AutomationProperties.SetName(pattern, "Pattern");
        AutomationProperties.SetName(song, "Song");
        ToolTipService.SetShowOnDisabled(pattern, true);
        song.ToolTip = "Play the whole song (L)";
        pattern.Click += (_, _) => Chosen?.Invoke(true);
        song.Click += (_, _) => Chosen?.Invoke(false);
        how.Content = howText;
        how.Click += (_, _) => OpenModes();
        Loaded += (_, _) => Build();
        ShowMode(PlayMode.Pulse);
    }

    /// <summary>Raised when PAT (true) or SONG (false) is chosen.</summary>
    public event Action<bool>? Chosen;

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
        pattern.ToolTip = whyNot ?? "Play only the pattern (L)";
        pattern.IsChecked = playsPattern && whyNot is null;
        song.IsChecked = !(playsPattern && whyNot is null);
        ShowMode(mode);
    }

    private const string LiveText = "Live: plays without a build. You hear your changes while it plays";
    private const string ExactText = "Exact: builds the song first and sounds like the export";

    private void ShowMode(PlayMode mode)
    {
        howText.Text = Word(mode) + " ▾";
        how.ToolTip = mode == PlayMode.Build ? ExactText : mode == PlayMode.Pulse
            ? LiveText : "Fuse: plays the built sound. Blocks you change play live";
        AutomationProperties.SetName(how, "How it plays: " + Word(mode));
    }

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
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { well, how } };
    }

    private void OpenModes()
    {
        ContextMenu menu = new() { PlacementTarget = how, Placement = PlacementMode.Bottom };
        foreach ((PlayMode mode, string text) in new[] { (PlayMode.Pulse, LiveText), (PlayMode.Build, ExactText) })
        {
            MenuItem item = new() { Header = text, IsCheckable = true, IsChecked = howText.Text.StartsWith(Word(mode), StringComparison.Ordinal) };
            item.Click += (_, _) => ModeChosen?.Invoke(mode);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }
}
