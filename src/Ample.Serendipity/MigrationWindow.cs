using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Midi;
using Ample.Engine.Midi;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the assistant "Bring a song from another program" asks to be made.</summary>
/// <param name="Name">The name of the song.</param>
/// <param name="MidiPath">The MIDI file on this computer, or null.</param>
/// <param name="Midi">What it holds, or null.</param>
/// <param name="Choices">What its tracks become.</param>
/// <param name="Audio">The WAV files on this computer with how long they last.</param>
public sealed record MigrationWish(string Name, string? MidiPath, MigrationMidi? Midi, IReadOnlyList<MigrationChoice> Choices, IReadOnlyList<(string Path, double Seconds)> Audio);

/// <summary>
/// "Bring a song from another program" (issue 65), as on the web: one MIDI file with the notes and a WAV per track. It shows what each track becomes and copies nothing: the main window
/// does that after "Make the song". The project files of other programs are not read; dropping one opens this window with the explanation.
/// </summary>
public sealed class MigrationWindow : Window
{
    /// <summary>The extensions of project files of other programs people try first.</summary>
    public static readonly IReadOnlyList<string> ProjectExtensions = [".flp", ".als", ".logicx", ".cpr", ".ptx", ".rpp", ".song", ".reason", ".band", ".dawproject", ".aup3"];

    private readonly SpecData spec;
    private readonly Func<string, string?> nameError;
    private readonly List<(string Path, double Seconds, CheckBox Box)> audio = [];
    private readonly List<(MigrationTrack Track, CheckBox Box, ComboBox Becomes, string Guess)> tracks = [];
    private readonly StackPanel rows = new();
    private readonly StackPanel problems = new();
    private readonly TextBlock dropText = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock timing = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox name = new() { Width = 220, Margin = new Thickness(6, 0, 0, 0) };
    private readonly Button make = new() { Content = "Make the song", Padding = new Thickness(14, 4, 14, 4), IsEnabled = false };
    private string? midiPath;
    private MigrationMidi? midi;

    /// <summary>Initializes a new instance of the <see cref="MigrationWindow"/> class.</summary>
    /// <param name="spec">The language data.</param>
    /// <param name="nameError">Why a name cannot be the name of the song, or null.</param>
    public MigrationWindow(SpecData spec, Func<string, string?> nameError)
    {
        this.spec = spec;
        this.nameError = nameError;
        Title = "Bring a song from another program";
        Width = 700;
        Height = 560;
        MinWidth = 520;
        MinHeight = 420;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        AllowDrop = true;
        AutomationProperties.SetName(this, Title);
        DockPanel root = new() { Margin = new Thickness(18) };
        StackPanel top = new();
        top.Children.Add(Words("1. In the other program, export the notes as one MIDI file, and every track as a WAV of its own that starts at the beginning of the song."));
        top.Children.Add(Words("2. Drop the files here. Only the MIDI file or only the WAV files works too."));
        Button drop = new() { Content = dropText, MinHeight = 64, Margin = new Thickness(0, 4, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(drop, "Drop the files here, or press to choose them");
        drop.Click += (_, _) => Choose();
        top.Children.Add(drop);
        top.Children.Add(problems);
        top.Children.Add(Words("3. This is what each track becomes."));
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        StackPanel bottom = new();
        bottom.Children.Add(Words("Effects, automation and plugins are not copied. You still hear them in the WAV files. "
            + "A WAV at another rate than 44.1 kHz plays in mono."));
        DockPanel last = new() { Margin = new Thickness(0, 8, 0, 0) };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        AutomationProperties.SetName(cancel, "Cancel");
        AutomationProperties.SetName(make, "Make the song");
        AutomationProperties.SetName(name, "Name of the song");
        make.Click += (_, _) => Accept();
        buttons.Children.Add(cancel);
        buttons.Children.Add(make);
        DockPanel.SetDock(buttons, Dock.Right);
        last.Children.Add(buttons);
        StackPanel left = new() { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock { Text = "Name", VerticalAlignment = VerticalAlignment.Center });
        left.Children.Add(name);
        timing.Margin = new Thickness(14, 0, 0, 0);
        left.Children.Add(timing);
        last.Children.Add(left);
        bottom.Children.Add(last);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Take(files);
        };
        Redraw();
    }

    /// <summary>Gets what was asked, after "Make the song".</summary>
    public MigrationWish? Wish { get; private set; }

    /// <summary>Gets what the tracks become as the window stands now; a track without its tick is not there.</summary>
    internal IReadOnlyList<MigrationChoice> Choices => [.. tracks.Where(t => t.Box.IsChecked == true).Select(t => new MigrationChoice(t.Track.Index, InstrumentOf(t.Becomes)))];

    /// <summary>Sets the row of a track, as its box and its list do (the tests do this).</summary>
    /// <param name="track">The number of the track.</param>
    /// <param name="bring">Whether it comes along.</param>
    /// <param name="instrument">What it becomes.</param>
    internal void SetRow(int track, bool bring, string instrument)
    {
        (_, CheckBox box, ComboBox becomes, _) = tracks.First(t => t.Track.Index == track);
        box.IsChecked = bring;
        becomes.SelectedItem = becomes.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == instrument);
    }

