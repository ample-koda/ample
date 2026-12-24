using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Engine.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What the person chose for a module.</summary>
/// <param name="Options">The import.</param>
/// <param name="NewSong">Whether it goes into a new song instead of the open one.</param>
/// <param name="Flac">Whether the samples of a text become FLAC files.</param>
public sealed record TrackerImportChoice(TrackerImportOptions Options, bool NewSong, bool Flac);

/// <summary>The question for a module that is dropped, opened from the menu or put on the board: what it is, and what is done with it. Nothing is written before the button.</summary>
public sealed class TrackerImportWindow : Window
{
    private readonly RadioButton original, edit, tracks, inspect, intoSong, intoNew;
    private readonly ComboBox subsong = new() { MinWidth = 220 }, lanes = new() { MinWidth = 220 };
    private readonly CheckBox tempo = new() { Margin = new Thickness(0, 4, 0, 4) }, inline = new() { Margin = new Thickness(20, 0, 0, 4) }, flac = new() { Margin = new Thickness(20, 0, 0, 4) };
    private readonly Button ok = new() { IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private readonly StackPanel choices = new();

    /// <summary>Initializes a new instance of the <see cref="TrackerImportWindow"/> class.</summary>
    /// <param name="file">The file name.</param>
    /// <param name="facts">What it holds.</param>
    /// <param name="song">The open song, or null.</param>
    internal TrackerImportWindow(string file, TrackerFacts facts, string? song)
    {
        ArgumentNullException.ThrowIfNull(facts);
        Title = "Import a tracker module";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Back");
        StackPanel body = new() { Margin = new Thickness(16) };
        foreach (string line in Describe(file, facts)) body.Children.Add(Line(line));

        original = Choice("mode", "Play the original", "The file is copied to the folder trackers and a tracker block plays it. It can be made editable later.");
        edit = Choice("mode", "Make it editable", "The same, as a text with its samples next to it. The original file is not changed.");
        tracks = Choice("mode", "Turn it into AMPLE tracks", "A clip and a sampler for every instrument, on a mixer. What does not translate is listed afterwards.");
        inspect = Choice("mode", "Inspect only", "Look at the patterns and listen. Nothing is written.");
        original.IsChecked = true;
        inline.Content = Line("Keep the text in the song instead of in a file");
        flac.Content = Line("Samples as FLAC files instead of WAV");
        body.Children.Add(original);
        body.Children.Add(edit);
        body.Children.Add(inline);
        body.Children.Add(flac);
        body.Children.Add(tracks);
        body.Children.Add(inspect);

        intoSong = Choice("song", song is null ? "Into the open song (open a song first)" : "Into " + song, string.Empty);
        intoNew = Choice("song", "Into a new song", string.Empty);
        intoSong.IsEnabled = song is not null;
        intoSong.IsChecked = song is not null;
        intoNew.IsChecked = song is null;
        choices.Children.Add(intoSong);
        choices.Children.Add(intoNew);
        foreach (TrackerSubsong one in facts.Subsongs) subsong.Items.Add(Describe(one));
        if (facts.Subsongs.Count > 1) subsong.Items.Add("All of them, a block for each");
        subsong.SelectedIndex = 0;
        foreach (string item in new[] { "One output: the mix", "A lane for every channel (up to 8)", "A lane for every instrument (up to 8)" }) lanes.Items.Add(item);
        lanes.SelectedIndex = 0;
        if (facts.Subsongs.Count > 1) choices.Children.Add(Row("Song in the module", subsong));
        choices.Children.Add(Row("Outputs", lanes));
        tempo.Content = Line("Give the song the tempo and the meter of the module");
        choices.Children.Add(tempo);
        body.Children.Add(choices);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 2, 8, 2) });
        body.Children.Add(buttons);
        Content = body;
        AutomationProperties.SetName(subsong, "Song in the module");
        AutomationProperties.SetName(lanes, "Outputs");
        AutomationProperties.SetName(tempo, "Take the tempo of the module");
        AutomationProperties.SetName(inline, "Keep the text in the song");
        AutomationProperties.SetName(flac, "Samples as FLAC");
        foreach (RadioButton one in new[] { original, edit, tracks, inspect, intoSong, intoNew }) one.Checked += (_, _) => Follow();
        Follow();
    }

    /// <summary>Gets what is chosen now.</summary>
    internal TrackerImportChoice Chosen
    {
        get
        {
            TrackerImportMode mode = edit.IsChecked == true ? TrackerImportMode.Edit
                : tracks.IsChecked == true ? TrackerImportMode.Tracks : inspect.IsChecked == true ? TrackerImportMode.Inspect : TrackerImportMode.Original;
            // behind the last order list stands "all of them"
            int number = subsong.Items.Count > 1 && subsong.SelectedIndex == subsong.Items.Count - 1 ? 0 : Math.Max(0, subsong.SelectedIndex) + 1;
            bool text = mode == TrackerImportMode.Edit;
            TrackerImportLanes outputs = mode == TrackerImportMode.Tracks ? TrackerImportLanes.None : (TrackerImportLanes)Math.Max(0, lanes.SelectedIndex);
            return new TrackerImportChoice(
                new TrackerImportOptions(mode, number, outputs, tempo.IsChecked == true, text && inline.IsChecked == true), intoNew.IsChecked == true, text && flac.IsChecked == true);
        }
    }

    /// <summary>Asks; null when cancelled.</summary>
    /// <param name="owner">The window.</param>
    /// <param name="file">The file name.</param>
    /// <param name="facts">What it holds.</param>
    /// <param name="song">The name of the open song, or null.</param>
    /// <returns>The choice.</returns>
    public static TrackerImportChoice? Ask(Window owner, string file, TrackerFacts facts, string? song)
    {
        TrackerImportWindow window = new(file, facts, song) { Owner = owner };
        return window.ShowDialog() == true ? window.Chosen : null;
    }

    /// <summary>The lines above the choices.</summary>
    /// <param name="file">The file name.</param>
    /// <param name="facts">What it holds.</param>
    /// <returns>The lines.</returns>
    internal static IReadOnlyList<string> Describe(string file, TrackerFacts facts)
    {
        List<string> lines = [facts.Title.Length > 0 ? $"{file}: \"{facts.Title}\"" : file];
        string by = facts.MadeWith.Length == 0 ? string.Empty : facts.Certain ? ", made with " + facts.MadeWith : $", probably made with {facts.MadeWith} (a guess)";
        lines.Add($"{facts.Format}{by}. {DryRunPlan.Counted(facts.Summary.Channels, "channel")}, {DryRunPlan.Counted(facts.Summary.Patterns, "pattern")}, "
            + $"{DryRunPlan.Counted(facts.Summary.Samples, "sample")}, {TrackerFacts.Time(facts.Subsongs.Count > 0 ? facts.Subsongs[0].Seconds : 0)}.");
        if (facts.ExternalSamples.Count > 0) lines.Add("Samples that are not in the file: " + Some(
            facts.ExternalSamples) + ". Put them in the folder of the samples; until then they are silent or stop the build.");
        if (facts.Plugins.Count > 0) lines.Add("Plugins it asks for: " + Some(facts.Plugins) + ". They play when they are on this computer and you approve them.");
        if (facts.Warnings.Count > 0) lines.Add("In the file: " + Some(facts.Warnings));
        return lines;
    }

    /// <summary>One order list as the box with the subsongs shows it.</summary>
    /// <param name="song">The order list.</param>
    /// <returns>The words.</returns>
    internal static string Describe(TrackerSubsong song)
    {
        string name = song.Name.Length > 0 ? $" \"{song.Name}\"" : string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{song.Number}{name}, {TrackerFacts.Time(song.Seconds)}, {song.Bpm:0.##} BPM");
    }

    private static string Some(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(4)) + (names.Count > 4 ? string.Create(CultureInfo.InvariantCulture, $" and {names.Count - 4} more") : string.Empty);

    // what does not go with the choice cannot be set
    private void Follow()
    {
        bool looks = inspect.IsChecked == true, text = edit.IsChecked == true;
        choices.IsEnabled = !looks;
        inline.IsEnabled = text;
        flac.IsEnabled = text;
        lanes.IsEnabled = tracks.IsChecked != true;
        // a new song has the tempo of the module anyway
        tempo.IsEnabled = intoSong.IsChecked == true;
        ok.Content = looks ? "Open" : "Import";
    }

    private static RadioButton Choice(string group, string title, string more)
    {
        StackPanel words = new();
        TextBlock head = Line(title);
        words.Children.Add(head);
        if (more.Length > 0)
        {
            TextBlock small = Line(more);
            small.FontSize = 11;
            small.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            words.Children.Add(small);
        }

        RadioButton choice = new() { GroupName = group, Content = words, Margin = new Thickness(0, 6, 0, 2) };
        AutomationProperties.SetName(choice, title);
        return choice;
    }

    private static DockPanel Row(string title, FrameworkElement control)
    {
        DockPanel row = new() { Margin = new Thickness(0, 6, 0, 2) };
        TextBlock words = Line(title);
        words.Width = 150;
        words.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(words);
        row.Children.Add(control);
        return row;
    }

    private static TextBlock Line(string text)
    {
        TextBlock line = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return line;
    }
}
