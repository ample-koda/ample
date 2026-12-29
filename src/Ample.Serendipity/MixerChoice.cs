using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The row above the strips: the mixers the open one goes into, each a key that goes back to it, and then the open mixer as a list with all mixers of the song. It is not there for a song with one mixer.
/// </summary>
internal sealed class MixerChoice : DockPanel
{
    /// <summary>The line of the list that shows every mixer.</summary>
    internal const string AllMixers = "All mixers";

    private readonly MixerView mixer;
    private readonly StackPanel above = new() { Orientation = Orientation.Horizontal };
    private readonly ComboBox list = new() { MinWidth = 150, Height = 22, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(7, 0, 4, 0) };
    private string made = string.Empty;
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="MixerChoice"/> class.</summary>
    /// <param name="mixer">The strips.</param>
    public MixerChoice(MixerView mixer)
    {
        this.mixer = mixer;
        Height = StudioSizes.MixerChoice;
        LastChildFill = false;
        if (StudioMaterials.On) Background = StudioMaterials.RowBack;
        else SetResourceReference(BackgroundProperty, "ToolbarBack");
        list.ToolTip = "The mixer whose inputs are shown";
        AutomationProperties.SetName(list, "Mixer in view");
        above.Margin = new Thickness(6, 0, 0, 0);
        Children.Add(above);
        Children.Add(list);
        list.SelectionChanged += (_, _) =>
        {
            if (!filling && list.SelectedItem is ComboBoxItem { Tag: string name }) mixer.OpenMixer(name.Length == 0 ? null : name);
        };
        mixer.MixersChanged += Show;
        Show();
    }

    /// <summary>Gets the list (a test).</summary>
    internal ComboBox List => list;

    /// <summary>Gets the keys that go back (a test).</summary>
    internal IReadOnlyList<Button> Back => [.. above.Children.OfType<Button>()];

    private void Show()
    {
        Visibility there = mixer.HasChoice ? Visibility.Visible : Visibility.Collapsed;
        if (there != Visibility)
        {
            Visibility = there;

            // the strips are made when the mixer comes into view, which is while the place around this row measures its parts: it does not hear then that the row has a height now
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => (Parent as UIElement)?.InvalidateMeasure()));
        }

        string? open = mixer.OpenedMixer;
        IReadOnlyList<MixerPlaceInTree> all = mixer.Mixers.All;
        string key = open + "|" + string.Join('|', all.Select(m => m.Depth + m.Name));
        if (key == made) return;   // the song changed and its mixers did not
        made = key;
        filling = true;
        try
        {
            list.Items.Clear();
            list.Items.Add(new ComboBoxItem { Content = AllMixers, Tag = string.Empty });
            foreach (MixerPlaceInTree m in all) list.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Name, Padding = new Thickness(8 + (14 * m.Depth), 3, 8, 3) });
            list.SelectedItem = list.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == (open ?? string.Empty));
        }
        finally
        {
            filling = false;
        }

        above.Children.Clear();
        foreach (string name in open is null ? [] : mixer.Mixers.Above(open))
        {
            Button back = new() { Content = name, ToolTip = $"Open the mixer {name}", Height = 22, Padding = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(back, $"Open the mixer {name}");
            back.Click += (_, _) => mixer.OpenMixer(name);
            above.Children.Add(back);
            TextBlock arrow = new() { Text = "›", FontSize = 15, Margin = new Thickness(6, 0, 6, 3), VerticalAlignment = VerticalAlignment.Center };
            arrow.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            above.Children.Add(arrow);
        }
    }
}

/// <summary>The mixer in its place: the choice of the mixer, and under it the page with the strips.</summary>
internal sealed class MixerPlace : DockPanel
{
    /// <summary>Initializes a new instance of the <see cref="MixerPlace"/> class.</summary>
    /// <param name="mixer">The strips.</param>
    /// <param name="page">Their page.</param>
    public MixerPlace(MixerView mixer, UIElement page)
    {
        MixerChoice choice = new(mixer);
        SetDock(choice, Dock.Top);
        Children.Add(choice);
        Children.Add(page);
    }
}
