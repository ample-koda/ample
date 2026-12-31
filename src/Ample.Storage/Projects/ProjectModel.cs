using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Audio.Random;
using Ample.Core.Abstractions;

namespace Ample.Storage.Projects;

/// <summary>Settings of the black box journal.</summary>
/// <param name="BudgetBytes">Total size budget (default 10 GiB).</param>
/// <param name="FullDetailDays">Days kept in full detail (default 90).</param>
/// <param name="ThinnedDays">Days kept thinned after that (default 365).</param>
public sealed record BlackBoxSettings(long BudgetBytes, int FullDetailDays, int ThinnedDays);

/// <summary>Cleanup policies.</summary>
/// <param name="ArchivedLeafDays">Age in days for archived lines, or null for not set. It is only stored and read back: nothing removes archived lines by itself yet (clean-up is on request).</param>
public sealed record CleanupSettings(int? ArchivedLeafDays);

/// <summary>A project-wide Project panel column and its pixel width.</summary>
public sealed record ProjectPanelColumn(string Id, int Width);

/// <summary>Shared Project panel layout stored in the project manifest.</summary>
public sealed record ProjectPanelSettings(string View, int TileSize, string SortColumn, bool SortDescending, IReadOnlyList<ProjectPanelColumn> Columns)
{
    /// <summary>The initial layout used by projects that predate this setting.</summary>
    public static ProjectPanelSettings Default { get; } = new("tiles", 2, "name", false, [new("name", 260), new("kind", 90), new("size", 100), new("modified", 180)]);
}

/// <summary>Safe saves: a checkpoint around every save, and an autosave of unsaved changes every <paramref name="Minutes"/> minutes.</summary>
/// <param name="Enabled">Whether the setting is on.</param>
/// <param name="Minutes">The autosave interval; one of <see cref="Steps"/>.</param>
public sealed record AutoCheckpointSettings(bool Enabled, int Minutes)
{
    /// <summary>The choices of the interval slider, in minutes.</summary>
    public static IReadOnlyList<int> Steps { get; } = [1, 2, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 240];

    /// <summary>Gets the default: off, every 10 minutes when turned on.</summary>
    public static AutoCheckpointSettings Default { get; } = new(false, 10);
}

/// <summary>
/// The AI assistant of a project: which Codex identity it uses and how careful Codex is while it works. Secrets are never stored here, and neither is a yes of the person (the accepted risks, the
/// unsafe mode, the web without asking): a project can come from anywhere, so the server keeps those in this user's own folder and a value in the file is not read (finding 231).
/// </summary>
/// <param name="Assistant"><c>none</c>, <c>codex-server</c> (the Codex account of the user the server runs as) or <c>codex-device</c> (a Codex identity of this project, linked with the device flow).</param>
/// <param name="Mode"><c>manual</c> or <c>auto</c>: Codex action approval while it prepares a proposal.</param>
/// <param name="LinkedAccount">A label of the linked Codex account (not a secret), for the device identity.</param>
/// <param name="LinkedAt">When the device identity was linked.</param>
public sealed record AiAssistantSettings(string Assistant, string Mode, string? LinkedAccount, DateTimeOffset? LinkedAt)
{
    /// <summary>Whether AI proposal builds may reuse exact-plan audio from the active project's takebank through a read-only cache view.</summary>
    public bool ExposeTakebankCache { get; init; } = true;

    /// <summary>Gets the assistants a project can choose.</summary>
    public static IReadOnlyList<string> Assistants { get; } = ["none", "codex-server", "codex-device"];

    /// <summary>Gets the execution modes a person can choose; <c>unsafe</c> is never kept in the project.</summary>
    public static IReadOnlyList<string> Modes { get; } = ["manual", "auto", "unsafe"];

    /// <summary>Gets the default: no assistant, and automatic mode once one is chosen.</summary>
    public static AiAssistantSettings Default { get; } = new("none", "auto", null, null);

    /// <summary>The mode a project file may hold: anything but manual is auto, the unsafe mode too.</summary>
    /// <param name="mode">The word.</param>
    /// <returns>manual or auto.</returns>
    public static string StoredMode(string? mode) => mode == "manual" ? "manual" : "auto";
}

/// <summary>Koda, the helper of the project: the language they speak ("en" or "nl"). In Dutch Koda gives the English term of AMPLE next to the Dutch one, to learn the terms.</summary>
/// <param name="Language">en or nl.</param>
/// <param name="Model">The model Koda uses by default (empty: the model of the assistant).</param>
/// <param name="Effort">The thinking level Koda uses by default (empty: the setting of the assistant).</param>
public sealed record KodaSettings(string Language, string Model = "", string Effort = "")
{
    /// <summary>Gets the default: English.</summary>
    public static KodaSettings Default { get; } = new("en");

    /// <summary>Gets whether a language is one Koda speaks.</summary>
    public static bool IsKnown(string? language) => language is "en" or "nl";
}

/// <summary>Independent execution routes for expensive audio capabilities.</summary>
/// <param name="Song">Song generation route.</param>
/// <param name="Voice">Voice generation route.</param>
/// <param name="Separation">Stem separation route.</param>
public sealed record FaerRoutes(string Song, string Voice, string Separation)
{
    /// <summary>Routes every capability to the local machine.</summary>
    public static FaerRoutes Default { get; } = new("local", "local", "local");

