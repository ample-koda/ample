using System.Collections.Concurrent;
using System.IO;
using System.Runtime.ExceptionServices;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>
/// One open project for the native Studio (no WPF types: plan/native-wpf-studio.md, section 4.1). It parses a song text for the problems list,
/// builds a song of the project with the engine in this process (no server) and hands back the master audio as a WAV file.
/// </summary>
public sealed partial class StudioSession : IDisposable, IFuseProject
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();
    private readonly BuildGate buildGate = new();   // what it guards: plan/pulse/architecture.md 13.5
    private readonly DeferredDisposal buildLifetime;

    private readonly SemaphoreSlim projectGate = new(1, 1);

    private StudioSession(string projectRoot, string firstSong, SpecData spec, IReadOnlyDictionary<string, string>? revision = null)
    {
        this.revision = revision;   // a session that reads an old state (StudioSession.Revision.cs)
        buildLifetime = new DeferredDisposal(new BuildEnd(this));
        Redux = new StudioRedux(revision is null ? new JournalReduxSink(projectRoot, LockProjectAsync) : new NoReduxSink());
        // a session of a revision never touches the drafts of the project: it looks in a folder that no project has
        Drafts = new RecoveryDrafts(RecoveryDrafts.FolderFor(Path.GetDirectoryName(StudioSettings.DefaultPath)!, revision is null ? projectRoot : projectRoot + "#revision"));
        ProjectRoot = projectRoot;
        FirstSong = firstSong;
        Spec = spec;
        if (revision is not null) return;   // an old state learns nothing about how the project plays
        // the levels the SoundFont twins learned stay with the project: the next start of the Studio does not run their dry passes again
        Playback.TwinMeasureFile kept = new(Path.Combine(projectRoot, ProjectLayout.AmpleFolder, Playback.TwinMeasureFile.Name));
        Measures.Persist(kept.Read, kept.Write);
    }

    /// <summary>Gets the project folder.</summary>
    public string ProjectRoot { get; }

    /// <summary>Gets or sets what asks Koda a question about a place (UI thread): the place, the question, and whether the answer is a change. Null without a window.</summary>
    public Action<KodaSubject, string, bool>? AskKoda { get; set; }

    /// <summary>Gets whether this folder was made a project when it was opened here.</summary>
    internal bool IsNew { get; private init; }

    /// <summary>Gets the first song of the project (the one that opens with it; a starter song in a new project).</summary>
    public string FirstSong { get; }

    /// <summary>Gets the language and template data.</summary>
    public SpecData Spec { get; }

    /// <summary>Gets no blocks: a local project is always there (W41, <see cref="IFuseProject.StaleBlocks"/>).</summary>
    IReadOnlySet<string> IFuseProject.StaleBlocks => NoBlocks;

    private static readonly HashSet<string> NoBlocks = [];

    /// <inheritdoc/>
    Task<(WaveSource? Sound, string Message)> IFuseProject.BuildBlockAsync(string songPath, string text, string block, string? port, CancellationToken cancellationToken, BuildRun? run) =>
        BuildBlockAsync(songPath, text, block, cancellationToken, run, port: port);

    /// <summary>The app folder (spec/, docs/, web/ ...): the folder next to this program, or the one chosen with --app. Nothing is searched for.</summary>
    public static string FindAmpleRoot() => SpecRoot.Find().Path;

    /// <summary>
    /// Opens a project folder (made when it is not a project yet, with a starter song) and its first song.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder with spec/.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <param name="template">What the first song of a new project starts from; only the Beat changes it, every other value gives the song it has always been.</param>
    public static async Task<StudioSession> OpenAsync(string projectRoot, string ampleRoot, CancellationToken cancellationToken = default, string? template = null)
    {
        projectRoot = Path.GetFullPath(projectRoot);
        Directory.CreateDirectory(projectRoot);
        Ample.Storage.Takes.StorageFolders.EnsureOwn(projectRoot);   // a project that exists is not opened through ProjectStore here (finding 185)
        bool isNew = !File.Exists(Path.Combine(projectRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        if (isNew)
        {
            using (await ProjectStore.CreateAsync(Fs, Clock, new GuidV7Generator(), projectRoot, Path.GetFileName(projectRoot), null, cancellationToken)) { }
        }

        string? song = Directory.EnumerateFiles(projectRoot, "*.amplet").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (song is null)
        {
            song = Path.Combine(projectRoot, "song.amplet");
            string starter = Path.Combine(ampleRoot, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet");
            string starterText = template == SongTemplates.BeatId ? SongTemplates.Text(template, "song", SongTemplates.Find(template).Tempo, 1)
                : File.Exists(starter) ? await File.ReadAllTextAsync(starter, cancellationToken) : StarterSong;
            await WriteFileThroughJournalAsync(projectRoot, song, starterText, cancellationToken);
        }

        return new StudioSession(projectRoot, song, SpecRoot.At(ampleRoot).LoadSpecData()) { IsNew = isNew };
    }

    /// <summary>
    /// Writes a file of the project through the command path: the black box journal (.ample/blackbox) gets the record with the old text first, then the file is
    /// written (plan 45: no feature writes project files outside a command). Every save of the native Studio comes here, as the server's and the CLI's do.
    /// </summary>
    /// <param name="fullPath">The file, inside the project.</param>
    /// <param name="text">The new text.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <exception cref="InvalidOperationException">The file is not inside the project.</exception>
    public async Task SaveFileAsync(string fullPath, string text, CancellationToken cancellationToken = default)
    {
        RefuseInRevision();
        string? inFile = null;
        Writes.Begin(fullPath);
        try
        {
            await WriteThroughJournalAsync(ProjectRoot, fullPath, text, cancellationToken).ConfigureAwait(false);
            inFile = text;
        }
        finally
        {
            Writes.End(fullPath, inFile);
        }

        if (Upstream is { } push) await push(fullPath, text, cancellationToken).ConfigureAwait(false);   // W41: the mirror of a server saves there too
    }

    /// <summary>Gets what the Studio itself wrote to the files, so that its own save is not taken for the work of another program (M13).</summary>
    public DiskWrites Writes { get; } = new();

    /// <summary>Gets or sets where a saved file also goes (W41, Z95): for the mirror of a remote AMPLE the server's document API
    /// (<see cref="Remote.RemoteDocuments.SaveAsync"/>); null for a local project. A failure there fails the save (the person sees it).</summary>
    public Func<string, string, CancellationToken, Task>? Upstream { get; set; }

    /// <summary>The path of a file as Redux names it: relative to the project, with forward slashes; a file outside the project is named by its file name only.</summary>
    /// <param name="fullPath">The full path.</param>
    /// <returns>The relative path.</returns>
    public string RelativePath(string fullPath)
    {
        string relative = Path.GetRelativePath(ProjectRoot, Path.GetFullPath(fullPath)).Replace(Path.DirectorySeparatorChar, '/');
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? Path.GetFileName(fullPath) : relative;
    }

    // one warning per build when the scratch pool of the engine was too small (the build ran anyway: it allocated what the pool could not give)
    private static void PoolWarning(BuildRun? run)
    {
        long over = Ample.Audio.Engine.ScratchPool.TakeOverflowBytes();
        if (over <= 0 || run is null) return;
        run.Note("warning", $"needed {Math.Max(1, over / (1024 * 1024))} MB more than the pool (Settings, Audio and playback, Background build memory).");
    }

    /// <summary>Gets the master take of the last build of this session, or null when nothing was built yet (M10).</summary>
    public string? LastMasterTakeId { get; private set; }

    /// <summary>The analysers that can run on a take (tempo, key, loudness, spectrum, pitch, melody).</summary>
    public static IReadOnlyList<(string Id, string Description)> Analysers { get; } = [.. Ample.Plugins.Analysis.BuiltInAnalyzers.All.Select(a => (a.Id, a.Description))];

    /// <summary>Analyses the master take of the last build with a built-in analyser; the result is kept next to the project and reused for the same audio (M10).</summary>
    /// <param name="kind">The analyser id.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The result as JSON and whether it came from the stored results.</returns>
    public async Task<(string Json, bool FromCache)> AnalyseMasterAsync(string kind, CancellationToken cancellationToken = default)
    {
        string take = LastMasterTakeId ?? throw new Ample.Core.Abstractions.AmpleException("AMP5342", "Build the song first: there is no master take to analyse yet.");
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        Ample.Plugins.Analysis.AnalysisRecord record = await Task.Run(() => new Ample.Plugins.Analysis.AnalysisService(bank, ProjectRoot).Analyze(take, kind), cancellationToken).ConfigureAwait(false);
        return (record.Json, record.FromCache);
    }

    /// <summary>Checks the project folder without changing it (the project doctor: structure, lock state, leftovers, free space).</summary>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>Code, severity, message and repair of each finding.</returns>
    public async Task<IReadOnlyList<(string Code, string Severity, string Message, string? Repair)>> HealthAsync(CancellationToken cancellationToken = default) =>
        [.. (await ProjectDoctor.CheckAsync(Fs, Clock, ProjectRoot, cancellationToken).ConfigureAwait(false)).Select(f => (f.Code, f.Severity, f.Message, f.Repair))];

    /// <summary>Reads a page of AMPLE Redux for the Redux tab: what is queued is written first (at most a second), then the newest records before a sequence number that match.</summary>
    /// <param name="before">Only records before this sequence number (long.MaxValue for the newest).</param>
    /// <param name="matches">Which records are wanted.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>At most <see cref="ReduxView.PageSize"/> records, newest first.</returns>
    public async Task<IReadOnlyList<Ample.Storage.BlackBox.JournalRecord>> ReadReduxPageAsync(
        long before, Func<Ample.Storage.BlackBox.JournalRecord, bool> matches, CancellationToken cancellationToken)
    {
        await Redux.FlushAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        return await Task.Run(() => JournalReduxSink.ReadPageAsync(ProjectRoot, LockProjectAsync, before, matches, ReduxView.PageSize, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives the size of the black box and its budget (off the UI thread).</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The bytes used and the budget.</returns>
    public Task<(long Bytes, long Budget)> ReduxSizeAsync(CancellationToken cancellationToken) =>
        Task.Run(() => JournalReduxSink.SizeAsync(ProjectRoot, LockProjectAsync, cancellationToken), cancellationToken);

    /// <summary>Previews a Redux cleanup (what is queued is written first, so the preview covers it).</summary>
    /// <param name="cancellationToken">Stops the preview.</param>
    /// <returns>The preview and the project's rules.</returns>
    public async Task<(Ample.Storage.BlackBox.CompactionPreview Preview, Ample.Storage.Projects.BlackBoxSettings Rules)> PreviewReduxCleanupAsync(CancellationToken cancellationToken)
    {
        await Redux.FlushAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        return await Task.Run(() => JournalReduxSink.PreviewCleanupAsync(ProjectRoot, LockProjectAsync, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the cleanup that was previewed (nothing happens when Redux changed since: preview again).</summary>
    /// <param name="throughSequence">The last record the preview covered.</param>
    /// <param name="cancellationToken">Stops the cleanup.</param>
    /// <returns>What was done.</returns>
    public Task<Ample.Storage.BlackBox.CompactionResult> CleanupReduxAsync(long throughSequence, CancellationToken cancellationToken) =>
        Task.Run(() => JournalReduxSink.CleanupAsync(ProjectRoot, LockProjectAsync, throughSequence, cancellationToken), cancellationToken);

    /// <summary>Records that the project was opened or closed (a Redux moment about the project, not about a file).</summary>
    /// <param name="description">"Opened the project" or "Closed the project".</param>
    public void RecordProject(string description) =>
        Redux.Record(new ReduxStep(ReduxKind.Project, string.Empty, description, Guid.NewGuid().ToString("N"), 0, null, null, DateTimeOffset.UtcNow));

    /// <summary>Gets the recovery drafts of this project (kept outside the project, in the Studio's own folder).</summary>
    public RecoveryDrafts Drafts { get; }

    private GmNoteSounds? noteSounds;

    /// <summary>Gets the real General MIDI sounds of single notes for the piano roll (made on first use, kept per voice and pitch).</summary>
    public GmNoteSounds NoteSounds => noteSounds ??= new GmNoteSounds(Spec, ProjectRoot);

    /// <summary>Gets AMPLE Redux for this project: the Studio hands it what the person does and it writes it into the journal off the UI thread.</summary>
    public StudioRedux Redux { get; }

    /// <summary>
    /// Takes the project slot: the project can be opened for writing by one holder at a time (a second open in the same process fails with "the project is open"), so a save, the
    /// moment a build takes the writer lock and a batch of Redux records take turns (the build itself runs without the slot). The returned object gives the slot back.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The slot; dispose it to give it back.</returns>
    public async Task<IDisposable> LockProjectAsync(CancellationToken cancellationToken)
    {
        RefuseInRevision();
        await projectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new SlotLease(projectGate);
    }

    private sealed class SlotLease(SemaphoreSlim gate) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) gate.Release();
        }
    }

    private async Task WriteThroughJournalAsync(string projectRoot, string fullPath, string text, CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        bool changed = !HoldsNow(fullPath, text);
        await WriteFileThroughJournalAsync(projectRoot, fullPath, text, cancellationToken).ConfigureAwait(false);
        Wrote(fullPath, changed);
    }

    // the write itself; the starter song of a new project goes through here before the session (and its slot) exists
    private static async Task WriteFileThroughJournalAsync(string projectRoot, string fullPath, string text, CancellationToken cancellationToken)
    {
        string relative = Path.GetRelativePath(projectRoot, Path.GetFullPath(fullPath)).Replace(Path.DirectorySeparatorChar, '/');
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) throw new InvalidOperationException("The file is not inside the project folder.");
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        await new CommandBus(journal, new CommandContext(Fs, projectRoot, Clock), "ui").ExecuteAsync(new WriteFileCommand(relative, text), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets or sets the session layer of the observation options (Z10: <c>diagnostics.assertions</c>, <c>logging.level</c>), as the web's song log sets it:
    /// for this session only, never written to the song or the project, never a change of the music. It lives on this session (one project), never in a static.
    /// </summary>
    public IReadOnlyDictionary<string, string> ObservationSession { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    // the plugins installed on this computer, known to the checks; a build without plugins has none
    partial void ExtendModules(Ample.Engine.Modules.ModuleService modules);

    /// <summary>The options that work out the notes of a pipeline of this project (a bake, plain notes, what the roll shows).</summary>
    /// <returns>New options.</returns>
    internal ParseOptions NoteOptions()
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return modules.NoteOptions();
    }

    /// <summary>The options of a component file of this project checked on its own.</summary>
    /// <returns>New options.</returns>
    internal ParseOptions ComponentFileOptions()
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return modules.ComponentFileOptions();
    }

    /// <summary>Gets what the checks of this session made of the note pipelines, kept from one check to the next (one per session, so one per project and never shared).</summary>
    internal NoteFlowCache NoteFlow { get; } = new();

    private Ample.Engine.Modules.LiveProjectSettings? liveSettings;

    // the settings as project.json has them now; while the file cannot be read (a save on its way, a broken hand edit) the ones read last, as in the server
    private Ample.Storage.Projects.ProjectSettings? LiveSettings() =>
        LazyInitializer.EnsureInitialized(ref liveSettings, () => new Ample.Engine.Modules.LiveProjectSettings(ProjectRoot, () => null)).Read();

    // the module service of this project with the session layer of the observation options (every check and build reads them). noteCache: a parse while the
    // song is edited (the checks and the models for the views and for play): it takes the note pipelines of earlier parses of this session and leaves the check
    // of a migration fix to the moment it is chosen (MigrationFix); a build does neither
    private Ample.Engine.Modules.ModuleService Modules(bool noteCache = false)
    {
        Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(ProjectRoot, Clock, LiveSettings());
        modules.ObservationSession = ObservationSession;
        modules.NoteFlowCache = noteCache ? NoteFlow : null;
        modules.MigrationCheck = !noteCache;
        modules.SavedState = revision;
        ExtendModules(modules);
        return modules;
    }

    /// <inheritdoc />
    public AmpleDocument ParseForPlay(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules(noteCache: true);
        return AmpleVersions.ForBuild(modules.ParseExpanded(text, Spec));   // an older song plays as the build reads it
    }

    /// <inheritdoc />
    public AmpleDocument ParseForEdit(string text) => AmpleVersions.ForBuild(SharedExpanded(text, CancellationToken.None));   // the check of the same text made it, or makes it for both

    /// <summary>Gets or sets how long a finished expanded parse is shared by the check and the read of an edit (tests shorten it).</summary>
    internal TimeSpan ExpandedShare { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets what a test holds a shared parse with: the text, and the token that ends it.</summary>
    internal Action<string, CancellationToken>? BeforeExpanded { get; set; }

    /// <summary>Gets or sets what a test counts the parses of the song with: called on the thread that parses, before it starts.</summary>
    internal Action? BeforeParse { get; set; }

    /// <summary>Gets how many wait for the shared parse now, for a test.</summary>
    internal int ExpandedWaiting
    {
        get
        {
            lock (expandedGate) return expanded?.Waiting ?? 0;
        }
    }

    // the expanded parse of the newest text, shared by the check (the Error List) and the read of an edit while the song plays: both parse the same text after an
    // edit, a moment apart. Shared while it runs and for ExpandedShare after it ended, so a play of the same text after another file changed parses again
    private readonly object expandedGate = new();
    private SharedParse? expanded;

    // it stops when everybody who asked for it gave up, and is then not shared any more
    private AmpleDocument SharedExpanded(string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        SharedParse mine;
        lock (expandedGate)
        {
            if (expanded is { } e && string.Equals(e.Text, text, StringComparison.Ordinal) && ReferenceEquals(e.Session, ObservationSession) && e.Fresh(ExpandedShare))
            {
                mine = e;
            }
            else
            {
                expanded = mine = new SharedParse(text, ObservationSession, stop =>
                {
                    BeforeExpanded?.Invoke(text, stop);
                    using Ample.Engine.Modules.ModuleService modules = Modules(noteCache: true);
                    return modules.ParseExpanded(text, Spec, stop);
                });
            }

            mine.Waiting++;
        }

        int left = 0;
        void Leave()
        {
            if (Interlocked.Exchange(ref left, 1) != 0) return;
            lock (expandedGate)
            {
                if (--mine.Waiting > 0 || mine.Ended) return;
                if (ReferenceEquals(expanded, mine)) expanded = null;
            }

            mine.Stop.Cancel();
        }

        using CancellationTokenRegistration gaveUp = token.Register(Leave);
        try
        {
            return mine.Doc.Value;
        }
        finally
        {
            Leave();
        }
    }

    private sealed class SharedParse
    {
        private long ended;   // when the parse ended (a Stopwatch timestamp), 0 while it runs

        internal SharedParse(string text, IReadOnlyDictionary<string, string> session, Func<CancellationToken, AmpleDocument> make)
        {
            Text = text;
            Session = session;
            Doc = new Lazy<AmpleDocument>(
                () =>
                {
                    try
                    {
                        return make(Stop.Token);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref ended, System.Diagnostics.Stopwatch.GetTimestamp());
                    }
                },
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        internal string Text { get; }

        internal CancellationTokenSource Stop { get; } = new();

        // how many ask for it now; the owner's lock guards it
        internal int Waiting { get; set; }

        internal bool Ended => Interlocked.Read(ref ended) != 0;

        internal IReadOnlyDictionary<string, string> Session { get; }

        internal Lazy<AmpleDocument> Doc { get; }

        // still running, or ended less than the share time ago
        internal bool Fresh(TimeSpan share)
        {
            long end = Interlocked.Read(ref ended);
            return end == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(end) < share;
        }
    }

    /// <summary>The shape of the song (blocks, links, imports, settings) without its problems: no note pipelines and no migration check.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The document.</returns>
    internal AmpleDocument Outline(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        ParseOptions options = modules.EditorOptions(text, Spec);   // the project's layers, as every parse of the editor
        options.Outline = true;
        options.Preflight = null;   // the outline shows no problems: no file is read for them
        return Parser.Parse(text, Spec, options);
    }

    /// <summary>A song of another state of the project, with the settings of now and the components of that state.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="files">The text files of that state, by project path.</param>
    /// <returns>The document.</returns>
    internal AmpleDocument Parse(string text, IReadOnlyDictionary<string, string> files)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        ParseOptions options = modules.SnapshotOptions(text, Spec, files);
        options.MigrationCheck = false;   // as in the parse of the editor
        return Parser.Parse(text, Spec, options);
    }

    /// <summary>The song as written (no component expansion): the board shows these blocks and a move edits this text.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The document.</returns>
    public AmpleDocument Parse(string text) => Parse(text, CancellationToken.None);

    /// <summary>The same for a check that a newer one may overtake.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="token">Ends the parse with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The document.</returns>
    internal AmpleDocument Parse(string text, CancellationToken token) => Parse(text, null, token);

    /// <summary>The same for a song that imports files which are copied into the project after this parse.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="coming">What those files give.</param>
    /// <returns>The document.</returns>
    internal AmpleDocument ParseWith(string text, ComingComponents coming) => Parse(text, coming, CancellationToken.None);

    private AmpleDocument Parse(string text, ComingComponents? coming, CancellationToken token)
    {
        BeforeParse?.Invoke();
        // the components the song can see (its own, imported files, built-in ones it names) are block types too, so the board, the properties and an added
        // instance know them
        using Ample.Engine.Modules.ModuleService modules = Modules(noteCache: true);
        ParseOptions options = coming is null ? modules.EditorOptions(text, Spec) : modules.EditorOptions(text, Spec, coming);   // the same as in the CLI, the server and the language server
        options.NoteFlowCache = NoteFlow;
        options.Cancel = token;
        options.MigrationCheck = false;   // checked when it is chosen (MigrationFix)
        return Parser.Parse(text, Spec, options);
    }

    /// <summary>
    /// The migration fix of a song, checked as `ample migrate` checks it (one more parse, of the migrated song): the parses while typing leave that check out,
    /// so the editor asks for it when the fix is chosen.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <returns>The fix, or null and why there is none.</returns>
    public (Fix? Fix, string? Reason) MigrationFix(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return AmpleMigration.CheckFix(text, Spec, modules.EditorOptions(text, Spec));   // as the model for the views reads it
    }

    /// <summary>The text change each sound choice of the migration of a song makes in each block, for keeping the old sound and for the new one; none when it cannot be worked out.</summary>
    /// <param name="text">The song before the migration.</param>
    /// <returns>The changes.</returns>
    public IReadOnlyList<ChoiceDiff> MigrationEdits(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        (IReadOnlyList<ComponentDefinition> components, _) = modules.ComponentsForEditors(text, Spec);
        try
        {
            return AmpleMigration.ChoiceDiffs(text, Spec, components.Count > 0 ? components : null, Ample.Audio.Engine.SetShifts.Resolver(ProjectRoot),
                Ample.Audio.Engine.SequencerBends.Resolver(ProjectRoot), Ample.Audio.Engine.SfzOffsets.Resolver(ProjectRoot));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            return [];
        }
    }

    /// <summary>
    /// The song migrated to the current version with the new sound for the named blocks: a step that is a sound choice writes no old word for them (the migration
    /// dialog of ample 4). The other blocks keep their sound, as the plain migration keeps it.
    /// </summary>
    /// <param name="text">The song before the migration.</param>
    /// <param name="blocks">The blocks that take the new sound.</param>
    /// <returns>The migrated text, or null when the song cannot be migrated.</returns>
    public string? MigrateWithNewSound(string text, IReadOnlySet<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        using Ample.Engine.Modules.ModuleService modules = Modules();
        (IReadOnlyList<ComponentDefinition> components, _) = modules.ComponentsForEditors(text, Spec);
        try
        {
            return AmpleMigration.Plan(text, Spec, components: components.Count > 0 ? components : null, setShift: Ample.Audio.Engine.SetShifts.Resolver(ProjectRoot),
                newSound: b => blocks.Contains(b.Name), sequenceBends: Ample.Audio.Engine.SequencerBends.Resolver(ProjectRoot),
                sfzOffsets: Ample.Audio.Engine.SfzOffsets.Resolver(ProjectRoot)).Text;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    /// <summary>The versions of a component instance and the one it uses, or null for a block that is no instance (the component menus of the board).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block.</param>
    /// <returns>The family.</returns>
    public ComponentFamilyOf? ComponentFamily(string text, string block)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return ComponentMenus.FamilyOf(modules, text, Spec, block);
    }

    /// <summary>What migrating an instance to a version would do; nothing is changed.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The instance.</param>
    /// <param name="target">The version.</param>
    /// <returns>The preview.</returns>
    public MigrationPreview PreviewMigration(string text, string block, string target)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return ComponentMenus.Preview(modules, text, Spec, block, target);
    }

    /// <summary>The internal graph of an Audio instance, as lines (nothing is rendered).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The instance.</param>
    /// <returns>The title and the lines.</returns>
    public (string Title, IReadOnlyList<string> Lines) InternalGraph(string text, string block)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        (ComponentDefinition def, AudioGraph graph) = Ample.Engine.Modules.ComponentCatalog.GraphOf(modules, text, Spec, block);
        return ($"{def.Name} {def.Version}: {block}", ComponentMenus.GraphLines(graph, block));
    }

    /// <summary>What embedding the component of a block in the song would do; nothing is changed (B8).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The instance.</param>
    /// <param name="whole">True for the whole source module.</param>
    /// <returns>The preview.</returns>
    public Ample.Language.EmbeddingPreview PreviewEmbed(string text, string block, bool whole)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return ComponentSourceActions.PreviewEmbed(modules, text, Spec, block, whole);
    }

    /// <summary>The song text with the component of a block embedded (B8).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The instance.</param>
    /// <param name="whole">True for the whole source module.</param>
    /// <returns>The edit.</returns>
    public Ample.Language.ComponentEditResult EmbedComponent(string text, string block, bool whole)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return ComponentSourceActions.Embed(modules, text, Spec, block, whole);
    }

    /// <summary>The song text using the template source again for an embedded component (B8).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The instance.</param>
    /// <returns>The edit.</returns>
    public Ample.Language.ComponentEditResult UseTemplateSource(string text, string block)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        ComponentFamilyOf? family = ComponentMenus.FamilyOf(modules, text, Spec, block);
        return family is null
            ? new Ample.Language.ComponentEditResult(false, text, $"{block} is not an instance of a component.")
            : ComponentSourceActions.UseTemplate(modules, text, Spec, family);
    }

    private readonly Dictionary<string, (string Stamp, IReadOnlyList<ComponentEntry> Entries)> componentFiles = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ComponentEntry>? builtIns;

    /// <summary>
    /// The components the Toolbox offers for a song: the ones it can use now (its own and its imports), the ones of every .amplec file of the project that it
    /// does not import yet (adding one writes the import line too), and the built-in ones that ship with AMPLE. A file is read again only when it changed.
    /// </summary>
    /// <param name="songText">The text of the song.</param>
    public IReadOnlyList<ComponentEntry> ComponentCatalog(string songText)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        List<ComponentEntry> all = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ComponentFamily f in modules.Components(songText, Spec).Families)
        {
            if (seen.Add(f.Path)) all.AddRange(Entries(f, "In this song", null, builtIn: false));
        }

        AmpleDocument song = Parser.Parse(songText, Spec, new ParseOptions { RequireProjectLine = false, Outline = true });   // only its imports are read
        HashSet<string> imported = new(song.ComponentImports.Select(i => i.Target.Replace(Path.DirectorySeparatorChar, '/')), StringComparer.OrdinalIgnoreCase);
        foreach (string full in ComponentFiles(ProjectRoot))
        {
            string relative = Path.GetRelativePath(ProjectRoot, full).Replace(Path.DirectorySeparatorChar, '/');
            if (imported.Contains(relative)) continue;
            FileInfo info = new(full);
            string stamp = info.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!componentFiles.TryGetValue(relative, out var cached) || cached.Stamp != stamp)
            {
                IReadOnlyList<ComponentEntry> entries = [.. modules.Components($"import \"{relative}\"\n", Spec).Families.SelectMany(f => Entries(f, "Project files", relative, builtIn: false))];
                cached = (stamp, entries);
                componentFiles[relative] = cached;
            }

            all.AddRange(cached.Entries.Where(e => e.Version is not null ? seen.Contains(e.Name) : seen.Add(e.Name)));
        }

        builtIns ??= BuiltInCatalog(modules);
        all.AddRange(builtIns.Where(e => e.Version is not null ? seen.Contains(e.Name) : seen.Add(e.Name)));
        return all;
    }

    private IReadOnlyList<ComponentEntry> BuiltInCatalog(Ample.Engine.Modules.ModuleService modules)
    {
        // a song that names a built-in component sees it: name them all once and read what the registry gives
        List<string> names = [];
        foreach (string file in BuiltInComponents.Files)
        {
            string? text = BuiltInComponents.Read(file);
            if (text is null) continue;
            foreach (string line in text.Split('\n'))
            {
                string[] words = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 2 && words[0] == "component") names.Add(words[1].TrimEnd('{', '('));
            }
        }

        return names.Count == 0 ? [] : [.. modules.Components(string.Join("\n", names.Select(n => "# " + n)), Spec).Families.SelectMany(f => Entries(f, "Built-in", f.Default.Origin, builtIn: true))];
    }

    private static IEnumerable<ComponentEntry> Entries(ComponentFamily f, string source, string? importPath, bool builtIn)
    {
        string summary = f.Default.Doc?.Summary ?? string.Empty;
        yield return new ComponentEntry(f.Path, f.Default.Title, summary, source, importPath, builtIn);
        // every other version can be added too, pinned to that version
        foreach (ComponentDefinition v in f.Versions.Where(v => !ReferenceEquals(v, f.Default)).OrderByDescending(v => v.Version))
        {
            string version = v.Version.ToString();
            yield return new ComponentEntry(f.Path, f.Default.Title + " " + version, v.Doc?.Summary ?? summary, source, importPath, builtIn, version);
        }
    }

    /// <summary>The .amplec files of the project, without folders that start with a dot and without following links out of it.</summary>
    private static IEnumerable<string> ComponentFiles(string root)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint, MaxRecursionDepth = 16 };
        return new System.IO.Enumeration.FileSystemEnumerable<string>(root, (ref System.IO.Enumeration.FileSystemEntry e) => e.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(".amplec", StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.FileName.StartsWith('.') && e.FileName is not ("bin" or "obj" or "node_modules"),
        }.Order(StringComparer.Ordinal).Take(500);
    }

    /// <summary>The problems of a song text (errors first), without building it.</summary>
    /// <param name="text">The song text.</param>
    public IReadOnlyList<Diagnostic> Check(string text) => Check(text, CancellationToken.None);

    /// <summary>The same for a check that a newer one may overtake.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="token">Ends the check with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The problems.</returns>
    internal IReadOnlyList<Diagnostic> Check(string text, CancellationToken token)
    {
        AmpleDocument doc = SharedExpanded(text, token);
        return [.. doc.Diagnostics.Concat(ReadOnly ? [] : SampleSetWarnings.For(doc, ProjectRoot)).OrderBy(d => d.Severity).ThenBy(d => d.Line)];
    }

    // what only the parse of the editor reports (ParseOptions.Editor): the settings and the values of the ACE-Step models
    private static readonly string[] ModelRules = ["AMP2013", "AMP2014"];

    /// <summary>The problems of the Error List: those of the build (<see cref="Check"/>) and those only the editors look for (the rules of the ACE-Step models), as
    /// the web's editor shows both. They are kept apart from the build's own check, so a song still plays and builds as before.</summary>
    /// <param name="built">The problems of <see cref="Check"/>.</param>
    /// <param name="model">The song as the editor read it (<see cref="Parse(string)"/>).</param>
    /// <returns>All of them, errors first; a problem both found is there once.</returns>
    internal static IReadOnlyList<Diagnostic> WithEditorRules(IReadOnlyList<Diagnostic> built, AmpleDocument model)
    {
        Diagnostic[] extra = [.. model.Diagnostics.Where(d => ModelRules.Contains(d.Code) && !built.Any(b => b.Code == d.Code && b.Line == d.Line))];
        return extra.Length == 0 ? built : [.. built.Concat(extra).OrderBy(d => d.Severity).ThenBy(d => d.Line)];
    }

    /// <summary>
    /// Saves the text into a song of this project and builds it; returns the master audio as WAV bytes and a line for the log. One build at a time
    /// (a second runs beside it and finds the takes the first rendered). A song file outside the project folder is refused.
    /// </summary>
    /// <param name="songPath">The song file (inside the project folder).</param>
    /// <param name="text">The song text.</param>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <param name="states">Gets the build state of every block while it runs and when it ends (the cards of the board show it); null for none.</param>
    /// <param name="run">Gets the lines of the build log and its progress; null for none.</param>
    public async Task<BuildOutcome> BuildAsync(string songPath, string text, CancellationToken cancellationToken = default, BlockBuildRun? states = null, BuildRun? run = null)
    {
        if (ReadOnly) return new BuildOutcome(null, LookOnlyRefusal);
        string? song = InProject(songPath);
        if (song is null)
        {
            run?.Fail("Not built: the song is not inside the project folder.");
            return new BuildOutcome(null, "Not built: the song is not inside the project folder.");
        }

        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is { } unwritten)
        {
            run?.Fail("Not built: " + unwritten);
            return new BuildOutcome(null, "Not built: " + unwritten);
        }

        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveFileAsync(song, text, cancellationToken).ConfigureAwait(false);
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            return Refused(doc, run) ?? await RenderAsync(doc, ProjectRoot, states, run, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            share.Dispose();
        }
    }

    // the outcome of a song with errors, or null when it can be built; the build log gets its problems
    private BuildOutcome? Refused(AmpleDocument doc, BuildRun? run)
    {
        run?.Problems(doc.Diagnostics.Where(d => d.Severity == Severity.Warning).Concat(FloatLint.Check(doc, Spec)));   // AMP1153
        if (doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is not { } error) return null;
        run?.Problems(doc.Diagnostics.Where(d => d.Severity == Severity.Error));
        run?.Fail("Not built: the song has errors.");
        return new BuildOutcome(null, $"Not built: {error.Code} line {error.Line}: {error.Message}", Observations: doc.Observations);
    }

    // builds a song that was read; root is where its files are: the project, or the folder of an older state
    private async Task<BuildOutcome> RenderAsync(AmpleDocument doc, string root, BlockBuildRun? states, BuildRun? run, CancellationToken cancellationToken)
    {
        Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        BuildReport report = await BuildWithControl(projectId, bank, root)   // I8: seeds and selected takes count
            .BuildAsync(
                doc,
                new BuildOptions(
                    "bake",
                    null,
                    null,
                    Progress: (block, status) =>
                    {
                        if (!block.Contains('/', StringComparison.Ordinal)) states?.Finish(block, status);   // a block of an imported song has no card
                        run?.Finish(block, status);
                    },
                    Detail: progress =>
                    {
                        if (!progress.Block.Contains('/', StringComparison.Ordinal)) states?.Report(progress.Block, progress.State, progress.Fraction);
                        run?.Report(progress.Block, progress.State, progress.Fraction);
                    })
                { ReportImports = run is not null, Store = TakeStore.PlainForNow },   // packed after the build (KeepUnderLimitAsync)
                cancellationToken).ConfigureAwait(false);
        lock (toPack)
        {
            toPack.UnionWith(report.Blocks.Where(b => b.Status == "rendered" && b.TakeId is not null).Select(b => b.TakeId!));
        }

        PoolWarning(run);
        run?.End(report);
        states?.End([.. report.Blocks.Select(b => (b.Block, b.Status, b.Message))]);
        string[] failed = [.. report.Blocks.Where(b => b.Status is "failed").Select(b => b.Block)];
        if (report.MasterTakeId is null)
        {
            return new BuildOutcome(null, failed.Length > 0 ? "Not built: failed blocks " + string.Join(", ", failed) : "Not built: the song has no master.", Observations: doc.Observations);
        }

        TakeRecord take = bank.GetTake(report.MasterTakeId);
        TakeDataRef data = take.Data.FirstOrDefault(d => d.Role == "master") ?? take.Data.First();
        string seconds = report.ElapsedSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        string note = failed.Length > 0 ? $"; failed: {string.Join(", ", failed)}" : string.Empty;
        string message = $"Built in {seconds} s ({report.Hits} from the cache, {report.Misses} rendered){note}.";
        Stream audio = bank.OpenDataSeekable(data.DataId, CreateScratch, cancellationToken);
        if (ReferenceEquals(root, ProjectRoot))
        {
            LastMasterTakeId = report.MasterTakeId;   // M10: what "Analyse the master" looks at
            lastReductions = ReductionData(doc, report, bank);
        }

        (string? mixTakeId, int ceiling, bool truePeak) = MasterMix(doc, take, bank);
        return new BuildOutcome(audio, message, LaneSources(doc, report, bank), WaveSources(report, bank, data.DataId),
            doc.ParsedAt, doc.Observations, report.MasterTakeId, mixTakeId, ceiling, truePeak);
    }

    /// <summary>
    /// The sound check of a song (O3): looks at the takes the last build made (nothing is rendered: a dry run of the plan finds each take) with the engine's own
    /// <see cref="SoundAnalysis"/>, the same code as 'ample doctor --sound' and the server. A song with errors, or outside the project, is not checked.
    /// </summary>
    /// <param name="songPath">The song file (inside the project folder).</param>
    /// <param name="text">The song text.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    public async Task<SoundCheckResult> SoundCheckAsync(string songPath, string text, CancellationToken cancellationToken = default)
    {
        if (InProject(songPath) is null) return new SoundCheckResult(false, "The song is not inside the project folder.", [], null, 0);
        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is { } unwritten)
        {
            return new SoundCheckResult(false, unwritten, [], null, 0);
        }

        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.Any(d => d.Severity == Severity.Error)) return new SoundCheckResult(false, "The song has errors; fix them first.", [], null, 0);
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildReport report = await BuildWithControl(projectId, bank)   // I8: seeds and selected takes count
                .BuildAsync(doc, new BuildOptions("bake", null, null) { PlanOnly = true }, cancellationToken).ConfigureAwait(false);
            (IReadOnlyList<SoundFinding> findings, MasterLevels? master) = await SoundAnalysis.AnalyseAsync(doc, Spec, bank, report, cancellationToken).ConfigureAwait(false);
            return new SoundCheckResult(true, string.Empty, findings, master, report.Blocks.Count(b => b.TakeId is null));
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <summary>
    /// The built state of a song when it opens (H8): one dry run of the build (<see cref="BuildOptions.PlanOnly"/>, nothing is rendered or written) says which
    /// blocks already have their take in the cache, so the cards show "cache hit" before anything is built. It does not wait behind a build that runs (that
    /// build reports its own states); null then, and when the song has errors or lies outside the project.
    /// </summary>
    /// <param name="songPath">The song file.</param>
    /// <param name="text">The text that is open.</param>
    /// <param name="cancellationToken">Stops the dry run.</param>
    /// <returns>The status of each block, or null.</returns>
    public async Task<IReadOnlyList<(string Block, string Status, string? Message)>?> BuiltStatesAsync(string songPath, string text, CancellationToken cancellationToken = default)
    {
        if (InProject(songPath) is null) return null;
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is not null) return null;
        if (buildGate.TrySharedWhenIdle() is not { } share) return null;   // a build runs: it reports its own states
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.Any(d => d.Severity == Severity.Error)) return null;
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildReport report = await BuildWithControl(projectId, bank)
                .BuildAsync(doc, new BuildOptions("bake", null, null) { PlanOnly = true }, cancellationToken).ConfigureAwait(false);
            return [.. report.Blocks.Select(b => (b.Block, b.TakeId is null ? b.Status : "cached", b.Message))];
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <summary>
    /// The full path of a file when it lies inside the project folder (resolved first, so "..", another spelling or an absolute path cannot leave it),
    /// or null. Links (junctions, symlinks) inside the project are not followed here.
    /// </summary>
    /// <param name="path">The file.</param>
    public string? InProject(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        string relative = Path.GetRelativePath(ProjectRoot, full);
        if (relative == "." || Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relative.StartsWith("../", StringComparison.Ordinal))
        {
            return null;
        }

        return full;
    }

    private Dictionary<string, string> lastReductions = new(StringComparer.Ordinal);

    // the data of the reduction output of each compressor with sections in a built song (compressor 2.0)
    private static Dictionary<string, string> ReductionData(AmpleDocument doc, BuildReport report, Takebank bank)
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type is "compressor" or "limiter" or "gate" && b.Sections.Count > 0))
        {
            if (report.Blocks.FirstOrDefault(b => b.Block == block.Name)?.TakeId is not { } takeId) continue;
            if (bank.GetTake(takeId).Data.FirstOrDefault(d => d.Role == "reduction") is { } data) found[block.Name] = data.DataId;
        }

        return found;
    }

    /// <summary>Reads the <c>reduction</c> curves of the compressors with sections of the last build (the compressor panel draws the played reduction from them).</summary>
    /// <returns>The curves by block name.</returns>
    public Dictionary<string, ControlLine> ReductionCurves()
    {
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        Dictionary<string, ControlLine> result = new(StringComparer.Ordinal);
        foreach ((string block, string dataId) in lastReductions)
        {
            if (ReadControl(bank, dataId) is { } line) result[block] = line;
        }

        return result;
    }

    /// <summary>The take data behind each input lane of the mixers and buses of a built song: the data of the source block that has the lane's output as its role.</summary>
    // the float mix the master read (plan/float-ample4 step 2): the take of its input and its ceiling, or nulls when the song has no float master
    private static (string? MixTakeId, int Ceiling, bool TruePeak) MasterMix(AmpleDocument doc, TakeRecord master, Takebank bank)
    {
        if (doc.Project?.FloatTakes != true) return (null, -100, false);
        BlockNode? block = doc.Blocks.FirstOrDefault(b => b.Type == "master");
        int ceiling = block is null ? -100 : MasterTruePeak.CeilingCentiDb(block);
        PlanInput? input = bank.GetPlan(master.PlanId).Plan.Inputs.FirstOrDefault(i => i.Kind == "take");
        return (input?.Id, ceiling, block is not null && MasterTruePeak.IsOn(block));
    }

    /// <summary>The real export of a float master: the float mix the master read, limited or not, written as 16, 24 or 32-bit float. Null when that take is not float.</summary>
    /// <param name="mixTakeId">The take of the master's input.</param>
    /// <param name="options">What the person chose (depth, limiter, dither).</param>
    /// <param name="ceilingCentiDb">The ceiling of the master limiter.</param>
    /// <param name="truePeak">Whether that ceiling holds the peaks between the samples too.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The WAV stream, or null.</returns>
    public Stream? OpenFloatExport(string mixTakeId, ExportFormatOptions options, int ceilingCentiDb, bool truePeak, CancellationToken cancellationToken)
    {
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        TakeRecord take = bank.GetTake(mixTakeId);
        TakeDataRef data = take.Data.FirstOrDefault(d => d.Role == "mix") ?? take.Data.First();
        using Stream source = bank.OpenDataSeekable(data.DataId, CreateScratch, cancellationToken);
        using MemoryStream copy = new();
        source.CopyTo(copy);
        byte[] mix = copy.ToArray();
        if (!Ample.Audio.Engine.FloatTake.Is(mix)) return null;
        Ample.Audio.Engine.ExportDepth depth = (Ample.Audio.Engine.ExportDepth)(options.BitDepth is 16 or 32 ? options.BitDepth : 24);
        return new MemoryStream(Ample.Audio.Engine.FloatExport.Render(mix, ceilingCentiDb, options.Limiter, depth, options.Dither, 0, 0, truePeak), writable: false);
    }

    private static List<LaneSource> LaneSources(AmpleDocument doc, BuildReport report, Takebank bank)
    {
        List<LaneSource> lanes = [];
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type is "mixer" or "bus"))
        {
            foreach (FromLine link in block.Froms.Where(f => !f.Disabled))
            {
                int lane = LaneLevels.LaneOf(link.Input);
                string? takeId = report.Blocks.FirstOrDefault(b => b.Block == link.Block)?.TakeId;
                if (lane < 0 || takeId is null || lanes.Count >= 128) continue;
                TakeDataRef? data = bank.GetTake(takeId).Data.FirstOrDefault(d => d.Role == link.Output);
                if (data is null) continue;
                // a block with a place has a take from that place on; the meters and the stems are read by the time of the song
                int bar = doc.Blocks.FirstOrDefault(b => b.Name == link.Block) is { } source ? BuildEngine.TakeStartBar(doc, source) : 1;
                lanes.Add(new LaneSource(block.Name, lane, data.DataId, link.Block, bar > 1 ? SongPlaces.SecondsAt(doc.Project, bar) : 0));
            }
        }

        return lanes;
    }

    // the outputs that are sound, in the order a person would look at: the mix of a block, then its audio output, then its first other output
    private static readonly string[] PreferredWaveRoles = ["mix", "audio", "out", "master"];

    /// <summary>The audio to draw on each block of a built song (the take data of the output that is sound), and the master (an empty block name).</summary>
    /// <summary>
    /// Builds one block and what feeds it (to play that block on its own), without saving the song and without a master: what was built before comes from the cache of the
    /// project, so a second block that shares its sources is quick. Builds run side by side; a plan is rendered by one build at a time.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="cancellationToken">Stops the build (another block was asked for).</param>
    /// <returns>The sound of the block, or null and why not.</returns>
    /// <param name="run">Gets the lines of the build log and its progress; null for none.</param>
    /// <param name="draft">One parameter of the block replaced in the parsed copy only (the song and its file stay as they are), like the draft build of the web
    /// (<c>override</c> of POST /api/build); the Sequencer's Pattern play gives the sequence of one pattern alone this way. Null for none.</param>
    /// <param name="port">One output port to give instead of the block's main sound (J3: listen to one port), null for none.</param>
    public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
        string songPath, string text, string block, CancellationToken cancellationToken = default, BuildRun? run = null, (string Name, string Value)? draft = null,
        string? port = null, string intent = "bake")
    {
        if (ReadOnly) return (null, LookOnlyRefusal);
        if (InProject(songPath) is null)
        {
            run?.Fail("Not built: the song is not inside the project folder.");
            return (null, "Not built: the song is not inside the project folder.");
        }

        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is { } unwritten)
        {
            run?.Fail("Not built: " + unwritten);
            return (null, "Not built: " + unwritten);
        }

        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } error)
            {
                run?.Problems(doc.Diagnostics.Where(d => d.Severity == Severity.Error));
                run?.Fail("Not built: the song has errors.");
                return (null, $"Not built: {error.Code} line {error.Line}: {error.Message}");
            }

            if (draft is { } d && !ApplyDraftParameter(doc, block, d.Name, d.Value)) return (null, $"{block} could not be built (not in the song).");
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildReport report = await BuildWithControl(projectId, bank)   // I8: seeds and selected takes count
                .BuildAsync(
                    doc,
                    new BuildOptions(
                        intent,
                        null,
                        block,
                        Parallelism: Playback.PulseProject.BackgroundShare,   // Z116: a Pulse background build renders on its share of the cores (0: all)
                        Progress: run is null ? null : run.Finish,
                        Detail: run is null ? null : p => run.Report(p.Block, p.State, p.Fraction)),
                    cancellationToken).ConfigureAwait(false);
            PoolWarning(run);
            run?.End(report);
            BlockResult? result = report.Blocks.FirstOrDefault(b => b.Block == block);
            string seconds = report.ElapsedSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            if (result is null || result.TakeId is null || result.Status is "failed") return (null, $"{block} could not be built ({result?.Status ?? "not in the song"}).");
            WaveSource? sound = port is { } p
                ? PortSource(bank, result.TakeId, block, p, IsMainOutput(doc, block, p))
                : BlockSource(bank, result);   // the block itself, never the capped list of every block (a song of more than 256 blocks lost its last ones)
            if (sound is not null && BlockBuilt is { } built)
            {
                bool master = doc.Blocks.FirstOrDefault(b => b.Name == block)?.Type == "master";
                List<WaveSource> waves = WaveSources(report, bank, master ? sound.DataId : string.Empty);
                if (!master) waves.RemoveAt(0);
                built(songPath, waves);
            }

            return sound is null
                ? (null, $"{block} has no sound to play (its output is not audio).")
                : (sound, $"Built {block} in {seconds} s ({report.Hits} from the cache, {report.Misses} rendered).");
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <summary>
    /// Pulse: the sound of a block when its take is in the cache, found by a dry run of the build (<see cref="BuildOptions.PlanOnly"/>: nothing is rendered or
    /// stored, so Pulse writes nothing a build would not write and changes no plan hash); null when it or a block under it has no take yet.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">One output port, or null for the main sound.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <returns>The sound, or null.</returns>
    public async Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default)
    {
        if (InProject(songPath) is null) return null;
        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is not null) return null;
        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.Any(d => d.Severity == Severity.Error)) return null;
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildReport report = await BuildWithControl(projectId, bank)   // I8: seeds and selected takes count
                .BuildAsync(doc, new BuildOptions("bake", null, block) { PlanOnly = true }, cancellationToken).ConfigureAwait(false);
            if (report.Blocks.FirstOrDefault(b => b.Block == block) is not { TakeId: { } takeId }) return null;
            return port is { } p
                ? PortSource(bank, takeId, block, p, IsMainOutput(doc, block, p))
                : PickWave(bank.GetTake(takeId).Data, null, main: true) is { } pick ? new WaveSource(block, pick.DataId) : null;
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <summary>
    /// Pulse, one pass (W15): the notes of every note block in one build (<see cref="BuildOptions.OnlyBlocks"/>, what feeds them too), then one dry run of
    /// the whole song (<see cref="BuildOptions.PlanOnly"/>) that finds every take in the cache. One parse, one lock, two engine passes instead of a build
    /// per instrument and a dry run per block (measured on a song of 324 blocks: 109 dry runs of about 0.3 s each).
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="notes">The note blocks and outputs.</param>
    /// <param name="cancellationToken">Stops the pass.</param>
    /// <returns>The pass; null when the song has errors or lies outside the project.</returns>
    public Task<PulsePass?> PulsePassAsync(
        string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default) =>
        PulsePassAsync(songPath, text, notes, null, cancellationToken);

    /// <inheritdoc/>
    public async Task<PulsePass?> PulsePassAsync(
        string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (InProject(songPath) is null) return null;
        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is not null) return null;
        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.Any(d => d.Severity == Severity.Error)) return null;
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildEngine engine = new(bank, Spec, projectId, ProjectRoot) { ShowProjectPaths = true };
            System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> data = new(StringComparer.Ordinal);
            string[] blocks = [.. notes.Select(n => n.Block).Distinct(StringComparer.Ordinal).Where(b => doc.Blocks.Any(x => x.Name == b && !x.Skipped))];
            ILookup<string, string> outputs = notes.ToLookup(n => n.Block, n => n.Output, StringComparer.Ordinal);

            // the notes of one built block: read from its take and handed on at once (PULSE2), not after the whole pass
            void Notes(BlockResult r)
            {
                if (r is not { TakeId: { } id, Status: not "failed" } || !outputs.Contains(r.Block)) return;
                TakeRecord take = bank.GetTake(id);
                foreach (string output in outputs[r.Block])
                {
                    string key = r.Block + "." + output;
                    if (data.ContainsKey(key) || (take.Data.FirstOrDefault(d => d.Role == output) ?? take.Data.FirstOrDefault()) is not { } pick) continue;
                    using Stream stream = bank.OpenData(pick.DataId);
                    using MemoryStream bytes = new();
                    stream.CopyTo(bytes);
                    if (!data.TryAdd(key, bytes.ToArray())) continue;
                    try
                    {
                        ready?.Invoke(key, data[key]);
                    }
#pragma warning disable CA1031 // a listener's failure must not stop the pass
                    catch (Exception)
#pragma warning restore CA1031
                    {
                    }
                }
            }

            void NotesSafely(BlockResult r)
            {
                try
                {
                    Notes(r);
                }
                catch (IOException)
                {
                    // the take could not be read here: the pass reads it again at its end
                }
            }

            if (blocks.Length > 0)
            {
                BuildReport made = await engine.BuildAsync(doc,
                    await WithPluginsAsync(doc, new BuildOptions("bake") { OnlyBlocks = blocks, Finished = NotesSafely }, cancellationToken).ConfigureAwait(false),
                    cancellationToken)
                    .ConfigureAwait(false);
                foreach (BlockResult r in made.Blocks) Notes(r);   // any the loop did not hand on
            }

            BuildReport dry = await engine.BuildAsync(doc,
                await WithPluginsAsync(doc, new BuildOptions("bake") { PlanOnly = true }, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            Dictionary<string, string> takes = new(StringComparer.Ordinal);
            foreach (BlockResult r in dry.Blocks) if (r.TakeId is { } id) takes[r.Block] = id;
            WaveSource? Sound(string block, string? port)
            {
                if (!takes.TryGetValue(block, out string? id)) return null;
                return port is { } p ? PortSource(bank, id, block, p, IsMainOutput(doc, block, p)) : BlockSource(bank, new BlockResult(block, "cached", id, null));
            }

            return new PulsePass(new Dictionary<string, byte[]>(data, StringComparer.Ordinal), engine.SongBars(doc), Sound);
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <summary>Replaces (or adds) one parameter of a block in a parsed song, as the draft build of the server does (Routes.ApplyDraftParameter).</summary>
    /// <param name="doc">The parsed copy.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">Its value for this build.</param>
    /// <returns>False when the song has no such block.</returns>
    internal static bool ApplyDraftParameter(AmpleDocument doc, string block, string name, string value)
    {
        if (doc.Blocks.FirstOrDefault(x => !x.Skipped && x.Name == block) is not { } target) return false;
        int index = target.Parameters.FindIndex(p => p.Name == name);
        if (index >= 0) target.Parameters[index] = target.Parameters[index] with { Value = value };
        else target.Parameters.Add(new Parameter(name, value, -1));
        return true;
    }

    private bool IsMainOutput(AmpleDocument doc, string block, string port) => IsMainOutput(Spec, doc, block, port);

    /// <summary>Gets whether a port is the main sound output of a block (its first audio output): its take may keep that sound under another role.</summary>
    internal static bool IsMainOutput(SpecData spec, AmpleDocument doc, string block, string port) =>
        doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node && spec.Templates.TryGetValue(node.Type, out TemplateSpec? template)
        && template.Outputs.FirstOrDefault(o => o.Type == "audio")?.Name == port;

    /// <summary>
    /// The take data to play of a block (one rule for the local and the remote project, W41): the data of the port when one is asked for; else (or for
    /// the main port, whose sound may be stored under its own role) the first of the preferred sound roles, then any data that is not a recipe or a report.
    /// </summary>
    /// <param name="data">The data of the take.</param>
    /// <param name="port">The port, or null for the block's sound.</param>
    /// <param name="main">Whether the port is the main sound output.</param>
    /// <returns>The data, or null.</returns>
    internal static TakeDataRef? PickWave(IReadOnlyList<TakeDataRef> data, string? port, bool main)
    {
        if (port is not null && data.FirstOrDefault(d => d.Role == port) is { } exact) return exact;
        if (port is not null && !main) return null;
        return PreferredWaveRoles.Select(r => data.FirstOrDefault(d => d.Role == r)).FirstOrDefault(d => d is not null)
            ?? data.FirstOrDefault(d => d.Role is not ("render-recipe" or "report"));   // the same pick as the card's play button
    }

    /// <summary>The take data of one output port of a block (J3): the data of that role; the main output of a take may be stored under its own role (out, mix).</summary>
    private static WaveSource? PortSource(Takebank bank, string takeId, string block, string port, bool main)
    {
        TakeDataRef? pick = PickWave(bank.GetTake(takeId).Data, port, main);
        return pick is null ? null : new WaveSource(block, pick.DataId);
    }

    // the sound of one built block, the same pick as the card's play button
    private static WaveSource? BlockSource(Takebank bank, BlockResult result)
    {
        TakeDataRef? pick = PickWave(bank.GetTake(result.TakeId!).Data, null, main: true);
        return pick is null ? null : new WaveSource(result.Block, pick.DataId);
    }

    // the blocks whose waveform a build reads (Transcendence has 324 blocks; the board drew only the first 256)
    private const int MaxWaves = 1024;

    /// <summary>
    /// Raised after one block was built (Fuse, a block on its own): the song and the sound of every block of that build,
    /// the master's under the empty name when the block is the master.
    /// </summary>
    public event Action<string, IReadOnlyList<WaveSource>>? BlockBuilt;

    private static List<WaveSource> WaveSources(BuildReport report, Takebank bank, string masterDataId)
    {
        List<WaveSource> sources = [new WaveSource(string.Empty, masterDataId)];
        foreach (BlockResult block in report.Blocks.Where(b => b.TakeId is not null && b.Status is not "failed").Take(MaxWaves))
        {
            TakeDataRef? pick = PickWave(bank.GetTake(block.TakeId!).Data, null, main: true);
            if (pick is not null) sources.Add(new WaveSource(block.Block, pick.DataId));
        }

        return sources;
    }

    /// <summary>The columns of the waveform of a block (its card, and its clips in the arrangement, which can be zoomed in).</summary>
    public const int BlockColumns = 1024;

    /// <summary>The columns of the waveform of the master (the player strip zooms into it).</summary>
    public const int MasterColumns = 65_536;

    private int mastersCached;
    /// <summary>
    /// Reads the control curves of the blocks of the built song (a follow, curve or map block keeps its curve as a take; plan C1): only data that starts like a
    /// control curve is read whole, sound is skipped after its first bytes. Kept by take data id, like the waveforms.
    /// </summary>
    /// <param name="sources">The sources of <see cref="BuildOutcome.Waves"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The curves by block name.</returns>
    public Dictionary<string, ControlLine> ControlCurvesFor(IReadOnlyList<WaveSource> sources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        Dictionary<string, ControlLine> result = new(StringComparer.Ordinal);
        foreach (WaveSource source in sources.Where(s => s.Block.Length > 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ControlLine? line;
            bool known;
            lock (controlCache) known = controlCache.TryGetValue(source.DataId, out line);
            if (!known)
            {
                line = ReadControl(bank, source.DataId);
                lock (controlCache)
                {
                    if (controlCache.Count > 1024) controlCache.Clear();   // a long session: start again instead of growing
                    controlCache[source.DataId] = line;
                }
            }

            if (line is not null) result[source.Block] = line;
        }

        return result;
    }

    private const int MaxControlBytes = 64 << 20;   // a control of an hour is about 14 MB

    private static ControlLine? ReadControl(Takebank bank, string dataId)
    {
        if (bank.IsPackedData(dataId)) return null;   // only WAV sound is packed, and a control is never sound: no need to decode a whole take to find out
        using Stream data = bank.OpenData(dataId);
        byte[] head = new byte[17];
        int got = data.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (!Ample.Audio.Engine.ControlCurve.IsControl(head.AsSpan(0, got).ToArray())) return null;   // sound or a report: not a control
        using MemoryStream all = new();
        all.Write(head, 0, got);
        byte[] buffer = new byte[81920];
        for (int n; (n = data.Read(buffer, 0, buffer.Length)) > 0;)
        {
            if (all.Length + n > MaxControlBytes) return null;
            all.Write(buffer, 0, n);
        }

        return ControlLine.From(Ample.Audio.Engine.ControlCurve.Decode(all.ToArray()));
    }

    private readonly Dictionary<string, ControlLine?> controlCache = new(StringComparer.Ordinal);   // by take data id (null: not a control)

    private readonly Dictionary<string, WavePeaks?> waveCache = new(StringComparer.Ordinal);   // by take data id: a take never changes, so its waveform is kept (null: not sound)

    private readonly RecentCache<WavePeaks?> fineCache = new(8);   // fine waveforms of single blocks for the player strip

    /// <summary>
    /// Builds one block (from the cache when nothing changed) and gives the data of one of its outputs, with the song's length in bars: the musical data a live
    /// instrument plays from (W15, the notes of a clip are small and quick to make).
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="output">The output (notes).</param>
    /// <param name="cancellationToken">Stops the build.</param>
    /// <returns>The data and the bars, or null and why not.</returns>
    public async Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
    {
        if (ReadOnly) return (null, 0, LookOnlyRefusal);
        if (InProject(songPath) is null) return (null, 0, "Not built: the song is not inside the project folder.");
        using IDisposable lease = buildLifetime.Acquire();
        if (await Sequences.SettleAsync(cancellationToken).ConfigureAwait(false) is { } unwritten) return (null, 0, "Not built: " + unwritten);
        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using Ample.Engine.Modules.ModuleService modules = Modules();
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } error) return (null, 0, $"Not built: {error.Code} line {error.Line}: {error.Message}");
            Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            BuildEngine engine = new(bank, Spec, projectId, ProjectRoot) { ShowProjectPaths = true };
            BuildReport report = await engine.BuildAsync(doc,
                await WithPluginsAsync(doc, new BuildOptions("bake", null, block), cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            BlockResult? result = report.Blocks.FirstOrDefault(b => b.Block == block);
            if (result?.TakeId is null || result.Status is "failed") return (null, 0, $"{block} could not be built ({result?.Status ?? "not in the song"}).");
            TakeRecord take = bank.GetTake(result.TakeId);
            if ((take.Data.FirstOrDefault(d => d.Role == output) ?? take.Data.FirstOrDefault()) is not { } data) return (null, 0, $"{block} has no {output}.");
            await using Stream stream = bank.OpenData(data.DataId);
            using MemoryStream bytes = new();
            await stream.CopyToAsync(bytes, cancellationToken).ConfigureAwait(false);
            return (bytes.ToArray(), engine.SongBars(doc), string.Empty);
        }
        finally
        {
            share.Dispose();
        }
    }

    /// <inheritdoc/>
    public bool HasSound(WaveSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Takebank.Open(Fs, Clock, ProjectRoot).DataExists(source.DataId);
    }

    /// <summary>Opens the sound of one block (its take) as a seekable WAV stream, to play it on its own; the caller disposes it.</summary>
    /// <param name="source">The block and its take data.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The stream.</returns>
    public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Takebank.Open(Fs, Clock, ProjectRoot).OpenDataSeekable(source.DataId, CreateScratch, cancellationToken);
    }

    /// <summary>Reads the fine waveform of one block (for the zoomable player strip), kept for the last few blocks that were asked for.</summary>
    /// <param name="source">The block and its take data.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The waveform, or null when the output is not sound.</returns>
    public WavePeaks? FinePeaksFor(WaveSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (fineCache)
        {
            if (fineCache.TryGet(source.DataId, out WavePeaks? known)) return known;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        using Stream data = bank.OpenDataSeekable(source.DataId, CreateScratch, cancellationToken);
        WavePeaks? peaks = WavePeaks.Compute(data, MasterColumns, cancellationToken, MasterColumns);
        lock (fineCache)
        {
            fineCache.Set(source.DataId, peaks);   // a few blocks are enough: the ones looked at last stay
        }

        return peaks;
    }

    /// <summary>Reads the waveform of each source (a take that was read before is not read again).</summary>
    /// <param name="sources">The sources of <see cref="BuildOutcome.Waves"/>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The waveforms by block name (the master has the empty name); blocks without sound are left out.</returns>
    /// <param name="masterProgress">Gets the master's peaks read so far now and then (the master is read first).</param>
    public Dictionary<string, WavePeaks> WavePeaksFor(IReadOnlyList<WaveSource> sources, CancellationToken cancellationToken, Action<WavePeaks>? masterProgress = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        sources = [.. sources.OrderBy(s => s.Block.Length == 0 ? 0 : 1)];   // the master first: it is the line that is drawn as it is read
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        Dictionary<string, WavePeaks> result = new(StringComparer.Ordinal);
        foreach (WaveSource source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WavePeaks? peaks;
            lock (waveCache) waveCache.TryGetValue(source.DataId, out peaks);
            bool known;
            lock (waveCache) known = waveCache.ContainsKey(source.DataId);
            if (!known)
            {
                using Stream data = bank.OpenDataSeekable(source.DataId, CreateScratch, cancellationToken);
                // the master feeds the zoomable player strip: fine peaks (about 6 ms a column on a song of six minutes, half a megabyte); a card needs few
                bool master = source.Block.Length == 0;
                peaks = master ? WavePeaks.Compute(data, MasterColumns, cancellationToken, MasterColumns, masterProgress) : WavePeaks.Compute(data, BlockColumns, cancellationToken);
                lock (waveCache)
                {
                    if (master && ++mastersCached > 16)
                    {
                        waveCache.Clear();   // the masters are big: a long Live session starts again instead of growing
                        mastersCached = 1;
                    }

                    if (waveCache.Count > 1024) waveCache.Clear();   // a long session: start again instead of growing
                    waveCache[source.DataId] = peaks;
                }
            }

            if (peaks is not null) result[source.Block] = peaks;
        }

        return result;
    }

    private readonly Dictionary<string, MasterMeasure> measureCache = new(StringComparer.Ordinal);

    /// <summary>Drops what is kept in memory of takes (waveforms, controls, measures): after a clean-up a removed take is not shown from memory.</summary>
    internal void ForgetTakesInMemory()
    {
        lock (waveCache) waveCache.Clear();
        lock (controlCache) controlCache.Clear();
        lock (measureCache) measureCache.Clear();
        lock (fineCache) fineCache.Clear();
        lock (envelopeCache) envelopeCache.Clear();
    }

    /// <summary>Gets how many takes have something kept in memory (waveforms, controls, measures, fine waveforms), for tests.</summary>
    internal int TakesInMemory
    {
        get
        {
            int n;
            lock (waveCache) n = waveCache.Count;
            lock (controlCache) n += controlCache.Count;
            lock (measureCache) n += measureCache.Count;
            lock (fineCache) n += fineCache.Count;
            lock (envelopeCache) n += envelopeCache.Count;
            return n;
        }
    }

    /// <summary>Measures the master of a built song (loudness and highest sample), off the UI thread; one measure per take is kept.</summary>
    /// <param name="sources">The wave sources of the build: the one without a block name is the master.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The measurement, or null when the build has no master source.</returns>
    public MasterMeasure? MasterMeasureFor(IReadOnlyList<WaveSource> sources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        WaveSource? master = sources.FirstOrDefault(s => s.Block.Length == 0);
        if (master is null) return null;
        lock (measureCache)
        {
            if (measureCache.TryGetValue(master.DataId, out MasterMeasure? known)) return known;
        }

        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        using Stream data = bank.OpenDataSeekable(master.DataId, CreateScratch, cancellationToken);
        MasterMeasure measured = MasterMeasure.Measure(data, cancellationToken);
        lock (measureCache)
        {
            if (measureCache.Count > 16) measureCache.Clear();
            measureCache[master.DataId] = measured;
        }

        return measured;
    }

    private readonly Dictionary<string, float[]> envelopeCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the level envelope of each lane of a built song (the song's takes stay in the take bank; this opens it again). A song has a lane for almost every block and each is
    /// as long as the song, so a few are read beside each other, a take that was read before comes from memory, and each lane is given as soon as it is there.
    /// </summary>
    /// <param name="lanes">The lanes of <see cref="BuildOutcome.Lanes"/>, the ones that are in view first.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="each">Gets each lane when it is read, on the thread that read it; null for none.</param>
    /// <returns>The peaks per (mixer, lane).</returns>
    public Dictionary<(string Mixer, int Index), float[]> LaneEnvelopes(
        IReadOnlyList<LaneSource> lanes, CancellationToken cancellationToken, Action<LaneSource, float[]>? each = null)
    {
        ArgumentNullException.ThrowIfNull(lanes);
        Dictionary<(string, int), float[]> result = [];
        ParallelOptions beside = new() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4) };
        try
        {
            Parallel.ForEach(Partitioner.Create(lanes, EnumerablePartitionerOptions.NoBuffering), beside, lane =>
            {
                float[]? envelope;
                lock (envelopeCache) envelopeCache.TryGetValue(lane.DataId, out envelope);
                if (envelope is null)
                {
                    using Stream data = Takebank.Open(Fs, Clock, ProjectRoot).OpenDataSeekable(lane.DataId, CreateScratch, cancellationToken);
                    envelope = LaneLevels.Envelope(data, cancellationToken);
                    lock (envelopeCache)
                    {
                        if (envelopeCache.Count > 1024) envelopeCache.Clear();   // a long session: start again instead of growing
                        if (!envelopeCache.TryAdd(lane.DataId, envelope)) envelope = envelopeCache[lane.DataId];   // another lane with the same take was first
                    }
                }

                envelope = LaneLevels.InSong(envelope, lane.Start);
                lock (result) result[(lane.Mixer, lane.Index)] = envelope;
                each?.Invoke(lane, envelope);
            });
        }
        catch (AggregateException ex) when (ex.InnerException is { } first)
        {
            ExceptionDispatchInfo.Throw(first);   // the callers know the faults of a read by their own type
        }

        return result;
    }

    private static Stream CreateScratch()
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-studio-" + Guid.NewGuid().ToString("N") + ".tmp");
        return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.DeleteOnClose);
    }
    /// <inheritdoc/>
    public void Dispose()
    {
        _ = Redux.DisposeAsync();   // writes what is queued in the background; the window flushes first when it closes (FlushRedux)
        DisposePlugins();
        DisposeFingerprints();
        buildLifetime.Dispose();
    }

    // after the last build of a closed session: the gate goes, and the takes its builds kept as input (another session of the same folder only reads them again)
    private sealed class BuildEnd(StudioSession session) : IDisposable
    {
        public void Dispose()
        {
            session.buildGate.Dispose();
            if (session.revision is null) BuildEngine.DropProjectInputs(session.ProjectRoot);
        }
    }

    /// <summary>Waits (for at most the time given) until everything Redux has queued is written: the window calls it when it closes.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>True when nothing is pending.</returns>
    public bool FlushRedux(TimeSpan timeout) => Task.Run(() => Redux.FlushAsync(timeout)).GetAwaiter().GetResult();

    private static readonly string StarterSong = "composition \"first\" { " + Ample.Language.AmpleVersions.Stated
        + "  tempo 100  master-seed 1 }\n\nsequencer sq at 1 for 4 {\n  lanes lane1=lead\n  sequence {\n"
        + "    sequencer 1\n    channel lead notes wave=triangle vol=-8\n    pattern a bars=2\n      lead 1:0:1:60:96 1:1:1:64:96 1:2:2:67:96 2:0:2:72:96\n"
        + "    playlist\n      clip a track=1 at=1 for=4\n  }\n}\n\nmixer mix {\n  from sq.lane1 -> audio1\n}\n";
}

/// <summary>The result of a build: the master audio (WAV) or null, and a line for the log.</summary>
/// <param name="Audio">A seekable WAV stream owned by the caller, or null when nothing was built.</param>
/// <param name="Message">What happened, for the log.</param>
/// <param name="ClockAt">The clock the build read (what "bake clock values" writes into the source), or null.</param>
public sealed record BuildOutcome(Stream? Audio, string Message, IReadOnlyList<LaneSource>? Lanes = null,
    IReadOnlyList<WaveSource>? Waves = null, DateTime? ClockAt = null, IReadOnlyList<LogEvent>? Observations = null, string? MasterTakeId = null,
    string? MixTakeId = null, int CeilingCentiDb = -100, bool TruePeak = false);

/// <summary>The sound of the built takes of a song (O3): what the sound check found, the master levels, and how many blocks have no take yet.</summary>
public sealed record SoundCheckResult(bool Ok, string Message, IReadOnlyList<SoundFinding> Findings, MasterLevels? Master, int NotBuilt);

/// <summary>A component the Toolbox can add: its name as a block type, its title and description, where it comes from, and the import path to write first (or null).</summary>
public sealed record ComponentEntry(string Name, string Title, string Description, string Source, string? ImportPath, bool BuiltIn, string? Version = null);
