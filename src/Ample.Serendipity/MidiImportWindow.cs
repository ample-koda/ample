using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The preview of a MIDI import: every track with its name, instrument, notes and bars and a check box (the tracks that play notes are checked), and the
/// choice of the timing: an empty song takes the file's tempo and meter, a song with blocks keeps its own unless the person chooses the file's. Import makes
/// the blocks as one change; Cancel (also Escape) makes nothing.
/// </summary>
public sealed class MidiImportWindow : Window
{
    private readonly List<(CheckBox Box, MidiTrackInfo Track)> boxes = [];
    private readonly RadioButton fileTiming;
    private readonly CheckBox keepChanges;
    private readonly Button import;

    /// <summary>Initializes a new instance of the <see cref="MidiImportWindow"/> class.</summary>
    /// <param name="fileName">The name of the MIDI file.</param>
    /// <param name="info">What the file holds.</param>
    /// <param name="emptySong">Whether the song has no blocks yet.</param>
    /// <param name="songTiming">The song's tempo and meter as people read them ("120 BPM, 4/4").</param>
    public MidiImportWindow(string fileName, MidiImportInfo info, bool emptySong, string songTiming)
    {
        ArgumentNullException.ThrowIfNull(info);
        Title = "Import MIDI: " + fileName;
        Width = 720;
        Height = 520;
        MinWidth = 480;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Import MIDI");

        DockPanel root = new() { Margin = new Thickness(16) };
        string fileTimingText = $"{info.Tempo.ToString("0.##", CultureInfo.InvariantCulture)} BPM, {info.MeterTop}/{info.MeterBottom}";
        TextBlock top = new()
        {
            Text = $"{fileName}: {DryRunPlan.Counted(info.Tracks.Count, "track")}, {DryRunPlan.Counted(info.Bars, "bar")}, {fileTimingText}. "
                + "Each checked track becomes a midi block of the song; the file is kept in the project.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        StackPanel bottom = new();
        fileTiming = new RadioButton { Content = "Use the file's tempo and meter (" + fileTimingText + ")", GroupName = "timing", Margin = new Thickness(0, 6, 0, 0) };
        RadioButton songTimingChoice = new() { Content = "Keep the song's tempo and meter (" + songTiming + ")", GroupName = "timing", Margin = new Thickness(0, 4, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(fileTiming, "Use the file's tempo and meter");
        System.Windows.Automation.AutomationProperties.SetName(songTimingChoice, "Keep the song's tempo and meter");
        keepChanges = new CheckBox
        {
            Content = $"Keep the tempo changes ({DryRunPlan.Counted(info.Changes, "change")} of tempo or meter)",
            IsChecked = true,
            Margin = new Thickness(20, 4, 0, 0),
            Visibility = info.Changes > 0 ? Visibility.Visible : Visibility.Collapsed,
            ToolTip = "Each change goes into the song at its own bar and beat. Off: the song keeps the first tempo and meter of the file.",
        };
        System.Windows.Automation.AutomationProperties.SetName(keepChanges, "Keep the tempo changes");
        // it is a part of the choice above it
        keepChanges.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(RadioButton.IsChecked)) { Source = fileTiming });
        fileTiming.IsChecked = emptySong;
        songTimingChoice.IsChecked = !emptySong;
        bottom.Children.Add(fileTiming);
        bottom.Children.Add(keepChanges);
        bottom.Children.Add(songTimingChoice);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        import = new Button { Content = "Import", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        System.Windows.Automation.AutomationProperties.SetName(import, "Import");
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel");
        import.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(import);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        HashSet<int> checkedAtFirst = [.. MidiImport.DefaultTracks(info)];
        StackPanel rows = new();
        foreach (MidiTrackInfo track in info.Tracks)
        {
            string instrument = track.Instrument.Length > 0 ? track.Instrument : "no notes";
            CheckBox box = new()
            {
                Content = $"{track.Index}. {track.Name}  ({instrument}, {DryRunPlan.Counted(track.Notes, "note")}, {DryRunPlan.Counted(track.Bars, "bar")})",
                IsChecked = checkedAtFirst.Contains(track.Index),
                Margin = new Thickness(0, 2, 0, 2),
            };
            System.Windows.Automation.AutomationProperties.SetName(box, "Track " + track.Index.ToString(CultureInfo.InvariantCulture) + " " + track.Name);
            box.Checked += (_, _) => Refresh();
            box.Unchecked += (_, _) => Refresh();
            boxes.Add((box, track));
            rows.Children.Add(box);
        }

        root.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Refresh();
    }

    /// <summary>Gets the chosen track numbers.</summary>
    public IReadOnlyList<int> Chosen => [.. boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Track.Index)];

    /// <summary>Gets whether the song takes the file's tempo and meter.</summary>
    public bool TakeTiming => fileTiming.IsChecked == true;

    /// <summary>Gets whether the song also takes the later changes of the file.</summary>
    public bool KeepChanges => TakeTiming && keepChanges.Visibility == Visibility.Visible && keepChanges.IsChecked == true;

    /// <summary>Shows the preview; null on Cancel, else the tracks and the timing choice.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="fileName">The name of the MIDI file.</param>
    /// <param name="info">What the file holds.</param>
    /// <param name="emptySong">Whether the song has no blocks yet.</param>
    /// <param name="songTiming">The song's tempo and meter.</param>
    /// <returns>The choice, or null.</returns>
    public static (IReadOnlyList<int> Tracks, bool TakeTiming, bool KeepChanges)? Ask(Window owner, string fileName, MidiImportInfo info, bool emptySong, string songTiming)
    {
        MidiImportWindow window = new(fileName, info, emptySong, songTiming) { Owner = owner };
        return window.ShowDialog() == true && window.Chosen.Count > 0 ? (window.Chosen, window.TakeTiming, window.KeepChanges) : null;
    }

    private void Refresh() => import.IsEnabled = boxes.Any(b => b.Box.IsChecked == true);
}