    /// <summary>Gets the default ACE model for <c>ace-music</c> blocks (a family keyword or a .gguf file name), or empty: the song's own settings and the plugin default decide.</summary>
    public string SongModel { get; init; } = string.Empty;

    /// <summary>Gets the default ACE model for <c>ai-voice</c> blocks, or empty.</summary>
    public string VoiceModel { get; init; } = string.Empty;
}

/// <summary>The first-time setup wizard of a project (plan/first-run-wizard.md). The wizard shows while <see cref="DoneVersion"/> is lower than <see cref="WizardVersion"/>,
/// so a later AMPLE can raise the version and every project shows the wizard again (with only the pages that are new since the version it has done).</summary>
/// <param name="Origin"><c>new</c> for a project made by AMPLE since the wizard exists, <c>existing</c> for a project that was there before (and for a file without the field).</param>
/// <param name="DoneVersion">The number of the last wizard that was walked through; 0 is never.</param>
/// <param name="DoneAt">When it was walked through (UTC), or null.</param>
public sealed record FirstRunSettings(string Origin, int DoneVersion, DateTimeOffset? DoneAt)
{
    /// <summary>The number of the wizard that is current in this program.</summary>
    public const int WizardVersion = 1;

    /// <summary>A project that was there before the wizard, or whose file has no such field: the wizard has not been done.</summary>
    public static FirstRunSettings Default { get; } = new("existing", 0, null);

    /// <summary>A project that is made now: its wizard is still to be done and ends with the demo song.</summary>
    public static FirstRunSettings NewProject { get; } = new("new", 0, null);

    /// <summary>Gets whether the wizard still has to be walked through.</summary>
    public bool Pending => DoneVersion < WizardVersion;

    /// <summary>Gets whether a text is an origin of a project.</summary>
    public static bool IsKnownOrigin(string? origin) => origin is "new" or "existing";

    /// <summary>Gets this state after the wizard was walked through at a moment.</summary>
    public FirstRunSettings Completed(DateTimeOffset now) => this with { DoneVersion = WizardVersion, DoneAt = now };
}

