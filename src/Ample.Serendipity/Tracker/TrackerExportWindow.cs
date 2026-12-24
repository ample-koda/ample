using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Tracker;
using Microsoft.Win32;

namespace Ample.Serendipity.Tracker;

/// <summary>
/// The export of a module: a file for another tracker with everything that file cannot hold in a list, or the sound. The button says when something is lost, and what was seen is
/// what is written: when the music changes in between, the new list is shown first.
/// </summary>
public sealed class TrackerExportWindow : Window
{
    private static readonly (string Title, ExportFormat Format)[] Sounds = [("Sound: WAV", ExportFormat.Wav), ("Sound: FLAC", ExportFormat.Flac), ("Sound: MP3", ExportFormat.Mp3)];

    private readonly TrackerExportSource source;
    private readonly ComboBox target = new(), subsong = new(), parts = new(), length = new(), depth = new();
    private readonly StackPanel losses = new();
    private readonly TextBlock head;
    private readonly Button export = new() { MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) }, cancel;
    private readonly ProgressBar bar = new() { Height = 6, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly FrameworkElement subsongRow, partsRow, lengthRow, depthRow;
    private readonly CancellationTokenSource closing = new();
    private CancellationTokenSource? work;
    private TrackerExportPlan? plan;
    private int look;

    /// <summary>Initializes a new instance of the <see cref="TrackerExportWindow"/> class.</summary>
    /// <param name="source">What is exported.</param>
    internal TrackerExportWindow(TrackerExportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        this.source = source;
        Title = "Export " + source.Name;
        Width = 560;
        Height = 480;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Back");
        foreach ((_, string title, _) in TrackerExporter.Targets) target.Items.Add(title);
        foreach ((string title, _) in Sounds) target.Items.Add(title);
        foreach (string item in new[] { "The mix", "A file for every channel", "A file for every instrument" }) parts.Items.Add(item);
        foreach (string item in new[] { "As long as the module, to the sample", "Whole bars of the song" }) length.Items.Add(item);
        foreach (string item in new[] { "32-bit float", "16-bit" }) depth.Items.Add(item);
        parts.SelectedIndex = length.SelectedIndex = depth.SelectedIndex = 0;

        DockPanel body = new() { Margin = new Thickness(16) };
        StackPanel top = new();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(Row("Export as", target));
        subsongRow = Row("Song in the module", subsong);
        partsRow = Row("Parts", parts);
        lengthRow = Row("Length", length);
        depthRow = Row("Samples", depth);
        foreach (FrameworkElement row in new[] { subsongRow, partsRow, lengthRow, depthRow }) top.Children.Add(row);
        head = Line(string.Empty);
        head.Margin = new Thickness(0, 10, 0, 4);
        top.Children.Add(head);
        body.Children.Add(top);

        StackPanel bottom = new();
        DockPanel.SetDock(bottom, Dock.Bottom);
        bottom.Children.Add(bar);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        cancel = new Button { Content = "Close", IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 2, 8, 2) };
        cancel.Click += (_, _) => Leave();
        export.Click += (_, _) => _ = ExportAsync();
        buttons.Children.Add(export);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);
        body.Children.Add(bottom);
        body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = losses });
        Content = body;
        AutomationProperties.SetName(this, "Export of " + source.Name);
        AutomationProperties.SetName(target, "Export as");
        AutomationProperties.SetName(subsong, "Song in the module");
        AutomationProperties.SetName(parts, "Parts");
        AutomationProperties.SetName(length, "Length");
        AutomationProperties.SetName(depth, "Samples");
        AutomationProperties.SetName(losses, "What is lost");
        AutomationProperties.SetName(export, "Export");
        AutomationProperties.SetName(bar, "Progress");
        target.SelectionChanged += (_, _) => _ = PlanAsync();
        subsong.SelectionChanged += (_, _) => _ = PlanAsync();
        // a close by the cross, by Alt+F4 or with the window it belongs to stops the work it shows
        Closed += (_, _) =>
        {
            closing.Cancel();
            work?.Cancel();
        };
        Choose(source.First);
    }

    /// <summary>Gets or sets how FLAC and MP3 are made: the choices of the export of a song. The main window sets it.</summary>
    public static Func<ExportFormat, ExportFormatOptions> Encoder { get; set; } = format => new ExportSettings().For(format);

    /// <summary>Gets or sets what gives the path instead of a dialog of Windows: the title, the name and whether it is a folder. For tests.</summary>
    internal Func<string, string, bool, string?>? PathGiven { get; set; }

    /// <summary>Gets what was written last.</summary>
    internal IReadOnlyList<string> Written { get; private set; } = [];

    /// <summary>Gets the line above the list, and what happened.</summary>
    internal string Said => head.Text;

    /// <summary>Opens the window next to the editor, so a loss can be looked at while it is open.</summary>
    /// <param name="owner">The window.</param>
    /// <param name="source">What is exported.</param>
    public static void Open(Window? owner, TrackerExportSource source) => new TrackerExportWindow(source) { Owner = owner }.Show();

    /// <summary>Chooses a target by its id, or <c>wav</c>, <c>flac</c> or <c>mp3</c>.</summary>
    /// <param name="id">The id.</param>
    internal void Choose(string id)
    {
        int at = TrackerExporter.Targets.ToList().FindIndex(t => t.Id == id);
        target.SelectedIndex = at >= 0 ? at : TrackerExporter.Targets.Count + (id == "flac" ? 1 : id == "mp3" ? 2 : 0);
    }

    /// <summary>Chooses the parts and the length of a sound.</summary>
    /// <param name="stems">The parts.</param>
    /// <param name="wholeBars">Whether it lasts whole bars.</param>
    internal void Choose(TrackerStems stems, bool wholeBars)
    {
        parts.SelectedIndex = (int)stems;
        length.SelectedIndex = wholeBars ? 1 : 0;
    }

    /// <summary>Works the list out for what is chosen.</summary>
    /// <returns>A task that ends when it shows.</returns>
    internal async Task PlanAsync()
    {
        int mine = ++look;
        ExportFormat? sound = Sound;
        subsongRow.Visibility = sound is null && target.SelectedIndex > 1 && subsong.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        partsRow.Visibility = lengthRow.Visibility = sound is null ? Visibility.Collapsed : Visibility.Visible;
        depthRow.Visibility = sound == ExportFormat.Wav ? Visibility.Visible : Visibility.Collapsed;
        losses.Children.Clear();
        plan = null;
        if (sound is not null)
        {
            head.Text = "The sound of the module from its beginning, with the settings of the block.";
            export.Content = "Export";
            export.IsEnabled = work is null;
            return;
        }

        export.IsEnabled = false;
        head.Text = "Looking…";
        source.Refresh?.Invoke();
        string id = TrackerExporter.Targets[target.SelectedIndex].Id;
        int song = Math.Max(0, subsong.SelectedIndex) + 1;
        CancellationToken token = closing.Token;
        try
        {
            (TrackerExportPlan made, IReadOnlyList<string> songs) = await Task.Run(() =>
            {
                (TrackerLoaded loaded, _) = source.Load(token);
                string[] names = [.. loaded.Module.Sequences.Select((s, i) => (i + 1).ToString(CultureInfo.InvariantCulture) + (s.Name.Length > 0 ? " " + s.Name : string.Empty))];
                return (TrackerExporter.Plan(loaded, source.Name, id, Math.Min(song, Math.Max(1, names.Length)), token), (IReadOnlyList<string>)names);
            }, token);
            if (mine != look) return;
            if (subsong.Items.Count != songs.Count)
            {
                subsong.Items.Clear();
                foreach (string name in songs) subsong.Items.Add(name);
                subsong.SelectedIndex = songs.Count > 0 ? 0 : -1;   // this asks again, with the list there
                if (songs.Count > 0) return;
            }

            Show(made);
        }
        catch (OperationCanceledException)
        {
            // the window is closed
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (mine == look) head.Text = ex.Message;
        }
    }

    /// <summary>Does what the button says.</summary>
    /// <returns>A task that ends when it is done.</returns>
    internal async Task ExportAsync()
    {
        if (work is not null) return;
        ExportFormat? sound = Sound;
        TrackerExportPlan? seen = plan;
        if (sound is null && seen is null) return;
        TrackerAudioOptions options = new((TrackerStems)Math.Max(0, parts.SelectedIndex), length.SelectedIndex == 1, sound != ExportFormat.Wav || depth.SelectedIndex == 0);
        bool folder = sound is not null && options.Stems != TrackerStems.None;
        string name = sound is { } f ? TrackerNewFiles.SafeStem(source.Name) + ExportOptions.Extension(f) : seen!.FileName;
        if (Where(folder, name) is not { } path) return;
        int song = Math.Max(0, subsong.SelectedIndex) + 1;
        source.Refresh?.Invoke();
        using CancellationTokenSource mine = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        work = mine;
        CancellationToken token = mine.Token;
        export.IsEnabled = target.IsEnabled = false;
        cancel.Content = "Stop";
        bar.Value = 0;
        bar.Visibility = Visibility.Visible;
        string done;
        try
        {
            if (sound is { } format)
            {
                Progress<double> progress = new(p => bar.Value = p);
                (IReadOnlyList<string> files, IReadOnlyList<string> notes) = await TrackerExportJob.WriteSoundAsync(
                    source, options, format, Encoder(format), path, ((IProgress<double>)progress).Report, token);
                Written = files;
                done = $"Written: {(files.Count == 1 ? files[0] : DryRunPlan.Counted(files.Count, "file") + " in " + path)}." + string.Concat(notes.Select(n => " " + n));
            }
            else
            {
                Written = await Task.Run(() => TrackerExportJob.WriteModule(source, seen!.Target, song, seen.PlanId, path, token), token);
                done = $"Written: {Written[0]}{(Written.Count > 1 ? " and " + DryRunPlan.Counted(Written.Count - 1, "sample") : string.Empty)}.";
            }
        }
        catch (OperationCanceledException)
        {
            done = "Stopped; nothing was written.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            done = ex.Message;
        }
        finally
        {
            work = null;
            export.IsEnabled = target.IsEnabled = true;
            cancel.Content = "Close";
            bar.Visibility = Visibility.Collapsed;
        }

        if (closing.IsCancellationRequested) return;
        await PlanAsync();   // the list of the music as it is now
        head.Text = done + (sound is null ? "\n" + head.Text : string.Empty);
    }

    private ExportFormat? Sound => target.SelectedIndex >= TrackerExporter.Targets.Count ? Sounds[target.SelectedIndex - TrackerExporter.Targets.Count].Format : null;

    private void Show(TrackerExportPlan made)
    {
        plan = made.Refusals.Count == 0 ? made : null;
        export.IsEnabled = plan is not null && work is null;
        export.Content = made.Losses.Count > 0 ? "Export with these losses" : "Export";
        head.Text = made.Refusals.Count > 0 ? "This cannot be exported like this:"
            : made.Losses.Count > 0 ? $"This format cannot hold everything. You lose {TrackerExporter.Count(made)}:" : "Nothing is lost.";
        foreach (string refusal in made.Refusals) losses.Children.Add(Line(refusal));
        foreach (TrackerLoss loss in made.Losses)
        {
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 6) };
            if (loss.First.Pattern >= 0 && source.GoTo is { } go)
            {
                Button first = new() { Content = "Go to first", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(first, "Go to first: " + TrackerExporter.Line(loss));
                first.Click += (_, _) => go(loss.First);
                DockPanel.SetDock(first, Dock.Right);
                row.Children.Add(first);
            }

            row.Children.Add(Line(TrackerExporter.Line(loss)));
            losses.Children.Add(row);
        }
    }

    private string? Where(bool folder, string name)
    {
        string title = folder ? "Choose a folder for the parts" : "Export " + source.Name;
        if (PathGiven is { } given) return given(title, name, folder);
        if (folder)
        {
            OpenFolderDialog choose = new() { Title = title, InitialDirectory = source.Root };
            return choose.ShowDialog(this) == true ? choose.FolderName : null;
        }

        string extension = Path.GetExtension(name);
        SaveFileDialog save = new() { Title = title, FileName = name, InitialDirectory = source.Root, AddExtension = true, OverwritePrompt = true, Filter = $"*{extension}|*{extension}" };
        return save.ShowDialog(this) == true ? save.FileName : null;
    }

    // Stop ends the work and leaves the window; Close closes it
    private void Leave()
    {
        if (work is { } running) running.Cancel();
        else Close();
    }

    private static DockPanel Row(string title, FrameworkElement control)
    {
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 6) };
        TextBlock words = Line(title);
        words.Width = 150;
        words.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(words);
        row.Children.Add(control);
        return row;
    }

    private static TextBlock Line(string text)
    {
        TextBlock line = new() { Text = text, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return line;
    }
}