    private static string InstrumentOf(ComboBox becomes) => (string)((ComboBoxItem)becomes.SelectedItem).Tag;

    /// <summary>Whether a file is the project of another program.</summary>
    /// <param name="path">The file.</param>
    /// <returns>True when it is.</returns>
    public static bool IsForeignProject(string path) => ProjectExtensions.Contains(Path.GetExtension(path ?? string.Empty).ToLowerInvariant(), StringComparer.Ordinal);

    /// <summary>Takes files that were dropped or chosen: a MIDI file and WAV files; the others are named with the reason.</summary>
    /// <param name="files">The files.</param>
    public void Take(IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        problems.Children.Clear();
        foreach (string file in files)
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            try
            {
                if (extension is ".mid" or ".midi") TakeMidi(file);
                else if (extension == ".wav") TakeWav(file);
                else if (IsForeignProject(file)) Problem(file, "a project of another program cannot be read: export MIDI and a WAV per track there, and drop those here");
                else Problem(file, "only .mid and .wav files are used");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SmfFormatException)
            {
                Problem(file, ex.Message.TrimEnd('.'));
            }
        }

        Redraw();
    }

    private void TakeMidi(string file)
    {
        if (midiPath is not null && !string.Equals(midiPath, file, StringComparison.OrdinalIgnoreCase))
        {
            Problem(file, "one MIDI file at a time: the first one is used");
            return;
        }

        if (new FileInfo(file).Length > SmfLimits.Standard.MaxFileBytes) throw new SmfFormatException("it is bigger than the 64 MB limit");
        MigrationMidi read = SongMigration.Read(File.ReadAllBytes(file), spec);
        (midiPath, midi) = (file, read);
    }

    private void TakeWav(string file)
    {
        if (audio.Any(a => string.Equals(a.Path, file, StringComparison.OrdinalIgnoreCase))) return;
        using FileStream wav = File.OpenRead(file);
        if (SongMigration.LengthOf(wav) is not { } length)
        {
            Problem(file, "it is not a WAV file that can be read");
            return;
        }

        audio.Add((file, length.Seconds, Tick(Path.GetFileNameWithoutExtension(file))));
    }

    private void Problem(string file, string why)
    {
        TextBlock line = Words(Path.GetFileName(file) + ": " + why + ".");
        line.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        problems.Children.Add(line);
    }

    // the rows of the files; the choices of the tracks are worked out again, because a WAV that came in later can take the place of the notes of the same name
    private void Redraw()
    {
        // what the person set stays when a file comes later: a tick that was taken away, an instrument that is not the guess
        Dictionary<int, (bool Bring, string? Instrument)> set = tracks.ToDictionary(
            t => t.Track.Index, t => (t.Box.IsChecked == true, InstrumentOf(t.Becomes) is var now && now != t.Guess ? now : null));
        tracks.Clear();
        IReadOnlyList<MigrationChoice> first = SongMigration.FirstChoices(midi, audio.Select(a => Path.GetFileNameWithoutExtension(a.Path)));
        foreach (MigrationTrack track in midi?.Tracks ?? [])
        {
            ComboBox becomes = new() { Width = 260 };
            foreach ((string id, string label, _) in SongMigration.Instruments) becomes.Items.Add(new ComboBoxItem { Content = label, Tag = id });
            becomes.Items.Add(new ComboBoxItem { Content = "Notes only, no sound", Tag = SongMigration.NotesOnly });
            string guess = first.First(c => c.Track == track.Index).Instrument;
            (bool bring, string? own) = set.TryGetValue(track.Index, out (bool Bring, string? Instrument) before) ? before : (true, null);
            string wanted = own ?? guess;
            becomes.SelectedItem = becomes.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == wanted);
            AutomationProperties.SetName(becomes, "Instrument of " + track.Name);
            CheckBox box = Tick(track.Name);
            box.IsChecked = bring;
            tracks.Add((track, box, becomes, own is null ? guess : string.Empty));   // a choice of the person stays one, also when a new guess is the same
        }

        rows.Children.Clear();
        foreach ((_, _, CheckBox box) in audio) rows.Children.Add(Row(box, new TextBlock { Text = "WAV, one line", VerticalAlignment = VerticalAlignment.Center }));
        foreach ((MigrationTrack track, CheckBox box, ComboBox becomes, _) in tracks)
        {
            box.Content = $"{track.Name}  ({DryRunPlan.Counted(track.Notes, "note")})";
            rows.Children.Add(Row(box, becomes));
        }

        string wavs = DryRunPlan.Counted(audio.Count, "WAV file");
        dropText.Text = midiPath is null && audio.Count == 0 ? "Drop the files here, or press to choose them"
            : string.Join(" · ", new[] { midiPath is null ? null : Path.GetFileName(midiPath), audio.Count == 0 ? null : wavs }.OfType<string>());
        timing.Text = midi is { } m ? $"{m.Timeline.Tempo.ToString("0.##", CultureInfo.InvariantCulture)} BPM, {m.Timeline.Meter.Top}/{m.Timeline.Meter.Bottom}" : string.Empty;
        if (name.Text.Length == 0 && (midiPath ?? audio.FirstOrDefault().Path) is { } source) name.Text = Path.GetFileNameWithoutExtension(source);
        make.IsEnabled = midiPath is not null || audio.Count > 0;
    }

    private void Choose()
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Title = "Choose a MIDI file and WAV files", Filter = "MIDI and WAV (*.mid;*.midi;*.wav)|*.mid;*.midi;*.wav", Multiselect = true };
        if (dialog.ShowDialog(this) == true) Take(dialog.FileNames);
    }

    private void Accept()
    {
        problems.Children.Clear();
        string? wrong = nameError(name.Text);
        IReadOnlyList<MigrationChoice> choices = Choices;
        List<(string Path, double Seconds)> sounds = [.. audio.Where(a => a.Box.IsChecked == true).Select(a => (a.Path, a.Seconds))];
        if (choices.Count + sounds.Count == 0) wrong ??= "Choose at least one track.";
        if (wrong is not null)
        {
            TextBlock line = Words(wrong);
            line.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            problems.Children.Add(line);
            return;
        }

        Wish = new MigrationWish(name.Text.Trim(), choices.Count > 0 ? midiPath : null, choices.Count > 0 ? midi : null, choices, sounds);
        DialogResult = true;
    }

    private static CheckBox Tick(string label)
    {
        CheckBox box = new() { Content = label, IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, "Bring " + label);
        return box;
    }

    private static DockPanel Row(CheckBox box, FrameworkElement what)
    {
        // a control has one parent: the row of before lets go of it
        (box.Parent as Panel)?.Children.Remove(box);
        (what.Parent as Panel)?.Children.Remove(what);
        DockPanel row = new() { Margin = new Thickness(0, 3, 0, 3) };
        DockPanel.SetDock(what, Dock.Right);
        row.Children.Add(what);
        row.Children.Add(box);
        return row;
    }

    private static TextBlock Words(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
}
