using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Plugins;
using Ample.Plugins.Analysis;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Server;

/// <summary>An open document: the text the editor works on (not yet saved) and its version.</summary>
public sealed class DocSession
{
    internal DocSession(string path, string text)
    {
        Path = path;
        Text = text;
        Saved = text;
    }

    /// <summary>Gets the project-relative path.</summary>
    public string Path { get; }

    /// <summary>Gets or sets the working text.</summary>
    public string Text { get; internal set; }

    /// <summary>Gets the text last written to disk.</summary>
    public string Saved { get; internal set; }

    /// <summary>Gets the version, increased by every change.</summary>
    public int Version { get; internal set; } = 1;
}

internal sealed class ModuleDocState(DocSession document, string source)
{
    internal DocSession Document { get; } = document;
    internal string Source { get; set; } = source;
}

/// <summary>An act waiting for its typed acceptance (the second step of the two-step contract).</summary>
internal sealed record PendingAct(string Title, string Acceptance, DateTimeOffset Expires, Func<string, string, Task> Run);

/// <summary>Everything the server holds for the one open project: the writer lock, journal, takebank, history, control, engine and document sessions.</summary>
public sealed partial class ProjectSession : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, DocSession> docs = new(StringComparer.Ordinal);
    private WorkingTexts? texts;

    /// <summary>The songs whose last build was a preview build (it used unsaved text, or left out blocks with errors): its takes cannot be frozen, locked or promoted until a clean build.</summary>
    internal ConcurrentDictionary<string, bool> PreviewBuilds { get; } = new(StringComparer.Ordinal);

    /// <summary>The master take of the last whole build of each song in this session, with the hash of the text it was built from.</summary>
    internal ConcurrentDictionary<string, (string Take, string TextHash)> MasterTakes { get; } = new(StringComparer.Ordinal);

    private MasterAnalyses? analyses;

    /// <summary>The analysis jobs of this project (at most one runs).</summary>
    internal MasterAnalyses Analyses => LazyInitializer.EnsureInitialized(ref analyses, () => new MasterAnalyses(this));

    /// <summary>Lets one check of the Doctor run at a time.</summary>
    internal SemaphoreSlim DoctorGate { get; } = new(1, 1);

    /// <summary>Gets or sets how long one check of the Doctor may take, with the parse of the song.</summary>
    internal TimeSpan DoctorLimit { get; set; } = DoctorApi.TimeLimit;

    /// <summary>The sound packs of this computer: what a song misses, and fetching one.</summary>
    internal PacksApi Packs { get; } = new();

    /// <summary>Gets or sets what fetches a pack of the catalog, or null.</summary>
    internal PackInstaller? PackInstaller { get; set; }

    /// <summary>Gets or sets how the Doctor parses a song (a test holds it).</summary>
    internal Func<DocSession, AmpleDocument> DoctorParse { get => doctorParse ?? Parse; set => doctorParse = value; }

    private Func<DocSession, AmpleDocument>? doctorParse;

    /// <summary>The host that starts plugins for this project.</summary>
    internal PluginHost Plugins => pluginHost;

    /// <summary>The working copies of the text files that are not songs (components, lyrics, sequences, text).</summary>
    internal WorkingTexts Texts => texts ??= new WorkingTexts(this);

    private readonly ConcurrentDictionary<string, ModuleDocState> moduleDocs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingAct> acts = new();
    private readonly PhysicalFileSystem fs = new();
    private readonly SystemClock clock = new();
    private readonly OpenProject project;
    private readonly PluginHost pluginHost;
    private IReadOnlyList<IBlockRenderer>? pluginRenderers;
    private Func<CommandContext, CancellationToken, ValueTask>? backupHook;

    private ProjectSession(OpenProject project, Journal journal, CommandContext context, CommandBus bus, Takebank bank, SpecData spec, HistoryService history, BuildEngine engine, ControlService control, string ampleRoot, EventBus events, Ample.Storage.Library.Library library, ISecretProvider? secrets)
    {
        pluginHost = new PluginHost(secrets);
        pluginHost.OnWarmEvent = LogGpu;
        this.project = project;
        Library = library;
        Journal = journal;
        Context = context;
        Bus = bus;
        Bank = bank;
        Spec = spec;
        History = history;
        Engine = engine;
        Control = control;
        AmpleRoot = ampleRoot;
        Events = events;
    }

    internal Ample.Storage.Library.Library Library { get; }

    internal AutoCheckpoint? AutoCheckpoint { get; set; }

    private AiService? ai;

    /// <summary>The AI assistant of this project (Codex proposes, AMPLE validates, the user decides).</summary>
    internal AiService Ai => ai ??= new AiService(this);

    /// <summary>The open songs with changes that are not saved.</summary>
    internal IReadOnlyList<DocSession> DirtySongs() => docs.Values.Where(d => d.Text != d.Saved).ToList();

    /// <summary>When the project opted in, a backup is made before every dangerous act and a failing backup stops the act. The note that says so is a file of the project,
    /// so its folder counts only when the person chose it; else the act stops and says which folder was asked for.</summary>
    internal void InstallBackupHook()
    {
        Ample.Storage.Backup.BackupStatus? status = Ample.Storage.Backup.BackupPolicy.Read(Root, clock);
        if (status is not { Auto: true })
        {
            return;
        }

        string root = Root;
        backupHook = (c, ct) =>
        {
            if (c.ProjectRoot != root)
            {
                return ValueTask.CompletedTask;
            }

            Ample.Storage.Backup.BackupStatus? note = Ample.Storage.Backup.BackupPolicy.Read(root, clock);   // as it is now: the person may have changed it since the project opened
            if (note is not { Auto: true }) return ValueTask.CompletedTask;
            string target = Ample.Storage.Backup.BackupPolicy.Chosen(Library.Home, note.Target) ?? throw new AmpleException(
                "AMP5305",
                $"The project asks for a backup in '{note.Target}' before this act, and that folder was not chosen on this computer, so the act did not run. "
                    + "Choose the backup folder in Project > Backups and export, or switch the automatic backup off there.");
            try
            {
                Ample.Storage.Backup.BackupReport r = new Ample.Storage.Backup.BackupStore(target, clock).Create(root, Manifest.Id, Manifest.Name, true, ct);
                Ample.Storage.Backup.BackupPolicy.Remember(root, target, r.Id, clock.UtcNow);
                return ValueTask.CompletedTask;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
            {
                throw new AmpleException("AMP5305", "The backup before the act failed, so the act did not run: " + ex.Message);
            }
        };
        Ample.Storage.BlackBox.DangerousAct.BeforeExecute = backupHook;
    }

    internal Journal Journal { get; }

    private readonly Lock cutOffGate = new();
    private readonly HashSet<long> cutOffSeen = [];
    private Task<IReadOnlyList<CutOffChange>> cutOff = Task.FromResult<IReadOnlyList<CutOffChange>>([]);

    /// <summary>
    /// The merges and promotes that an earlier run of the program stopped in the middle of. AMPLE Redux is read once for it, from the open on and only up to the record
    /// that was the newest then, so a change that this run begins is never among them.
    /// </summary>
    internal async Task<IReadOnlyList<CutOffChange>> CutOffAsync()
    {
        IReadOnlyList<CutOffChange> read = await cutOff.ConfigureAwait(false);
        lock (cutOffGate) return [.. read.Where(c => !cutOffSeen.Contains(c.Seq))];
    }

    /// <summary>The person has seen one, here or in another window or program: it is not said again.</summary>
    internal void CutOffSeen(long seq)
    {
        lock (cutOffGate) cutOffSeen.Add(seq);
    }

    private async Task<IReadOnlyList<CutOffChange>> ReadCutOffAsync(long through)
    {
        await Task.Yield();   // the open does not wait for AMPLE Redux; what is read ends at the record that was the newest at the open
        return await HistoryCutOff.ReadOrNoneAsync(
            Journal,
            through,
            History.HasCheckpointOf,
            ex => Console.Error.WriteLine($"[AMPLE] what was cut off could not be read from AMPLE Redux: {ex.Message}"),
            () => History.TryHoldStill()).ConfigureAwait(false);
    }

    internal CommandContext Context { get; }

    internal CommandBus Bus { get; }

    internal Takebank Bank { get; }

    internal SpecData Spec { get; }

    internal HistoryService History { get; }

    internal BuildEngine Engine { get; }

    internal ControlService Control { get; }

    internal EventBus Events { get; }

    internal string AmpleRoot { get; }

    internal string Root => project.Root;

    internal ProjectManifest Manifest => project.Manifest;

    /// <summary>Gets the name of this opening of the project: the working copies live as long as it does. The page keeps it with its own copy of a song, so it knows later whether the
    /// server can have lost that text (another opening) or went on from it (a revert, an undo that was on its way).</summary>
    internal string Opening { get; } = Guid.NewGuid().ToString("N");

    internal PhysicalFileSystem Fs => fs;

    internal SystemClock Clock => clock;

    internal static async Task<ProjectSession> OpenAsync(ServerOptions options, EventBus events, CancellationToken cancellationToken)
    {
        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        OpenProject project = await ProjectStore.OpenAsync(fs, clock, options.ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        try
        {
            SpecData spec = SpecRoot.At(options.AmpleRoot).LoadSpecData();
            Journal journal = await Journal.OpenAsync(fs, clock, project.Root, project.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
            CommandContext context = new(fs, project.Root, clock);
            CommandBus bus = new(journal, context, "ui");
            Takebank bank = Takebank.Open(fs, clock, project.Root);
            HistoryService history = await HistoryService.OpenAsync(fs, clock, project.Root, bank, bus, cancellationToken).ConfigureAwait(false);
            BuildEngine engine = new(bank, spec, project.Manifest.Id, project.Root, options.AmpleRoot) { ShowProjectPaths = options.ShowProjectPaths };
            ControlService control = new(clock, project.Root, bank, engine, bus, project.Manifest.MasterSeed);
            ProjectSession session = new(project, journal, context, bus, bank, spec, history, engine, control, options.AmpleRoot, events, Ample.Storage.Library.Library.Open(options.LibraryHome ?? Ample.Storage.Library.Library.DefaultHome(), clock), VaultSecretProvider.FromEnvironment(options.LibraryHome ?? Ample.Storage.Library.Library.DefaultHome()));
            session.InstallBackupHook();
            session.cutOff = session.ReadCutOffAsync(journal.LastSequence);   // the newest record is taken here, before anything of this run can begin
            session.AutoCheckpoint = new AutoCheckpoint(session);
            session.ExperimentalAllowed = options.ExperimentalAllowed;
            return session;
        }
        catch
        {
            project.Dispose();
            throw;
        }
    }

    internal async Task<DocSession> DocAsync(string relative, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(relative);
        if (ProjectPath.IsPrivate(relative))
        {
            // GET /api/doc?path=.ample/... opened any text of the private folder as a song (security finding 122)
            throw new AmpleException("AMP5202", "A file in the private folder of the project (.ample) cannot be opened as a song.");
        }

        string full = ProjectPath.Resolve(Fs, Root, relative);
        if (docs.TryGetValue(relative, out DocSession? existing))
        {
            return existing;
        }

        if (!File.Exists(full))
        {
            throw new AmpleException("AMP5243", $"There is no file '{relative}' in the project.");
        }

        return docs.GetOrAdd(relative, new DocSession(relative, await File.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>The clock (the instant currentTime() read) of the last build of each song, so its dynamic values can be baked afterwards.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> LastBuildAt { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads a text file of the project (a bake stage keeps its notes in one), or null when it is not there. A file a song names is read as the build reads
    /// it (<see cref="Ample.Audio.Engine.EngineFiles.Resolve"/>): never from the private folder, however it is written (security finding 144).
    /// </summary>
    internal string? ReadProjectText(string relative)
    {
        try
        {
            string full = Ample.Audio.Engine.EngineFiles.Resolve(Root, relative);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    /// <summary>Gets or sets the session layer of the observation options of this project session (the toggles of the editor): in memory only, never written to a file.</summary>
    internal IReadOnlyDictionary<string, string> ObservationSession { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>A module service of this project that carries the session layer.</summary>
    internal Ample.Engine.Modules.ModuleService Modules() => Modules(Root);

    /// <summary>Gets or sets whether the experimental list of the project settings counts (a hosted server ignores it unless it was started with --allow-experimental).</summary>
    internal bool ExperimentalAllowed { get; set; } = true;

    internal WebVersion? WebVersion { get; set; }

    internal PendingPasteFiles PasteFiles { get; } = new();

    /// <summary>A module service of this project over another folder (a stage of the assistant) that carries the session layer too.</summary>
    /// <param name="root">The folder.</param>
    /// <param name="overlay">Files that are read instead of those of the folder (a proposal), or null.</param>
    /// <param name="behind">The project itself when the folder holds only the files of a proposal, so that the check of a tracker finds the others.</param>
    /// <returns>The service.</returns>
    internal Ample.Engine.Modules.ModuleService Modules(string root, IReadOnlyDictionary<string, string?>? overlay = null, string? behind = null) =>
        Ample.Engine.Modules.ModuleService.ForProject(
            root, () => Library, Manifest.Id.ToString("D"), LiveSettings(), ExperimentalAllowed, ObservationSession, overlay, behind);

    private readonly Lock liveGate = new();

    private Ample.Engine.Modules.LiveProjectSettings? live;

    /// <summary>
    /// The settings of project.json as the file is now (<see cref="Ample.Engine.Modules.LiveProjectSettings"/>), for the project layers of every parse. Every parse
    /// of this project is given these settings explicitly: nothing of them is kept in shared state.
    /// </summary>
    internal ProjectSettings LiveSettings()
    {
        lock (liveGate) live ??= new Ample.Engine.Modules.LiveProjectSettings(Root, () => Manifest.Settings);
        return live.Read() ?? Manifest.Settings;
    }

    internal AmpleDocument Parse(DocSession session) => Parse(session, CancellationToken.None);

    /// <summary>The options that work out the notes of a pipeline of this project (a song edit that writes them out).</summary>
    /// <returns>New options.</returns>
    internal ParseOptions NoteOptions()
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return modules.NoteOptions();
    }

    /// <summary>The same for a request: the check of the files ends when the page does not wait for the answer any more.</summary>
    internal AmpleDocument Parse(DocSession session, CancellationToken token)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        string text = session.Text;
        ParseOptions options = modules.EditorOptions(text, Spec);
        options.Cancel = token;
        return Parser.Parse(text, Spec, options);
    }

    /// <summary>Parses a text of a song that is not (yet) the text of a document, for an edit: with the layers, the files and the components of the project, without the
    /// check of the files a block names (an edit may name a file that is written with it).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The song.</returns>
    internal AmpleDocument ParseWritten(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return Parser.Parse(text, Spec, modules.WrittenOptions(text, Spec));
    }

    /// <summary>Parses the text of a song as it was in a saved state: the files it reads (lyrics, sequences) and the component files it imports
    /// come from that state, not from the project as it is now (issue 150).</summary>
    internal AmpleDocument ParseSnapshot(DocSession session, IReadOnlyDictionary<string, string> files)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return Parser.Parse(session.Text, Spec, modules.SnapshotOptions(session.Text, Spec, files));
    }

    internal async Task<ModuleDocState> ModuleDocAsync(string relative, CancellationToken cancellationToken)
    {
        relative = relative.Replace('\\', '/');
        if (!relative.StartsWith("modules/", StringComparison.Ordinal) || !relative.EndsWith(Ample.Engine.Modules.ModuleService.Extension, StringComparison.Ordinal) || relative.Split('/').Any(p => p is "" or "." or ".."))
            throw new AmpleException("AMP5320", "Module editing is limited to project modules/*.module files.");
        if (moduleDocs.TryGetValue(relative, out ModuleDocState? cached)) return cached;
        string full = ProjectPath.Resolve(Fs, Root, relative);
        if (!File.Exists(full)) throw new AmpleException("AMP5320", "The project module is missing.");
        string source = await File.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false);
        ModuleDefinition definition = ModuleDefinition.Parse(source);
        if (definition.Problems.Count > 0) throw new AmpleException("AMP5326", "The project module source is malformed.");
        ModuleDocState created = new(new DocSession(relative, definition.Body), source);
        return moduleDocs.GetOrAdd(relative, created);
    }

    internal static void UpdateModuleDoc(ModuleDocState state, string body)
    {
        // The body is the file with its declaration lines (module, param, input, output) blanked, so line numbers stay: the new source is the new body with
        // those declaration lines put back on their own line numbers. (Joining a prefix and the rest with an extra blank line moved the blocks down by one
        // line at every update, and the next update then cut the first block header off.)
        string[] original = state.Source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string[] blanked = ModuleDefinition.Parse(state.Source).Body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<string> merged = [.. body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        for (int i = 0; i < original.Length && i < blanked.Length; i++)
        {
            if (blanked[i].Trim().Length > 0 || original[i].Trim().Length == 0)
            {
                continue;
            }

            while (merged.Count <= i)
            {
                merged.Add(string.Empty);
            }

            merged[i] = original[i];
        }

        state.Source = string.Join('\n', merged);
        state.Document.Text = body;
        state.Document.Version++;
    }

    internal AmpleDocument ParseModule(DocSession session)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return Parser.Parse(session.Text, Spec, modules.ModuleBodyOptions());
    }

    internal IReadOnlyDictionary<string, string> ModuleSources()
    {
        Dictionary<string, string> sources = new(StringComparer.Ordinal);
        foreach ((string path, ModuleDocState state) in moduleDocs)
        {
            lock (state) sources[path] = state.Source;
        }
        return sources;
    }

    /// <summary>Parses a song for building: module instances are expanded into their blocks.</summary>
    internal AmpleDocument ParseExpanded(DocSession session) => ParseExpanded(session, CancellationToken.None);

    /// <summary>The same for a request that may end before its answer.</summary>
    internal AmpleDocument ParseExpanded(DocSession session, CancellationToken token) => Modules().ParseExpanded(session.Text, Spec, token);

    internal void ForgetDocs()
    {
        docs.Clear();
        texts?.ForgetClean();   // a working copy that was never changed is read from the files again: after a switch they are the other line's
    }

    /// <summary>What comparing an open song with its file on disk found: same, reloaded (the working copy had no changes, so it took the file), merged (both changed, in different places: the working copy now has both), conflict (both changed the same place: the person chooses), gone (the file is deleted).</summary>
    internal sealed record DiskSync(string State, string? DiskText);

    /// <summary>Brings the working copy in line with a change of the file on disk, so a later save cannot silently overwrite it. Only a real conflict is left for the person.</summary>
    internal async Task<DiskSync> SyncDiskAsync(DocSession d, CancellationToken cancellationToken)
    {
        string full = ProjectPath.Resolve(Fs, Root, d.Path);
        if (!File.Exists(full))
        {
            return new DiskSync("gone", null);
        }

        string disk = await File.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false);
        lock (d)
        {
            if (disk == d.Saved)
            {
                return new DiskSync("same", disk);
            }

            if (d.Text == d.Saved)
            {
                d.Text = disk;
                d.Saved = disk;
                d.Version++;
                return new DiskSync("reloaded", disk);
            }

            string? merged = AiDiff.Merge(d.Saved, d.Text, disk, out _);
            if (merged is null)
            {
                return new DiskSync("conflict", disk);
            }

            d.Saved = disk;
            d.Text = merged;
            d.Version++;
            return new DiskSync("merged", disk);
        }
    }

    /// <summary>A seam for tests (null in production): runs after the file on disk was read and before the lock of the document is taken (#2727). A test acts on its own document only.</summary>
    internal static Action<DocSession>? AfterDiskReadForResolve { get; set; }

    /// <summary>
    /// The person's answer to a conflict: the file on disk is now the base (as long as it is still the one they saw), the working copy is their composed text,
    /// ready to save. <paramref name="baseVersion"/> is the version the answer was made for (the request's baseVersion): checked again under the lock.
    /// </summary>
    internal async Task ResolveDiskAsync(DocSession d, string text, string diskSha, int baseVersion, CancellationToken cancellationToken)
    {
        string full = ProjectPath.Resolve(Fs, Root, d.Path);
        string disk = File.Exists(full) ? await File.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false) : string.Empty;
        if (!string.Equals(DiskSha(disk), diskSha, StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5307", "The file on disk changed again while you were choosing; look at the differences again.");
        }

        AfterDiskReadForResolve?.Invoke(d);
        lock (d)
        {
            if (d.Version != baseVersion)   // another write came in since the version the answer was made for: its text is gone (#2727)
            {
                throw new AmpleException("AMP5280", $"The document changed (it is at version {d.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}); reload it and try again.");
            }

            d.Saved = disk;
            d.Text = text;
            d.Version++;
        }
    }

    internal static string DiskSha(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>Whether a song or module of the project has changes that are not saved (an open working copy that differs from the file).</summary>
    /// <summary>The unsaved text of an open song, or null when it is not open or has no unsaved changes.</summary>
    internal string? DirtyDocText(string relative) => docs.TryGetValue(relative, out DocSession? d) && d.Text != d.Saved ? d.Text : null;

    internal bool IsDocDirty(string relative) => (docs.TryGetValue(relative, out DocSession? d) && d.Text != d.Saved) || (moduleDocs.TryGetValue(relative, out ModuleDocState? m) && m.Document.Text != m.Document.Saved);

    /// <summary>All songs and modules of the project that have unsaved changes in an open working copy.</summary>
    internal IReadOnlyList<string> DirtyDocs() => [.. docs.Where(x => x.Value.Text != x.Value.Saved).Select(x => x.Key).Concat(moduleDocs.Where(x => x.Value.Document.Text != x.Value.Document.Saved).Select(x => x.Key)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Drops the open working copy of a file that was changed on disk by a refactor, so the next open reads the new text.</summary>
    internal void ForgetDoc(string relative)
    {
        docs.TryRemove(relative, out _);
        moduleDocs.TryRemove(relative, out _);
        texts?.Forget(relative);   // the working copy of a component, lyric or sequence file is the old text now (issue 199)
    }

    internal async Task<IReadOnlyList<IBlockRenderer>> RenderersAsync(CancellationToken cancellationToken)
    {
        // A settings file that changed on disk (by hand or by the CLI) is picked up without restarting the server.
        string settingsPath = Path.Combine(Root, ".ample", "plugin-settings.json");
        string projectPath = Path.Combine(Root, ".ample", "project.json");
        DateTime stamp = new[] { File.Exists(settingsPath) ? File.GetLastWriteTimeUtc(settingsPath) : DateTime.MinValue, File.GetLastWriteTimeUtc(projectPath) }.Max();
        if (pluginRenderers is not null && stamp == settingsStamp)
        {
            return pluginRenderers;
        }

        (IReadOnlyList<DiscoveredPlugin> plugins, _) = PluginHost.Discover([Path.Combine(AmpleRoot, "plugins"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ample", "plugins")]);
        try
        {
            string jobsFolder = Path.Combine(Root, ".ample", "tmp", "jobs");
            IReadOnlyList<IBlockRenderer> local = await PluginRenderer.CreateAsync(pluginHost, plugins.Where(p => p.Manifest.Id is not ("flaky" or "echo")), jobsFolder,
                cancellationToken: cancellationToken, settingsFor: PluginSettingsJson, projectRoot: Root).ConfigureAwait(false);
            FaerRoutes routes = ProjectFile.Load(projectPath).Settings.Faer;
            pluginRenderers = FaerRouting.Apply(local, routes, jobsFolder);
            settingsStamp = stamp;
            return pluginRenderers;
        }
        catch (AmpleException)
        {
            if (ProjectFile.Load(projectPath).Settings.Faer != FaerRoutes.Default) throw;
            settingsStamp = stamp;
            return pluginRenderers = [];
        }
    }

    internal Task<AnalysisPluginResult> AnalyzeTranscriptionAsync(DiscoveredPlugin plugin, AnalysisJob job, bool allowGpu, CancellationToken cancellationToken) =>
        AudioTranscriptionJob.RunLocalAsync(pluginHost, plugin, job, allowGpu, cancellationToken);   // R5: the rule of the GPU and the network lives in one place

    internal const string PluginSettingsFile = ".ample/plugin-settings.json";

    /// <summary>Appends what the host does with kept-warm GPU plugins to <c>.ample/logs/gpu.log</c>: time, plugin and a reason. Nothing about other programs.</summary>
    private void LogGpu(string message)
    {
        try
        {
            string at = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            PrivateFile.AppendText(Root, Path.Combine(Root, ".ample", "logs", "gpu.log"), at + " " + message + "\n");
        }
        catch (Exception ex) when (ex is IOException or AmpleException)
        {
            // The log is best effort.
        }
    }

    /// <summary>The GPU memory totals and the plugin processes that are kept warm, for the studio.</summary>
    internal object GpuStatus()
    {
        Ample.Plugins.GpuTotals? totals = pluginHost.DeviceTotals();
        return new
        {
            device = totals is null ? null : new { freeMb = totals.FreeMb, totalMb = totals.TotalMb, usedMb = totals.UsedMb, source = totals.Source },
            kept = pluginHost.WarmPlugins().Select(w => new { plugin = w.PluginId, idleSeconds = (int)w.IdleSeconds }).ToArray(),
        };
    }

    /// <summary>Stops all kept-warm plugin processes now and returns how many there were.</summary>
    internal int ReleaseGpu() => pluginHost.ReleaseWarm("released by the owner");

    /// <summary>The stored settings of a plugin as JSON (an empty object when there are none).</summary>
    internal IReadOnlyList<MachineRequest> PendingPluginApprovals() =>
        MachineSettings.Pending(Root, PluginHost.Discover(Ample.Plugins.Analysis.AudioTranscriptionJob.InstalledPluginFolders(AmpleRoot)).Plugins, PluginSettingsJson);

    internal string PluginSettingsJson(string pluginId)
    {
        string file = Path.Combine(Root, ".ample", "plugin-settings.json");
        try
        {
            if (File.Exists(file))
            {
                using JsonDocument d = StrictJson.ParseDocument(File.ReadAllText(file));
                if (d.RootElement.TryGetProperty(pluginId, out JsonElement v))
                {
                    return v.GetRawText();
                }
            }
        }
        catch (JsonException)
        {
            // Damaged file: no settings.
        }

        return "{}";
    }

    private DateTime settingsStamp = DateTime.MinValue;

    internal void ForgetRenderers() => pluginRenderers = null;

    private readonly List<RunningServer> children = [];

    /// <summary>Opens another project in a server of its own (another port, another token) and gives its launch address.</summary>
    internal async Task<string> OpenChildAsync(string folder, CancellationToken cancellationToken)
    {
        RunningServer child = await AmpleServer.StartAsync(new ServerOptions(folder, AmpleRoot, 0, null, false, Library.Home), cancellationToken).ConfigureAwait(false);
        lock (children)
        {
            children.Add(child);
        }

        return child.LaunchUrl;
    }

    internal ControlService NewControl(AmpleDocument doc, IReadOnlyList<IBlockRenderer> renderers) =>
        new(clock, Root, Bank, Engine, Bus, (ulong)(doc.Project?.MasterSeed ?? 0), renderers);

    internal string AddAct(string title, string acceptance, Func<string, string, Task> run)
    {
        foreach (string old in acts.Where(a => a.Value.Expires < clock.UtcNow).Select(a => a.Key).ToList())
        {
            acts.TryRemove(old, out _);
        }

        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        acts[token] = new PendingAct(title, acceptance, clock.UtcNow.AddMinutes(10), run);
        return token;
    }

    internal async Task ConfirmActAsync(string token, string typed, string reason)
    {
        if (!acts.TryGetValue(token, out PendingAct? act) || act.Expires < clock.UtcNow)
        {
            throw new AmpleException("AMP5281", "There is no open dry run with that token (it was used or has expired). Run the dry run again.");
        }

        if (!string.Equals(typed, act.Acceptance, StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5232", $"To accept, type exactly: {act.Acceptance}");
        }

        await act.Run(typed, reason).ConfigureAwait(false);
        acts.TryRemove(token, out _);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Packs.Dispose();   // a download that still runs stops
        if (analyses is not null) await analyses.DisposeAsync().ConfigureAwait(false);   // first: it reads the takebank and may hold a plugin
        await DoctorGate.WaitAsync(DoctorApi.TimeLimit).ConfigureAwait(false);   // a check whose page went away may still read; the gate stays shut after this
        foreach (RunningServer child in children)
        {
            await child.DisposeAsync().ConfigureAwait(false);
        }

        if (backupHook is not null && ReferenceEquals(Ample.Storage.BlackBox.DangerousAct.BeforeExecute, backupHook))
        {
            Ample.Storage.BlackBox.DangerousAct.BeforeExecute = null;
        }

        AutoCheckpoint?.Dispose();
        if (ai is not null)
        {
            await ai.DisposeAsync().ConfigureAwait(false);
        }

        Ample.Plugins.Package.TxFlac.EndProject(project.Root);   // a listening test ends with its project
        Ample.Engine.Engine.BuildEngine.DropProjectInputs(project.Root);   // the build input cache keeps nothing of a closed project (it is shared by the whole process)
        pluginHost.Dispose();
        Library.Dispose();
        Journal.Dispose();
        project.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    internal static JsonElement Body(JsonElement? element) => element ?? JsonDocument.Parse("{}").RootElement;

    private IReadOnlyList<Ample.Language.SettingHint>? settingHints;

    /// <summary>Gets what the plugins accept in a song's <c>settings</c> line, for the editor's completion (read once per session: the plugins do not change while the server runs).</summary>
    public IReadOnlyList<Ample.Language.SettingHint> SettingHints()
    {
        if (settingHints is not null)
        {
            return settingHints;
        }

        (IReadOnlyList<DiscoveredPlugin> plugins, _) = PluginHost.Discover([Path.Combine(AmpleRoot, "plugins"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ample", "plugins")]);
        return settingHints = PluginHost.SettingHints(plugins);
    }
}