/// <summary>Project settings stored in <c>project.json</c>.</summary>
/// <param name="BlackBox">Black box journal settings.</param>
/// <param name="Cleanup">Cleanup policies.</param>
/// <param name="Mounts">Ids of linked folders (filled by the library, chunk 85).</param>
/// <param name="DefaultEngine">Default engine or plugin id, or null.</param>
/// <param name="ProjectPanel">Shared Project panel layout.</param>
/// <param name="AutoCheckpoint">Checkpoints around every save and the autosave.</param>
/// <param name="Ai">The AI assistant of the project.</param>
public sealed record ProjectSettings(BlackBoxSettings BlackBox, CleanupSettings Cleanup, IReadOnlyList<string> Mounts, string? DefaultEngine, ProjectPanelSettings ProjectPanel, AutoCheckpointSettings AutoCheckpoint, AiAssistantSettings Ai)
{
    /// <summary>Independent execution routes for expensive audio capabilities.</summary>
    public FaerRoutes Faer { get; init; } = FaerRoutes.Default;
    /// <summary>Gets how many blocks a build of this project may render at the same time, or null for what the server allows (one per core). A project can only ask for fewer than the server allows, never more.</summary>
    public int? BuildParallelism { get; init; }
    /// <summary>What the project says about capabilities (clock, os-random, environment ... to on or off; environment.allow to a list of names): the layer between the server and the song. A project can only narrow what the server allows, a song only what the project allows.</summary>
    public IReadOnlyDictionary<string, string> Capabilities { get; init; } = new Dictionary<string, string>();
    /// <summary>The maximums of the voice engine for this project (oscillators, unison, filters ..., plan instrument-depth D3): a project may raise or lower each,
    /// never above the hard ceiling of the machine.</summary>
    public IReadOnlyDictionary<string, string> Limits { get; init; } = new Dictionary<string, string>();
    /// <summary>How the project shows the parameters of a block type: the key is <c>blockType/parameter</c>, the value the words of its display line.</summary>
    public IReadOnlyDictionary<string, string> ParameterUi { get; init; } = new Dictionary<string, string>();
    /// <summary>The features that are implemented but not shipped that this project switches on (<c>"experimental": ["sections"]</c>).
    /// The environment variable AMPLE_EXPERIMENTAL adds to it; unknown names give a warning.</summary>
    public IReadOnlyList<string> Experimental { get; init; } = [];
    /// <summary>Whether the songs of this project are checked strictly (<c>"strict": true</c>): every warning counts as an error.
    /// A song's <c>strict on</c> or <c>strict off</c> goes before it.</summary>
    public bool Strict { get; init; }
    /// <summary>Gets the look of the editors' buttons: <c>default</c> (hardware keys) or <c>metal</c> (brushed metal); written only when it is not the default.</summary>
    public string Look { get; init; } = ProjectLooks.Default;
    /// <summary>Gets the workflow the project prefers in the interface (<see cref="ProjectWorkflows.All"/>), or null when it prefers none; written only when there is one. It says how the
    /// Studio is laid out for who opens the project, and is no part of a song, of a build or of the identity of a take.</summary>
    public string? Workflow { get; init; }
    /// <summary>Gets whether live plugins play in Safe mode (<c>"safePluginMode": true</c>): a fixed, longer buffer (blocks of 512, 8192 frames ahead) instead of the short adaptive one;
    /// written only when on, so a project without the key is unchanged on disk and reads as off.</summary>
    public bool SafePluginMode { get; init; }
    /// <summary>Gets how the keys play a plugin of the song (<see cref="ProjectPluginKeys"/>): written only when it is not the default. It is about live playing only and is in no
    /// plan, build or export.</summary>
    public string PluginKeys { get; init; } = ProjectPluginKeys.Shared;
    /// <summary>Gets how the Playlist and the mixer show a song with many lines (<see cref="ProjectManyLines"/>): written only when it is not the default. It is a matter of the view and is in no
    /// plan, build or export.</summary>
    public string ManyLines { get; init; } = ProjectManyLines.Auto;
    /// <summary>Gets from how many lines on <see cref="ProjectManyLines.Auto"/> folds them; written only when it is not the default.</summary>
    public int ManyLinesFrom { get; init; } = ProjectManyLines.DefaultFrom;
    /// <summary>Gets how the blocks on the board show their waveform (<see cref="ProjectBlockWaves"/>): written only when it is not the default. It is a matter of the view and is
    /// in no plan, build or export.</summary>
    public string BlockWaves { get; init; } = ProjectBlockWaves.Head;
    /// <summary>Gets what live play does when a part of the sound is not ready in time (<see cref="ProjectLiveNotReady"/>): written only when it is not the default. It is about
    /// live play only and is in no plan, build or export.</summary>
    public string LiveNotReady { get; init; } = ProjectLiveNotReady.Dry;
    /// <summary>The project defaults of the logging and assertion options (logging.level, diagnostics.assertions ...): the layer between the server and the song (plan/diagnostics). The song, an instance and the session win over it; a value that is not valid is reported where it is used and not applied.</summary>
    public IReadOnlyDictionary<string, string> Observation { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the project's defaults of live play (<c>mode</c>, <c>lead</c>, <c>tail</c>, <c>keep</c>); a song's own <c>settings { pulse.* }</c> goes before them.</summary>
    public IReadOnlyDictionary<string, string> Pulse { get; init; } = new Dictionary<string, string>();
    /// <summary>Gets the keys of <c>settings</c> that this AMPLE does not know, by name, as their JSON: written back as they were, so a newer AMPLE or a hand edit keeps them (forward compatibility).</summary>
    public IReadOnlyDictionary<string, string> Unknown { get; init; } = new Dictionary<string, string>();
    /// <summary>The helper Koda: its language.</summary>
    public KodaSettings Koda { get; init; } = KodaSettings.Default;
    /// <summary>The first-time setup wizard of the project: where the project came from and which wizard version was walked through. A project file without it has never done the wizard.</summary>
    public FirstRunSettings FirstRun { get; init; } = FirstRunSettings.Default;
    /// <summary>Gets the default settings (10 GiB budget, 90 days full detail, a year thinned, no automatic cleanup).</summary>
    public static ProjectSettings Default { get; } = new(new BlackBoxSettings(10L * 1024 * 1024 * 1024, 90, 365), new CleanupSettings(null), [], null, ProjectPanelSettings.Default, AutoCheckpointSettings.Default, AiAssistantSettings.Default);
}

/// <summary>How the Playlist and the mixer show a song with many lines (<c>settings.manyLines</c> and <c>settings.manyLinesFrom</c>).</summary>
public static class ProjectManyLines
{
    /// <summary>From <see cref="ProjectSettings.ManyLinesFrom"/> lines on the groups are closed, and the lines without a group stand in blocks.</summary>
    public const string Auto = "auto";

    /// <summary>Every line is in view.</summary>
    public const string Open = "open";

    /// <summary>Only the lines that sound at the playhead are in view.</summary>
    public const string Sounding = "sounding";

    /// <summary>The number of lines from which <see cref="Auto"/> folds them, when the project says nothing.</summary>
    public const int DefaultFrom = 17;

    /// <summary>The least and the most of that number.</summary>
    public const int LeastFrom = 2, MostFrom = 512;

    /// <summary>Gets the values, the default first.</summary>
    public static IReadOnlyList<string> All { get; } = [Auto, Open, Sounding];

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Auto"/>.</returns>
    public static string Known(string? value) => value is not null && All.Contains(value) ? value : Auto;

    /// <summary>Holds a number from a file to one that can be used.</summary>
    /// <param name="value">The number, or null when the file has none.</param>
    /// <returns>The number, or <see cref="DefaultFrom"/>.</returns>
    public static int KnownFrom(int? value) => value is >= LeastFrom and <= MostFrom ? value.Value : DefaultFrom;
}

/// <summary>What live play does when a part of the sound is not ready in time (<c>settings.liveNotReady</c>). A build, an export and a take are always exact.</summary>
public static class ProjectLiveNotReady
{
    /// <summary>Live goes on without the part. What a project without the field has.</summary>
    public const string Dry = Ample.Audio.Streaming.LiveNotReady.Dry;

    /// <summary>Live goes on with what is ready, which can differ from the build for a moment.</summary>
    public const string Inexact = Ample.Audio.Streaming.LiveNotReady.Inexact;

    /// <summary>Live waits for it: the sound is exact and can stop for a moment.</summary>
    public const string Wait = Ample.Audio.Streaming.LiveNotReady.Wait;

    /// <summary>The name of the setting, for a label.</summary>
    public const string Label = "Live, not ready in time";

