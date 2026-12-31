using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>
/// The Studio's own settings (kept per user, outside any project): for now the recent projects. A missing file gives the defaults, what
/// does not read falls back to its default and the old file is kept beside it, and a save writes a temporary file first, so a crash never leaves half a file.
/// </summary>
public sealed partial class StudioSettings
{
    /// <summary>The most recent projects that are kept.</summary>
    public const int MaxRecent = 10;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    /// <summary>Gets or sets the recent project folders, newest first (full paths).</summary>
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>Gets or sets the size and visibility of the tool areas and the place of the window.</summary>
    public PanelLayout Layout { get; set; } = new();

    /// <summary>Gets or sets the editor settings.</summary>
    public EditorSettings Editor { get; set; } = new();

    /// <summary>Gets or sets the mouse and keyboard control settings.</summary>
    public ControlSettings Controls { get; set; } = new();

    /// <summary>Gets or sets the choices for the piano rolls.</summary>
    public RollSettings Roll { get; set; } = new();

    /// <summary>Gets or sets the appearance settings.</summary>
    public AppearanceSettings Appearance { get; set; } = new();

    /// <summary>Gets or sets the playback settings.</summary>
    public PlaybackSettings Playback { get; set; } = new();

    /// <summary>Gets or sets the folder the last new project was made in (M1).</summary>
    public string LastProjectParent { get; set; } = string.Empty;

    /// <summary>Gets or sets what the last audio exports used (H5).</summary>
    public ExportSettings Export { get; set; } = new();

    /// <summary>Gets or sets the Fuse settings.</summary>
    public FuseSettings Fuse { get; set; } = new();

    /// <summary>Gets or sets how much AMPLE Redux keeps.</summary>
    public ReduxSettings Redux { get; set; } = new();

    /// <summary>Gets or sets the settings of the assistant.</summary>
    public AssistantSettings Assistant { get; set; } = new();

    /// <summary>Gets or sets where the person left the llamas (S2): "song path|block" to x and y.</summary>
    public Dictionary<string, double[]> LlamaPlaces { get; set; } = [];

    /// <summary>Gets or sets whether the llamas stand instead of sit (S2).</summary>
    public bool LlamaStanding { get; set; }

    /// <summary>Gets or sets the favourite effects of the list behind the + of the mixer; null before the first star.</summary>
    public List<string>? FavouriteEffects { get; set; }

    /// <summary>Gets or sets the sounds a person kept of a plain synth ("Save as…"): the name and the values.</summary>
    public Dictionary<string, Dictionary<string, string>> SynthSounds { get; set; } = [];

    /// <summary>The most llama places that are kept.</summary>
    public const int MaxLlamaPlaces = 200;

    /// <summary>Gets or sets MIDI in (K2): on, and the channel.</summary>
    public MidiSettings Midi { get; set; } = new();

    /// <summary>Gets or sets the keys and habits of the tracker editor.</summary>
    public Tracker.TrackerEditorSettings Tracker { get; set; } = new();
    /// <summary>Gets or sets what the person did with the tips on gestures (Q3).</summary>
    public TipSettings Tips { get; set; } = new();

    /// <summary>Gets or sets the person's own shortcut keys.</summary>
    public ShortcutSettings Shortcuts { get; set; } = new();

    /// <summary>Gets or sets the settings of the open files (reopen on start, preview tab) and the tabs that were open last.</summary>
    public DocumentSettings Documents { get; set; } = new();

    /// <summary>Gets or sets the settings of the Visualiser (trails).</summary>
    public VisualiserSettings Visualiser { get; set; } = new();

    /// <summary>Gets or sets how the History tab was left (graph or list, recent or all, the width of the details).</summary>
    public HistoryViewSettings HistoryView { get; set; } = new();

    /// <summary>Gets or sets the projects that never show the hint about source control again.</summary>
    public SourceControlHintSettings SourceControlHint { get; set; } = new();

    /// <summary>Gets or sets the workflow of the person (AMPLE or Nectar) and what they changed in it.</summary>
    public WorkflowSettings WorkflowChoice { get; set; } = new();

    /// <summary>Gets or sets how the user folder is shown in paths.</summary>
    public UserFolderSettings UserFolder { get; set; } = new();

    /// <summary>Gets or sets the splash and the dates of the recent projects.</summary>
    public Startup.StartSettings Start { get; set; } = new();

    /// <summary>Gets whether there was no settings file: a first start (a file that could not be read does not count as one).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FirstStart { get; private set; }

