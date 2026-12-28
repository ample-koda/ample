using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a .mid file holds for its viewer: the details as text, the notes of all tracks and of each track.</summary>
/// <param name="Details">The text of "MIDI file details".</param>
/// <param name="Tracks">"All tracks" first, then each track that plays, with its notes.</param>
public sealed record MidiOverview(string Details, IReadOnlyList<(string Label, MidiFileNotes Notes)> Tracks)
{
    /// <summary>Reads a MIDI file of the project (a path inside it, within the size limit of the engine).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The path from the project folder.</param>
    /// <returns>The overview.</returns>
    public static MidiOverview Read(string projectRoot, string relative)
    {
        BlockNode Probe(string? track)
        {
            BlockNode probe = new() { Type = "midi", Name = "viewer" };
            probe.Parameters.Add(new Parameter("file", relative, 0));
            if (track is not null) probe.Parameters.Add(new Parameter("track", track, 0));
            return probe;
        }

        MidiFileNotes all = MidiFileNotes.Read(projectRoot, Probe(null));   // refuses a path that is not a MIDI file of the project
        string full = Ample.Audio.Engine.BuiltInRenderers.MidiFile(projectRoot, Probe(null))!;
        SmfFile file = SmfReader.Parse(Ample.Audio.Engine.BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard);
        List<(string, MidiFileNotes)> tracks = [("All tracks", all)];
        foreach (MidiTrackDetail t in MidiDetails.Tracks(file).Where(t => t.Notes > 0).Take(MidiImport.MaxTracks))
        {
            MidiFileNotes one = MidiFileNotes.Read(projectRoot, Probe(t.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            tracks.Add(($"Track {t.Index}: {t.Name}", one));
        }

        return new MidiOverview(MidiDetails.Text(file, relative), tracks);
    }
}

/// <summary>
/// V1: a .mid file as a read-only document tab: its notes in the piano roll (all tracks or one), the details of the file, and a button that copies what is shown
/// into a new midi-clip of the open song, where it can be changed.
/// </summary>
public sealed class MidiDocument : UserControl, IStudioDocument, IBinaryViewer
{
    private readonly PianoRollView roll = new();
    private readonly ComboBox tracks = new() { MinWidth = 200 };
    private readonly MidiOverview overview;
    private string shown = string.Empty;
    private int bars = 4;
    private double meter = 4;

    /// <summary>Initializes a new instance of the <see cref="MidiDocument"/> class.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="overview">What it holds.</param>
    public MidiDocument(string path, MidiOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        Path = path;
        this.overview = overview;
        System.Windows.Automation.AutomationProperties.SetName(this, "MIDI file " + System.IO.Path.GetFileName(path));
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(tracks, "Track");
        tracks.ItemsSource = overview.Tracks.Select(t => t.Label).ToList();
        tracks.SelectionChanged += (_, _) => ShowTrack();
        bar.Children.Add(tracks);
        Button copy = new() { Content = "Copy to an editable clip", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 8, 0) };
        copy.ToolTip = "A new midi-clip with these notes in the song you worked in last";
        copy.Click += (_, _) => CopyRequested?.Invoke(CopyName(), Copy().Text, Copy().Bars);
        bar.Children.Add(copy);
        bar.Children.Add(new TextBlock { Text = "Read-only", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });

        TextBox details = new()
        {
            Text = overview.Details,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            BorderThickness = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(details, "Details of the file");
        TabControl tabs = new();
        tabs.Items.Add(new TabItem { Header = "Notes", Content = RowScrollBar.Beside(roll) });
        tabs.Items.Add(new TabItem { Header = "Details", Content = details });
        roll.NotesChanged += _ =>
        {
            StatusChanged?.Invoke("A MIDI file is read-only: copy it to an editable clip to change it.");
            roll.Show(shown, meter, bars);   // the drawn change is taken back
        };
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(tabs);
        Content = root;
        tracks.SelectedIndex = 0;
    }

    /// <summary>Raised by the copy button with a name for the clip, the notes text (with channel, bank and program) and the bars.</summary>
    public event Action<string, string, int>? CopyRequested;

    /// <summary>The notes of the chosen track as a clip takes them.</summary>
    /// <returns>The text and the bars.</returns>
    internal (string Text, int Bars) Copy() => (Chosen.ToNotesText(meter), bars);

    private MidiFileNotes Chosen => overview.Tracks[Math.Max(0, tracks.SelectedIndex)].Notes;

    /// <summary>A block name made from the file name: letters, digits and dashes, starting with a letter.</summary>
    /// <returns>The name.</returns>
    internal string CopyName()
    {
        string name = string.Concat(System.IO.Path.GetFileNameWithoutExtension(Path).ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');
        while (name.Contains("--", StringComparison.Ordinal)) name = name.Replace("--", "-", StringComparison.Ordinal);
        return name.Length == 0 || !char.IsAsciiLetter(name[0]) ? "midi" : name[..Math.Min(name.Length, 32)].TrimEnd('-');
    }

    private void ShowTrack()
    {
        MidiFileNotes notes = Chosen;
        double lastBeat = notes.Notes.Count == 0 ? 0 : notes.Notes.Max(n => n.EndTick) / (double)notes.Ppq;
        bars = Math.Max(1, (int)Math.Ceiling(lastBeat / meter));
        shown = notes.ToNotesText(meter, plain: true);
        roll.Show(shown, meter, Math.Max(4, bars));
    }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => string.Empty;

    /// <inheritdoc/>
    public bool Dirty => false;

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics => [];

    /// <inheritdoc/>
    public DocumentPlace Place { get; set; }

    /// <inheritdoc/>
    public event Action? DirtyChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <inheritdoc/>
    public Task SaveAsync()
    {
        StatusChanged?.Invoke(System.IO.Path.GetFileName(Path) + " is shown read-only: there is nothing to save.");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Undo() => StatusChanged?.Invoke("Nothing to undo.");

    /// <inheritdoc/>
    public void Redo() => StatusChanged?.Invoke("Nothing to redo.");

    /// <inheritdoc/>
    public void GoToLine(int line, int col)
    {
    }

    /// <inheritdoc/>
    public void ApplyEditorSettings(EditorSettings settings)
    {
    }

    /// <inheritdoc/>
    public void ApplyReduxSettings(ReduxSettings settings)
    {
    }

    /// <inheritdoc/>
    public void FlushRedux()
    {
    }

    /// <inheritdoc/>
    public bool KeepDraft() => true;

    /// <inheritdoc/>
    public void DiscardChanges()
    {
    }

    /// <inheritdoc/>
    public void RestoreDraft(string text)
    {
    }

    /// <inheritdoc/>
    public void RestoreText(string text, string description) => StatusChanged?.Invoke(System.IO.Path.GetFileName(Path) + " is read-only.");

    /// <inheritdoc/>
    public void MarkSaved(string text)
    {
    }

    /// <inheritdoc/>
    public bool Revert() => false;

    /// <inheritdoc/>
    public void DiscardDraft(RecoveryDraft draft)
    {
    }

    /// <inheritdoc/>
    public void ShowReplace()
    {
    }

    /// <inheritdoc/>
    public bool RunEditorCommand(string id) => false;

    /// <inheritdoc/>
    public void Close()
    {
    }
}