    /// <summary>What the setting is about, for its help.</summary>
    public const string Help = "What Live does when a part of the sound is not ready in time. A build and an export are always exact. An effect reads it when it is made.";

    /// <summary>Gets the values, the default first.</summary>
    public static IReadOnlyList<string> All => Ample.Audio.Streaming.LiveNotReady.All;   // one list of the three words, where the effects read them

    /// <summary>Gets the values with their label and their help, the default first: one text for the Studio and the web page.</summary>
    public static IReadOnlyList<(string Value, string Label, string Help)> Choices { get; } =
    [
        (Dry, "Go on without it", "The sound goes on without the part that is late. An equalizer in linear phase keeps its last filter, and is plain after a jump until one is ready."),
        (Inexact, "Go on, not exact", "The sound goes on with what is ready. It can differ from the build for a moment."),
        (Wait, "Wait (exact)", "The sound can stop for a moment."),
    ];

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Dry"/>.</returns>
    public static string Known(string? value) => value is not null && All.Contains(value) ? value : Dry;
}

/// <summary>How the blocks on the board show their waveform (<c>settings.blockWaves</c>).</summary>
public static class ProjectBlockWaves
{
    /// <summary>Behind the name of the block.</summary>
    public const string Head = "head";

    /// <summary>Bars over the whole block.</summary>
    public const string Bars = "bars";

    /// <summary>A filled wave over the whole block.</summary>
    public const string Hills = "hills";

    /// <summary>Rows of small lights over the whole block.</summary>
    public const string Leds = "leds";

    /// <summary>In a row of its own under the ports, beside the play button.</summary>
    public const string Row = "row";

    /// <summary>Gets the values, the default first.</summary>
    public static IReadOnlyList<string> All { get; } = [Head, Bars, Hills, Leds, Row];

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Head"/>.</returns>
    public static string Known(string? value) => value is not null && All.Contains(value) ? value : Head;
}

/// <summary>How the keys play a plugin of the song (<c>settings.pluginKeys</c>).</summary>
public static class ProjectPluginKeys
{
    /// <summary>One plugin plays the song and the keys.</summary>
    public const string Shared = "shared";

    /// <summary>The keys play a copy of their own.</summary>
    public const string Own = "own";

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Shared"/>.</returns>
    public static string Known(string? value) => value == Own ? Own : Shared;
}

/// <summary>The workflows a project can prefer (<c>settings.workflow</c>); the same names as in web/lib/workflow.mjs and in the Studio.</summary>
public static class ProjectWorkflows
{
    /// <summary>Gets every workflow.</summary>
    public static IReadOnlyList<string> All { get; } = ["ample", "nectar"];

    /// <summary>Gives a workflow that is known, else null: a word of a newer AMPLE counts as no preference.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The workflow, or null.</returns>
    public static string? Known(string? text) => text is not null && All.Contains(text, StringComparer.Ordinal) ? text : null;
}

/// <summary>The looks of the editors' buttons a project can choose (<c>settings.look</c>).</summary>
public static class ProjectLooks
{
    /// <summary>The default: hardware keys.</summary>
    public const string Default = "default";

    /// <summary>Brushed metal.</summary>
    public const string Metal = "metal";

    /// <summary>Gets every look, the default first.</summary>
    public static IReadOnlyList<string> All { get; } = [Default, Metal];
}

/// <summary>The content of <c>.ample/project.json</c>.</summary>
/// <param name="Id">Stable project id; survives moves and renames.</param>
/// <param name="Name">Project name.</param>
/// <param name="Created">When the project was created (UTC).</param>
/// <param name="FormatVersion">Project format version.</param>
/// <param name="MasterSeed">The master seed.</param>
/// <param name="Settings">Settings.</param>
public sealed record ProjectManifest(Guid Id, string Name, DateTimeOffset Created, int FormatVersion, ulong MasterSeed, ProjectSettings Settings)
{
    /// <summary>Gets the top-level keys of the file that this AMPLE does not know, by name, as their JSON: written back as they were.</summary>
    public IReadOnlyDictionary<string, string> Unknown { get; init; } = new Dictionary<string, string>();
}

/// <summary>Names of the folders and files of a project.</summary>
public static class ProjectLayout
{
    /// <summary>The current project format version.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>The mandatory folder that makes a folder a project.</summary>
    public const string AmpleFolder = ".ample";

    /// <summary>The project file inside <see cref="AmpleFolder"/>.</summary>
    public const string ProjectFile = "project.json";

    /// <summary>The project folder at or above a folder: the first one with <c>.ample/project.json</c>, or null. A <c>.ample</c> folder alone (a cache) is no project (#3154).</summary>
    public static string? ProjectAbove(string folder)
    {
        for (string? up = folder; up is not null; up = Path.GetDirectoryName(up))
        {
            if (File.Exists(Path.Combine(up, AmpleFolder, ProjectFile))) return up;
        }

        return null;
    }

    /// <summary>The file inside <see cref="AmpleFolder"/> that says whether source control is on in Serendipity; it goes along with the folder.</summary>
    public const string SourceControlFile = "source-control.json";

    /// <summary>The folders every project has inside <see cref="AmpleFolder"/>.</summary>
    public static IReadOnlyList<string> RequiredFolders { get; } = ["takes", "data", "blackbox", "locks", "tmp", "backups"];