    /// <summary>Gets the default place of the file: %LOCALAPPDATA%\ample\serendipity\settings.json (<see cref="StudioFolder"/>).</summary>
    public static string DefaultPath => Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS") is { Length: > 0 } custom   // a test hook: the UI tests use a file of their own
        ? Path.GetFullPath(custom)
        : Path.Combine(StudioFolder.Default, "settings.json");

    /// <summary>Writes the settings through a temporary file.</summary>
    /// <param name="path">The settings file.</param>
    /// <returns>True when it was saved; false when the folder or file could not be written, or holds settings that were not read (the settings then stay in memory).</returns>
    public bool Save(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (keepFile) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            return Write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Puts a project folder first in the recent list (a folder that is there already moves up), and keeps at most <see cref="MaxRecent"/>.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="now">When it was opened; now when left out.</param>
    public void AddRecent(string folder, DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        RecentProjects.RemoveAll(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, full);
        if (RecentProjects.Count > MaxRecent) RecentProjects.RemoveRange(MaxRecent, RecentProjects.Count - MaxRecent);
        Start.Opened[full] = (now ?? DateTime.UtcNow).ToUniversalTime();
        Start.Normalize(RecentProjects);
    }

    /// <summary>Takes a project off the recent list. When it was the project of the last time, the next start does not look for it.</summary>
    /// <param name="folder">The project folder.</param>
    public void RemoveRecent(string folder)
    {
        RecentProjects.RemoveAll(r => string.Equals(r, folder, StringComparison.OrdinalIgnoreCase));
        Start.Normalize(RecentProjects);
        if (!string.Equals(Documents.LastProject, folder, StringComparison.OrdinalIgnoreCase)) return;
        Documents.LastProject = string.Empty;
        Documents.LastTabs = [];
    }

    /// <summary>Gets the recent projects whose folder still exists.</summary>
    /// <returns>The folders, newest first.</returns>
    public IReadOnlyList<string> ExistingRecent() => [.. RecentProjects.Where(Directory.Exists)];

    // text from a file is not trusted: only rooted paths stay, without duplicates, and not more than the limit
    private void Clean()
    {
        Visualiser ??= new VisualiserSettings();
        Visualiser.Clean();
        List<string> clean = [];
        foreach (string entry in RecentProjects ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry) || entry.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(entry)) continue;
            string full = Path.GetFullPath(entry).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!clean.Contains(full, StringComparer.OrdinalIgnoreCase)) clean.Add(full);
            if (clean.Count >= MaxRecent) break;
        }

        RecentProjects = clean;
        UserFolder ??= new UserFolderSettings();
        UserFolder.Normalize();
        Start ??= new Startup.StartSettings();
        Start.Normalize(clean);
        Editor ??= new EditorSettings();
        Editor.Normalize();
        Playback ??= new PlaybackSettings();
        Playback.Normalize();
        Appearance ??= new AppearanceSettings();
        if (Appearance.OldTheme == StudioTheme.Dark) Appearance.Theme = StudioTheme.Dark;
        Appearance.OldTheme = null;
        Appearance.Theme = StudioTheme.Known(Appearance.Theme);
        Controls ??= new ControlSettings();
        Controls.Normalize();
        Roll ??= new RollSettings();
        Roll.Normalize();
        Fuse ??= new FuseSettings();
        Fuse.Normalize();
        Redux ??= new ReduxSettings();
        Redux.Normalize();
        Assistant ??= new AssistantSettings();
        LlamaPlaces = (LlamaPlaces ?? []).Where(p => p.Value is { Length: 2 } xy && xy.All(v => double.IsFinite(v) && Math.Abs(v) < 20000)).Take(MaxLlamaPlaces).ToDictionary(p => p.Key, p => p.Value);
        Assistant.Normalize();
        Shortcuts ??= new ShortcutSettings();
        Shortcuts.Normalize();
        Documents ??= new DocumentSettings();
        Documents.Normalize();
        Midi ??= new MidiSettings();
        Midi.Normalize();
        Tracker ??= new Tracker.TrackerEditorSettings();
        Tracker.Normalize();
        Tips ??= new TipSettings();
        Tips.Normalize();
        HistoryView ??= new HistoryViewSettings();
        HistoryView.Normalize();
        SourceControlHint ??= new SourceControlHintSettings();
        SourceControlHint.Normalize();
        WorkflowChoice ??= new WorkflowSettings();
        WorkflowChoice.Normalize();
        WorkflowRules.Reconcile(this);   // after the shortcuts and the controls: what they hold is what the person has
        Layout ??= new PanelLayout();
        Layout.Normalize(-1_000_000, -1_000_000, 2_000_000, 2_000_000);   // sizes are held in limits here; the window place is checked against the real screens when it is applied
    }
}
