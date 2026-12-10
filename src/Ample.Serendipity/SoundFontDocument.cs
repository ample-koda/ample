using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Ample.Audio.Instruments;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A document that shows a binary file read-only (a SoundFont): it has no text, is never dirty and is not compared with the disk as text.</summary>
public interface IBinaryViewer
{
}

/// <summary>
/// A SoundFont (.sf2) as a read-only document tab (todo V5): the bank's name and version, the presets (bank, program, name, zones) and the samples (name, length,
/// rate, root key, kind), read with the bounds-checked <c>Sf2Reader</c> through <see cref="Sf2Overview"/>. A preset can be heard: Play (or a double click) renders
/// one middle C with the built-in gm renderer (<see cref="GmNoteSounds"/>, the piano roll's own audition) and plays it. Names from the file are shown as text only.
/// </summary>
public sealed class SoundFontDocument : UserControl, IStudioDocument, IBinaryViewer
{
    /// <summary>The note a preset plays when it is auditioned (middle C).</summary>
    public const int PreviewPitch = 60;

    /// <summary>Gets or sets the place in the file; a read-only viewer has no caret or scroll to bring back.</summary>
    public DocumentPlace Place { get; set; }

    private readonly string projectPath;
    private readonly GmNoteSounds sounds;
    private readonly ListView presets;
    private readonly TextBlock status;

    /// <summary>Initializes a new instance of the <see cref="SoundFontDocument"/> class.</summary>
    /// <param name="session">The open project.</param>
    /// <param name="path">The full path of the file (inside the project).</param>
    /// <param name="overview">What the file holds.</param>
    public SoundFontDocument(StudioSession session, string path, Sf2Overview overview)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(overview);
        Path = path;
        Overview = overview;
        projectPath = session.RelativePath(path);
        sounds = new GmNoteSounds(session.Spec, session.ProjectRoot);
        System.Windows.Automation.AutomationProperties.SetName(this, "SoundFont " + System.IO.Path.GetFileName(path));

        DockPanel root = new() { Margin = new Thickness(12) };
        StackPanel head = new();
        head.Children.Add(new TextBlock { Text = Header(overview, System.IO.Path.GetFileName(path)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        head.Children.Add(new TextBlock { Text = Counts(overview), Margin = new Thickness(0, 0, 0, 8), Opacity = 0.85 });
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        Button play = new() { Content = "Play the preset", Padding = new Thickness(10, 2, 10, 2) };
        System.Windows.Automation.AutomationProperties.SetName(play, "Play the preset");
        play.Click += (_, _) => _ = PlaySelectedAsync();
        actions.Children.Add(play);
        status = new TextBlock { Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(status);
        head.Children.Add(actions);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        presets = Table(
            "Presets",
            overview.Presets,
            [("Bank", nameof(Sf2PresetInfo.Bank), 60), ("Program", nameof(Sf2PresetInfo.Program), 70), ("Name", nameof(Sf2PresetInfo.Name), 260), ("Zones", nameof(Sf2PresetInfo.Zones), 60)]);
        presets.MouseDoubleClick += (_, _) => _ = PlaySelectedAsync();
        presets.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = PlaySelectedAsync();
        };
        if (overview.Presets.Count > 0) presets.SelectedIndex = 0;
        ListView samples = Table(
            "Samples",
            overview.Samples,
            [("Name", nameof(Sf2SampleInfo.Name), 240), ("Frames", nameof(Sf2SampleInfo.Frames), 90), ("Rate", nameof(Sf2SampleInfo.Rate), 70),
                ("Root key", nameof(Sf2SampleInfo.OriginalPitch), 70), ("Kind", nameof(Sf2SampleInfo.Kind), 120)]);
        TabControl tabs = new();
        System.Windows.Automation.AutomationProperties.SetName(tabs, "SoundFont views");
        tabs.Items.Add(new TabItem { Header = $"Presets ({overview.PresetCount.ToString(CultureInfo.InvariantCulture)})", Content = presets });
        tabs.Items.Add(new TabItem { Header = $"Samples ({overview.SampleCount.ToString(CultureInfo.InvariantCulture)})", Content = samples });
        root.Children.Add(tabs);
        Content = root;
    }

    /// <summary>Gets what the file holds.</summary>
    public Sf2Overview Overview { get; }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => string.Empty;

    /// <inheritdoc/>
    public bool Dirty => false;

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics => [];

    /// <inheritdoc/>
    public event Action? DirtyChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <summary>Whether a path is a SoundFont that opens in this viewer.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for .sf2.</returns>
    public static bool Is(string path) => string.Equals(System.IO.Path.GetExtension(path ?? string.Empty), ".sf2", StringComparison.OrdinalIgnoreCase);

    /// <summary>The first line of the viewer: the name of the bank (or the file) and its version.</summary>
    /// <param name="overview">The overview.</param>
    /// <param name="fileName">The file name.</param>
    /// <returns>The text.</returns>
    public static string Header(Sf2Overview overview, string fileName)
    {
        ArgumentNullException.ThrowIfNull(overview);
        string name = overview.Name.Length > 0 ? overview.Name + " (" + fileName + ")" : fileName;
        return $"{name}, SoundFont {overview.Version}, read-only";
    }

    /// <summary>The line of counts (and a word when a list is cut).</summary>
    /// <param name="overview">The overview.</param>
    /// <returns>The text.</returns>
    public static string Counts(Sf2Overview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        string text = $"{DryRunPlan.Counted(overview.PresetCount, "preset")}, {DryRunPlan.Counted(overview.InstrumentCount, "instrument")}, "
            + DryRunPlan.Counted(overview.SampleCount, "sample") + ".";
        bool cut = overview.PresetCount > overview.Presets.Count || overview.SampleCount > overview.Samples.Count;
        return cut ? text + $" The lists show the first {Sf2Overview.MaxRows.ToString(CultureInfo.InvariantCulture)}." : text;
    }

    /// <summary>The voice a preset is auditioned with: this file (a project path), its bank and program; bank 128 is the drum kits.</summary>
    /// <param name="projectPath">The project path of the file.</param>
    /// <param name="preset">The preset.</param>
    /// <returns>The voice.</returns>
    public static GmVoice VoiceOf(string projectPath, Sf2PresetInfo preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return new GmVoice(projectPath, preset.Bank, preset.Program, preset.Bank == 128);
    }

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

    private static ListView Table<T>(string name, IReadOnlyList<T> rows, IReadOnlyList<(string Header, string Property, double Width)> columns)
    {
        ListView list = new() { ItemsSource = rows };
        System.Windows.Automation.AutomationProperties.SetName(list, name);
        GridView view = new();
        foreach ((string header, string property, double width) in columns)
        {
            view.Columns.Add(new GridViewColumn { Header = header, DisplayMemberBinding = new Binding(property), Width = width });
        }

        list.View = view;
        return list;
    }

    // renders one note of the chosen preset off the UI thread (the cache keeps it) and plays it
    private async Task PlaySelectedAsync()
    {
        if (presets.SelectedItem is not Sf2PresetInfo preset)
        {
            status.Text = "Choose a preset first.";
            return;
        }

        status.Text = "Rendering " + preset.Name + "…";
        byte[]? wav = await sounds.RenderAsync(VoiceOf(projectPath, preset), PreviewPitch);
        if (wav is null)
        {
            status.Text = preset.Name + " gives no sound here.";
            return;
        }

        status.Text = "Playing " + preset.Name + ".";
        NotePreview.Shared.PlaySound(wav, PreviewPitch, 100);
    }
}