    /// <summary>Entries inside <see cref="AmpleFolder"/> that AMPLE itself creates (others are reported as unknown by the doctor).</summary>
    public static IReadOnlyList<string> KnownEntries { get; } =
    [
        ProjectFile, SourceControlFile, "history.db", "history.db-wal", "history.db-shm", .. RequiredFolders,
        "ai", "analysis", "credits", "credits.json", "encryption.json", "finals.json", "history-archive", "imports", "logs", "peaks", "played-takes.json",
        "plugin-repro", "plugin-rules.json", "plugin-settings.json", "plugin-sounds", "plugin-toolprints",
        "previews", "pulse-float", "pulse-state", "quality", "quality.json", "signatures.jsonl", "storage.json", "transcriptions",
        "ui-state.json", "vault",
    ];
}

/// <summary>Reads and writes <c>project.json</c> in a canonical form (fixed property order, indented, LF).</summary>
public static class ProjectFile
{
    // the keys this AMPLE reads; any other key of the file or of settings is kept as it is (see Unknown)
    private static readonly HashSet<string> KnownTop = new(StringComparer.Ordinal) { "formatVersion", "id", "name", "created", "masterSeed", "settings" };
    private static readonly HashSet<string> KnownSettings = new(StringComparer.Ordinal)
    {
        "blackBox", "cleanup", "mounts", "defaultEngine", "projectPanel", "autoCheckpoint", "ai", "faer", "capabilities", "limits", "experimental",
        "strict", "observation", "build", "koda", "firstRun", "pulse", "look", "parameterUi", "safePluginMode", "pluginKeys", "workflow", "manyLines", "manyLinesFrom", "blockWaves",
        "liveNotReady",
    };

    /// <summary>Whether a name is a key of <c>settings</c> that this AMPLE reads (the CLI refuses any other with --set).</summary>
    public static bool IsKnownSetting(string name) => KnownSettings.Contains(name);

    private static Dictionary<string, string> UnknownOf(JsonElement element, HashSet<string> known) =>
        element.ValueKind != JsonValueKind.Object ? [] : element.EnumerateObject().Where(p => !known.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);

    private static void WriteUnknown(Utf8JsonWriter w, IReadOnlyDictionary<string, string> unknown)
    {
        foreach ((string key, string json) in unknown.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.WritePropertyName(key);
            w.WriteRawValue(json);
        }
    }

    // settings.observation: an object of option and text (a number or a bool is kept as written)
    private static Dictionary<string, string> ObservationOf(JsonElement settings) => TextsOf(settings, "observation");

    private static Dictionary<string, string> TextsOf(JsonElement settings, string name) =>
        settings.TryGetProperty(name, out JsonElement o) && o.ValueKind == JsonValueKind.Object
            ? o.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText(), StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Writes the manifest.</summary>
    public static string Serialize(ProjectManifest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            w.WriteStartObject();
            w.WriteNumber("formatVersion", m.FormatVersion);
            w.WriteString("id", m.Id.ToString("D"));
            w.WriteString("name", m.Name);
            w.WriteString("created", m.Created.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            w.WriteString("masterSeed", m.MasterSeed.ToString(CultureInfo.InvariantCulture));
            w.WriteStartObject("settings");
            w.WriteStartObject("blackBox");
            w.WriteNumber("budgetBytes", m.Settings.BlackBox.BudgetBytes);
            w.WriteNumber("fullDetailDays", m.Settings.BlackBox.FullDetailDays);
            w.WriteNumber("thinnedDays", m.Settings.BlackBox.ThinnedDays);
            w.WriteEndObject();
            w.WriteStartObject("cleanup");
            if (m.Settings.Cleanup.ArchivedLeafDays is int days)
            {
                w.WriteNumber("archivedLeafDays", days);
            }
            else
            {
                w.WriteNull("archivedLeafDays");
            }

            w.WriteEndObject();
            w.WriteStartArray("mounts");
            foreach (string mount in m.Settings.Mounts)
            {
                w.WriteStringValue(mount);
            }

            w.WriteEndArray();
            if (m.Settings.DefaultEngine is string engine)
            {
                w.WriteString("defaultEngine", engine);
            }
            else
            {
                w.WriteNull("defaultEngine");
            }

            w.WriteStartObject("projectPanel");
            w.WriteString("view", m.Settings.ProjectPanel.View);
            w.WriteNumber("tileSize", m.Settings.ProjectPanel.TileSize);
            w.WriteString("sortColumn", m.Settings.ProjectPanel.SortColumn);
            w.WriteBoolean("sortDescending", m.Settings.ProjectPanel.SortDescending);
            w.WriteStartArray("columns");
            foreach (ProjectPanelColumn column in m.Settings.ProjectPanel.Columns)
            {
                w.WriteStartObject(); w.WriteString("id", column.Id); w.WriteNumber("width", column.Width); w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject("autoCheckpoint");
            w.WriteBoolean("enabled", m.Settings.AutoCheckpoint.Enabled);
            w.WriteNumber("minutes", m.Settings.AutoCheckpoint.Minutes);
            w.WriteEndObject();

            w.WriteStartObject("ai");
            w.WriteString("assistant", m.Settings.Ai.Assistant);
            w.WriteString("mode", AiAssistantSettings.StoredMode(m.Settings.Ai.Mode));
            if (m.Settings.Ai.LinkedAccount is string account)
            {
                w.WriteString("linkedAccount", account);
            }

            WriteOptional(w, "linkedAt", m.Settings.Ai.LinkedAt);
            if (!m.Settings.Ai.ExposeTakebankCache) w.WriteBoolean("exposeTakebankCache", false);
            w.WriteEndObject();

            w.WriteStartObject("faer");
            w.WriteString("song", m.Settings.Faer.Song);
            w.WriteString("voice", m.Settings.Faer.Voice);
            w.WriteString("separation", m.Settings.Faer.Separation);
            if (m.Settings.Faer.SongModel.Length > 0) w.WriteString("songModel", m.Settings.Faer.SongModel);
            if (m.Settings.Faer.VoiceModel.Length > 0) w.WriteString("voiceModel", m.Settings.Faer.VoiceModel);
            w.WriteEndObject();

            if (m.Settings.Capabilities.Count > 0)
            {
                w.WriteStartObject("capabilities");
                foreach ((string key, string value) in m.Settings.Capabilities.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteString(key, value);
                w.WriteEndObject();
            }

            if (m.Settings.Strict) w.WriteBoolean("strict", true);
            if (m.Settings.Look != ProjectLooks.Default) w.WriteString("look", m.Settings.Look);
            if (m.Settings.SafePluginMode) w.WriteBoolean("safePluginMode", true);
            if (m.Settings.PluginKeys != ProjectPluginKeys.Shared) w.WriteString("pluginKeys", m.Settings.PluginKeys);
            if (m.Settings.Workflow is { } workflow) w.WriteString("workflow", workflow);
            if (m.Settings.ManyLines != ProjectManyLines.Auto) w.WriteString("manyLines", m.Settings.ManyLines);
            if (m.Settings.ManyLinesFrom != ProjectManyLines.DefaultFrom) w.WriteNumber("manyLinesFrom", m.Settings.ManyLinesFrom);
            if (m.Settings.BlockWaves != ProjectBlockWaves.Head) w.WriteString("blockWaves", m.Settings.BlockWaves);
            if (m.Settings.LiveNotReady != ProjectLiveNotReady.Dry) w.WriteString("liveNotReady", m.Settings.LiveNotReady);

            if (m.Settings.Experimental.Count > 0)
            {
                w.WriteStartArray("experimental");
                foreach (string name in m.Settings.Experimental) w.WriteStringValue(name);
                w.WriteEndArray();
            }

            if (m.Settings.Limits.Count > 0)
            {
                w.WriteStartObject("limits");
                foreach ((string key, string value) in m.Settings.Limits.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteString(key, value);
                w.WriteEndObject();
            }

            if (m.Settings.ParameterUi.Count > 0)
            {
                w.WriteStartObject("parameterUi");
                foreach ((string key, string value) in m.Settings.ParameterUi.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteString(key, value);
                w.WriteEndObject();
            }

            if (m.Settings.Pulse.Count > 0)
            {
                w.WriteStartObject("pulse");
                foreach ((string key, string value) in m.Settings.Pulse.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteString(key, value);
                w.WriteEndObject();
            }

            if (m.Settings.Observation.Count > 0)
            {
                w.WriteStartObject("observation");
                foreach ((string key, string value) in m.Settings.Observation.OrderBy(p => p.Key, StringComparer.Ordinal)) w.WriteString(key, value);
                w.WriteEndObject();
            }

            if (m.Settings.BuildParallelism is int parallelism)
            {
                w.WriteStartObject("build");
                w.WriteNumber("parallelism", parallelism);
                w.WriteEndObject();
            }

            if (m.Settings.Koda != KodaSettings.Default)
            {
                w.WriteStartObject("koda");
                w.WriteString("language", m.Settings.Koda.Language);
                if (m.Settings.Koda.Model.Length > 0) w.WriteString("model", m.Settings.Koda.Model);
                if (m.Settings.Koda.Effort.Length > 0) w.WriteString("effort", m.Settings.Koda.Effort);
                w.WriteEndObject();
            }

            if (m.Settings.FirstRun != FirstRunSettings.Default)
            {
                w.WriteStartObject("firstRun");
                w.WriteString("origin", m.Settings.FirstRun.Origin);
                w.WriteNumber("doneVersion", m.Settings.FirstRun.DoneVersion);
                if (m.Settings.FirstRun.DoneAt is DateTimeOffset doneAt) w.WriteString("doneAt", doneAt.ToString("O", CultureInfo.InvariantCulture));
                w.WriteEndObject();
            }

            WriteUnknown(w, m.Settings.Unknown);
            w.WriteEndObject();
            WriteUnknown(w, m.Unknown);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteOptional(Utf8JsonWriter w, string name, DateTimeOffset? value)
    {
        if (value is DateTimeOffset at)
        {
            w.WriteString(name, at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }
    }

    private static DateTimeOffset? ReadOptional(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? DateTimeOffset.Parse(v.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : null;

    /// <summary>Reads the format version without reading anything else (0 when missing).</summary>
    public static int ReadFormatVersion(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("formatVersion", out JsonElement v) && v.TryGetInt32(out int n) ? n : 0;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)   // no JSON, or no object with a number in it
        {
            throw new AmpleException("AMP5205", "project.json is not valid JSON: " + ex.Message);
        }
    }

    /// <summary>Reads the manifest of a project from its file. A person or another program can save the file at any moment, so nobody is kept from it (<see cref="AtomicFile.ReadShared"/>);
    /// a file that is half written is no valid JSON, and is read again a few times within 30 ms: the rules of the project may not be missed for the moment of a save.</summary>
    /// <param name="path">The full path of <c>project.json</c>.</param>
    /// <param name="pause">Waits this many milliseconds between two tries (a test passes its own).</param>
    /// <returns>The manifest.</returns>
    /// <exception cref="AmpleException">As <see cref="Parse"/>.</exception>
    public static ProjectManifest Load(string path, Action<int>? pause = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return Parse(AtomicFile.ReadShared(path));
            }
            catch (AmpleException ex) when (attempt < LoadTries && ex.DiagnosticCode == "AMP5205")
            {
                (pause ?? Thread.Sleep)(attempt * attempt * 2);
            }
        }
    }

    private const int LoadTries = 4;   // waits 2, 8 and 18 ms

    /// <summary>The same, without waiting on the thread.</summary>
    /// <param name="path">The full path of <c>project.json</c>.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The manifest.</returns>
    public static async Task<ProjectManifest> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return Parse(await AtomicFile.ReadSharedAsync(path, cancellationToken).ConfigureAwait(false));
            }
            catch (AmpleException ex) when (attempt < LoadTries && ex.DiagnosticCode == "AMP5205")
            {
                await Task.Delay(attempt * attempt * 2, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Reads a manifest of the current format.</summary>
    /// <exception cref="AmpleException">AMP5205 when invalid, AMP5206 when made by a newer AMPLE.</exception>
    public static ProjectManifest Parse(string json)
    {
        int version = ReadFormatVersion(json);
        if (version > ProjectLayout.CurrentFormatVersion)
        {
            throw new AmpleException("AMP5206", $"This project uses format version {version}, newer than this AMPLE understands ({ProjectLayout.CurrentFormatVersion}). Open it with a newer AMPLE.");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            JsonElement settings = root.GetProperty("settings");
            JsonElement bb = settings.GetProperty("blackBox");
            JsonElement cleanup = settings.GetProperty("cleanup");
            JsonElement leaf = cleanup.GetProperty("archivedLeafDays");
            JsonElement engine = settings.GetProperty("defaultEngine");
            ProjectPanelSettings projectPanel = settings.TryGetProperty("projectPanel", out JsonElement panel)
                ? new ProjectPanelSettings(panel.GetProperty("view").GetString()!, panel.GetProperty("tileSize").GetInt32(), panel.GetProperty("sortColumn").GetString()!, panel.GetProperty("sortDescending").GetBoolean(), [.. panel.GetProperty("columns").EnumerateArray().Select(column => new ProjectPanelColumn(column.GetProperty("id").GetString()!, column.GetProperty("width").GetInt32()))])
                : ProjectPanelSettings.Default;
            AutoCheckpointSettings autoCheckpoint = settings.TryGetProperty("autoCheckpoint", out JsonElement auto)
                ? new AutoCheckpointSettings(auto.GetProperty("enabled").GetBoolean(), auto.GetProperty("minutes").GetInt32())
                : AutoCheckpointSettings.Default;
            AiAssistantSettings ai = settings.TryGetProperty("ai", out JsonElement aiJson)
                ? new AiAssistantSettings(
                    aiJson.GetProperty("assistant").GetString()!,
                    AiAssistantSettings.StoredMode(aiJson.GetProperty("mode").GetString()),
                    aiJson.TryGetProperty("linkedAccount", out JsonElement account) ? account.GetString() : null,
                    ReadOptional(aiJson, "linkedAt"))
                {
                    ExposeTakebankCache = !aiJson.TryGetProperty("exposeTakebankCache", out JsonElement expose) || expose.GetBoolean(),
                }
                : AiAssistantSettings.Default;
            FaerRoutes faer = settings.TryGetProperty("faer", out JsonElement faerJson)
                ? new FaerRoutes(faerJson.GetProperty("song").GetString()!, faerJson.GetProperty("voice").GetString()!, faerJson.GetProperty("separation").GetString()!)
                {
                    SongModel = faerJson.TryGetProperty("songModel", out JsonElement songModel) ? songModel.GetString() ?? string.Empty : string.Empty,
                    VoiceModel = faerJson.TryGetProperty("voiceModel", out JsonElement voiceModel) ? voiceModel.GetString() ?? string.Empty : string.Empty,
                }
                : FaerRoutes.Default;
            KodaSettings koda = settings.TryGetProperty("koda", out JsonElement kodaJson) && kodaJson.TryGetProperty("language", out JsonElement kodaLanguage) && KodaSettings.IsKnown(kodaLanguage.GetString())
                ? new KodaSettings(kodaLanguage.GetString()!, kodaJson.TryGetProperty("model", out JsonElement kodaModel) && kodaModel.ValueKind == JsonValueKind.String ? kodaModel.GetString() ?? string.Empty : string.Empty, kodaJson.TryGetProperty("effort", out JsonElement kodaEffort) && kodaEffort.ValueKind == JsonValueKind.String ? kodaEffort.GetString() ?? string.Empty : string.Empty)
                : KodaSettings.Default;
            FirstRunSettings firstRun = settings.TryGetProperty("firstRun", out JsonElement firstRunJson) && firstRunJson.ValueKind == JsonValueKind.Object
                ? new FirstRunSettings(
                    firstRunJson.TryGetProperty("origin", out JsonElement originJson) && FirstRunSettings.IsKnownOrigin(originJson.GetString()) ? originJson.GetString()! : "existing",
                    firstRunJson.TryGetProperty("doneVersion", out JsonElement doneVersionJson) && doneVersionJson.ValueKind == JsonValueKind.Number && doneVersionJson.TryGetInt32(out int doneVersion) && doneVersion > 0 ? doneVersion : 0,
                    firstRunJson.TryGetProperty("doneAt", out JsonElement doneAtJson) && doneAtJson.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(doneAtJson.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset doneAt) ? doneAt : null)
                : FirstRunSettings.Default;
            int? buildParallelism = settings.TryGetProperty("build", out JsonElement buildJson)
                && buildJson.TryGetProperty("parallelism", out JsonElement parallelismJson)
                && parallelismJson.ValueKind == JsonValueKind.Number
                && parallelismJson.TryGetInt32(out int parallelism)
                && parallelism > 0
                ? parallelism
                : null;
            string name = root.GetProperty("name").GetString() ?? throw new FormatException("name");
            return new ProjectManifest(
                Guid.Parse(root.GetProperty("id").GetString()!),
                name,
                DateTimeOffset.Parse(root.GetProperty("created").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                version,
                ulong.Parse(root.GetProperty("masterSeed").GetString()!, CultureInfo.InvariantCulture),
                new ProjectSettings(
                    new BlackBoxSettings(bb.GetProperty("budgetBytes").GetInt64(), bb.GetProperty("fullDetailDays").GetInt32(), bb.GetProperty("thinnedDays").GetInt32()),
                    new CleanupSettings(leaf.ValueKind == JsonValueKind.Null ? null : leaf.GetInt32()),
                    [.. settings.GetProperty("mounts").EnumerateArray().Select(e => e.GetString()!)],
                    engine.ValueKind == JsonValueKind.Null ? null : engine.GetString(),
                    projectPanel,
                    autoCheckpoint,
                    ai)
                {
                    Faer = faer,
                    Koda = koda,
                    FirstRun = firstRun,
                    Observation = ObservationOf(settings),
                    Pulse = TextsOf(settings, "pulse"),
                    Capabilities = TextsOf(settings, "capabilities"),
                    Limits = TextsOf(settings, "limits"),
                    ParameterUi = TextsOf(settings, "parameterUi"),
                    Experimental = settings.TryGetProperty("experimental", out JsonElement experimental) && experimental.ValueKind == JsonValueKind.Array
                        ? [.. experimental.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
                        : [],
                    Strict = settings.TryGetProperty("strict", out JsonElement strictJson) && strictJson.ValueKind == JsonValueKind.True,
                    Look = settings.TryGetProperty("look", out JsonElement lookJson) && lookJson.ValueKind == JsonValueKind.String && ProjectLooks.All.Contains(lookJson.GetString()!)
                        ? lookJson.GetString()! : ProjectLooks.Default,
                    Workflow = settings.TryGetProperty("workflow", out JsonElement workflowJson) && workflowJson.ValueKind == JsonValueKind.String
                        ? ProjectWorkflows.Known(workflowJson.GetString()) : null,
                    SafePluginMode = settings.TryGetProperty("safePluginMode", out JsonElement safeJson) && safeJson.ValueKind == JsonValueKind.True,
                    PluginKeys = ProjectPluginKeys.Known(
                        settings.TryGetProperty("pluginKeys", out JsonElement keysJson) && keysJson.ValueKind == JsonValueKind.String ? keysJson.GetString() : null),
                    ManyLines = ProjectManyLines.Known(
                        settings.TryGetProperty("manyLines", out JsonElement manyJson) && manyJson.ValueKind == JsonValueKind.String ? manyJson.GetString() : null),
                    BlockWaves = ProjectBlockWaves.Known(
                        settings.TryGetProperty("blockWaves", out JsonElement wavesJson) && wavesJson.ValueKind == JsonValueKind.String ? wavesJson.GetString() : null),
                    LiveNotReady = ProjectLiveNotReady.Known(
                        settings.TryGetProperty("liveNotReady", out JsonElement lateJson) && lateJson.ValueKind == JsonValueKind.String ? lateJson.GetString() : null),
                    ManyLinesFrom = ProjectManyLines.KnownFrom(
                        settings.TryGetProperty("manyLinesFrom", out JsonElement fromJson) && fromJson.ValueKind == JsonValueKind.Number && fromJson.TryGetInt32(out int from) ? from : null),
                    Unknown = UnknownOf(settings, KnownSettings),
                    BuildParallelism = buildParallelism,
                })
            { Unknown = UnknownOf(root, KnownTop) };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException or OverflowException
            or ArgumentException)   // a key that is written twice, or an id, date or seed that is null
        {
            throw new AmpleException("AMP5205", "project.json is not valid: " + ex.Message);
        }
    }

    /// <summary>Creates the manifest of a new project with a master seed derived from the id when none is given.</summary>
    public static ProjectManifest CreateNew(Guid id, string name, DateTimeOffset created, ulong? masterSeed) =>
        new(id, name, created, ProjectLayout.CurrentFormatVersion, masterSeed ?? SeedDeriver.Derive(0, "project", id.ToString("D")) & 0xFFFFFFFFUL, ProjectSettings.Default with { FirstRun = FirstRunSettings.NewProject });
}
