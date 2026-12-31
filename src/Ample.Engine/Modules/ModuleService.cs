using System.Text;
using Ample.Core.Abstractions;
using Ample.Engine.Library;
using Ample.Language;
using Ample.Storage.Library;
using Ample.Storage.Projects;

namespace Ample.Engine.Modules;

/// <summary>Finds module files (project <c>modules/</c> folder first, then the library's linked folders and packs), expands the <c>use</c> statements of songs and keeps the versions and hashes in <c>ample.lock</c>.</summary>
/// <param name="projectRoot">The project folder.</param>
/// <param name="library">The user's library, or null when there is none.</param>
/// <param name="projectId">The project id (for project-scoped linked folders), or null.</param>
public sealed partial class ModuleService(string projectRoot, Func<Ample.Storage.Library.Library?> library, string? projectId = null) : IDisposable
{
    private Ample.Storage.Library.Library? opened;

    /// <summary>Component files as a proposal would leave them, by relative path: a text is the proposed content (a file the proposal adds or changes), null says the proposal deletes it.
    /// Used to check a proposal against its own file set instead of the project as it is now (issue 201).</summary>
    public IReadOnlyDictionary<string, string?>? Overlay { get; init; }

    /// <summary>The real project when this folder is a proposal that holds only some of its files: the check of a tracker finds its samples and modules there.</summary>
    public string? FilesBehind { get; init; }

    /// <summary>Gets or sets the files of a saved state of the project (a revision of its history), by relative path, or null for the project as it is. With a state
    /// every text of the project comes from it: a file that is not in the state is not found, however the project folder looks now (issue 150).</summary>
    public IReadOnlyDictionary<string, string>? SavedState { get; set; }

    // a file the library found in the project folder as it is now, which a saved state does not have
    private bool InProjectNow(Resolution found)
    {
        if (SavedState is null || found.FullPath is null) return false;
        string relative = Path.GetRelativePath(projectRoot, found.FullPath);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    // a text of the project folder itself (not of a library): from the saved state when there is one, else from the disk; null when it is not there
    private string? ProjectText(string relative, string full) =>
        SavedState is { } state ? state.GetValueOrDefault(relative.Replace('\\', '/')) : File.Exists(full) && Ample.Audio.IO.PlainFile.Is(full) ? File.ReadAllText(full) : null;

    /// <summary>The readers of unsaved text, by full project folder: a host that keeps working copies of files (the studio server) puts one here, and a module or a component file that has unsaved changes is read from it instead of from the disk (plan/editor-tabs.md, part 1).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<string, string?>> WorkingTextReaders = new(StringComparer.OrdinalIgnoreCase);

    private string? Working(string relative) => WorkingTextReaders.TryGetValue(Path.GetFullPath(projectRoot), out Func<string, string?>? read) ? read(relative.Replace('\\', '/')) : null;

    /// <summary>Creates a service that opens the user's library (AMPLE_HOME or the default folder) only when a module is not in the project, and closes it with the service.
    /// The project layers come from the project file as it is saved.</summary>
    public static ModuleService WithUserLibrary(string projectRoot, IClock clock) => WithUserLibrary(projectRoot, clock, ProjectSettingsAt(projectRoot));

    /// <summary>The same for the folder of a proposal that holds only some files of its project.</summary>
    /// <param name="projectRoot">The folder of the proposal.</param>
    /// <param name="clock">The clock of the library.</param>
    /// <param name="filesBehind">The real project behind it (<see cref="FilesBehind"/>), or null.</param>
    /// <returns>The service; dispose it to close the library it opened.</returns>
    public static ModuleService WithUserLibrary(string projectRoot, IClock clock, string? filesBehind) =>
        WithUserLibrary(projectRoot, clock, ProjectSettingsAt(projectRoot), filesBehind);

    /// <summary>The same, with the project settings given by the host (a language server that keeps the last readable ones).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="clock">The clock of the library.</param>
    /// <param name="settings">The settings of the project, or null for no project layer.</param>
    /// <param name="filesBehind">The real project behind a proposal (<see cref="FilesBehind"/>), or null.</param>
    /// <returns>The service; dispose it to close the library it opened.</returns>
    public static ModuleService WithUserLibrary(string projectRoot, IClock clock, ProjectSettings? settings, string? filesBehind = null)
    {
        ModuleService? self = null;
        self = ForProject(projectRoot, () => self!.opened ??= Ample.Storage.Library.Library.Open(Ample.Storage.Library.Library.DefaultHome(), clock), null, settings, filesBehind: filesBehind);
        return self;
    }

    /// <summary>
    /// Creates the service of a project with its settings: the one place where the settings of a project become the layers of a parse (capabilities, limits,
    /// experimental, strict, observation). The host says which settings: the saved ones, or the live ones of an open project.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="library">Gives the user's library, or null when there is none.</param>
    /// <param name="projectId">The project id (for project-scoped linked folders), or null.</param>
    /// <param name="settings">The settings of the project, or null for no project layer.</param>
    /// <param name="experimentalAllowed">False on a hosted server that does not let a project switch on experimental features.</param>
    /// <param name="observationSession">The session layer of the observation options, or null.</param>
    /// <param name="overlay">Files that are read instead of those of the project (a proposal of the assistant), or null.</param>
    /// <param name="filesBehind">The real project when the folder is a proposal with only some of its files (<see cref="FilesBehind"/>), or null.</param>
    /// <returns>The service.</returns>
    public static ModuleService ForProject(
        string projectRoot,
        Func<Ample.Storage.Library.Library?> library,
        string? projectId,
        ProjectSettings? settings,
        bool experimentalAllowed = true,
        IReadOnlyDictionary<string, string>? observationSession = null,
        IReadOnlyDictionary<string, string?>? overlay = null,
        string? filesBehind = null) => new(projectRoot, library, projectId)
        {
            FilesBehind = filesBehind,
            Overlay = overlay,
            ObservationSession = observationSession,
            ObservationProject = settings?.Observation ?? new Dictionary<string, string>(StringComparer.Ordinal),
            ProjectCapabilities = settings?.Capabilities,
            ProjectLimits = settings?.Limits,
            ProjectExperimental = experimentalAllowed ? settings?.Experimental : [],
            ProjectStrict = settings?.Strict ?? false,
        };

    /// <summary>Creates the service that reads a song another song of the project imports: with the project layers the importing song was read with, so an import
    /// never gets a capability or a limit that the project refuses to the song itself; with the modules of the project only. What the importing song says in its own
    /// <c>settings</c> does not count: the imported song has its own.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="layers">The layers of the importing song (<see cref="AmpleDocument.ProjectLayers"/>).</param>
    /// <returns>The service.</returns>
    public static ModuleService ForImportedSong(string projectRoot, ProjectLayers? layers) => new(projectRoot, (Ample.Storage.Library.Library?)null)
    {
        ProjectCapabilities = layers?.Capabilities,
        ProjectLimits = layers?.Limits,
        ProjectExperimental = layers?.Experimental,
        ProjectStrict = layers?.Strict ?? false,
        ObservationProject = Values(layers?.Observation is { Count: > 0 } defaults ? defaults[^1] : null),
        ObservationSession = Values(layers?.Session),
    };

    private static Dictionary<string, string> Values(ConfigLayerInput? layer) =>
        layer is null ? new(StringComparer.Ordinal) : layer.Values.ToDictionary(p => p.Key, p => p.Value.Value, StringComparer.Ordinal);

    /// <summary>Whether the project file in a folder asks for strict checks (<c>"strict": true</c>); false without a readable project file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    public static bool ProjectStrictAt(string projectRoot) => ProjectSettingsAt(projectRoot)?.Strict ?? false;

    /// <summary>Whether the project in a folder plays live plugins in Safe mode (<c>"safePluginMode": true</c>); false (the adaptive lead) without a readable project file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    public static bool ProjectSafePluginModeAt(string projectRoot) => projectRoot.Length > 0 && (ProjectSettingsAt(projectRoot)?.SafePluginMode ?? false);

    /// <summary>How the keys play a plugin of the song in the project in a folder; shared without a readable project file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>A value of <see cref="ProjectPluginKeys"/>.</returns>
    public static string ProjectPluginKeysAt(string projectRoot) => projectRoot.Length > 0 ? ProjectSettingsAt(projectRoot)?.PluginKeys ?? ProjectPluginKeys.Shared : ProjectPluginKeys.Shared;

    /// <summary>The look of the editors' buttons of the project in a folder (<c>settings.look</c>); the default when there is no project file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>A name of <see cref="ProjectLooks.All"/>.</returns>
    public static string ProjectLookAt(string projectRoot) => ProjectSettingsAt(projectRoot)?.Look ?? ProjectLooks.Default;

    /// <summary>The settings of the project file in a folder, or null when there is none or it cannot be read (then no project layer applies, as before).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The settings.</returns>
    public static ProjectSettings? ProjectSettingsAt(string projectRoot)
    {
        string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        try
        {
            return File.Exists(file) ? ProjectFile.Load(file).Settings : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => opened?.Dispose();

    /// <summary>Creates the service with a library that is already open (or none).</summary>
    public ModuleService(string projectRoot, Ample.Storage.Library.Library? library, string? projectId = null)
        : this(projectRoot, () => library, projectId)
    {
    }

    /// <summary>The extension of a module file.</summary>
    public const string Extension = ".module";

    /// <summary>Finds the file of a module; null when there is none.</summary>
    public ModuleSource? Find(string name)
    {
        if (SavedState is { } state && (state.GetValueOrDefault("modules/" + name + Extension) ?? state.GetValueOrDefault(name + Extension)) is { } saved)
        {
            return new ModuleSource(name, saved, "project");
        }

        string? path = FindPath(name, out string origin);
        return path is null ? null : new ModuleSource(name, Working(Path.GetRelativePath(projectRoot, path)) ?? File.ReadAllText(path), origin);
    }

    /// <summary>The file a module is read from (as <see cref="Find"/> finds it), for a host that packs or shows it.</summary>
    /// <param name="name">The module name as written in the song.</param>
    /// <returns>The full path, or null when there is none.</returns>
    public string? ModuleFile(string name) => FindPath(name, out _);

    /// <summary>The file a component import is read from (as <see cref="ReadComponentFile"/> finds it), for a host that packs or shows it.</summary>
    /// <param name="target">The name as written in the import.</param>
    /// <returns>The full path, or null when there is none or the component ships with AMPLE.</returns>
    public string? ComponentFile(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal)) return null;
        foreach (string candidate in ComponentPlaces(target))
        {
            try
            {
                if (Ample.Audio.Engine.EngineFiles.Resolve(projectRoot, candidate) is var full && File.Exists(full)) return full;
            }
            catch (AmpleException)
            {
                return null;   // as the build: a name that leads out of the project is not looked for elsewhere
            }
        }

        return library() is { } lib ? ComponentPlaces(target).Select(c => LibraryComponent(lib, c)).FirstOrDefault(f => f is not null) : null;
    }

    private static string[] ComponentPlaces(string target)
    {
        string name = target.EndsWith(ComponentExtension, StringComparison.OrdinalIgnoreCase) ? target : target + ComponentExtension;
        return [name, "components/" + name, "modules/" + name, "templates/" + name];
    }

    private string? LibraryComponent(Ample.Storage.Library.Library lib, string candidate)
    {
        Resolution r = lib.Resolve(new AssetRef(candidate), projectRoot, projectId);
        bool there = !InProjectNow(r) && r.Status is ("found" or "changed") && r.FullPath is not null;
        return there && r.FullPath!.EndsWith(ComponentExtension, StringComparison.OrdinalIgnoreCase) ? r.FullPath : null;
    }

    /// <summary>The extension of a file of components.</summary>
    public const string ComponentExtension = ".amplec";

    private static readonly System.Text.RegularExpressions.Regex MayHaveComponents = new(@"^(?:component|import|embedded\s+module)\s", System.Text.RegularExpressions.RegexOptions.Multiline, TimeSpan.FromSeconds(1));

    /// <summary>The text of a file of components that an <c>import</c> names (the project, then its <c>components/</c>, <c>modules/</c> and <c>templates/</c> folders, then the library), or null.</summary>
    /// <param name="target">The name as written in the import (with or without the extension).</param>
    /// <exception cref="IOException">It is there and cannot be read; the message says why, for the import line (<see cref="ComponentRegistry"/>).</exception>
    public string? ReadComponentFile(string target)
    {
        // the folder can be the project of somebody else (a paste from another project reads the song of the copy with its components): only a plain file is
        // opened, and none larger than a project text file may be (security finding 288). A file that is there and cannot be read is not called absent
        static string? ComponentText(string full) =>
            Ample.Audio.IO.ProjectPath.ReadImportText(full, Ample.Audio.IO.ProjectPath.MaxTextBytes, out string? why) ?? (why is null ? null : throw new IOException(why));

        if (SavedState is not null && ReadComponentFileFrom(target, SavedState) is { } saved) return saved;
        if (target.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal)) return BuiltInComponents.Read(target);   // a component that ships with AMPLE
        foreach (string candidate in ComponentPlaces(target))
        {
            if (SavedState is not null) break;   // the project folder is not that state; only the library is left
            try
            {
                if (Overlay is not null && Overlay.TryGetValue(candidate, out string? proposed))
                {
                    if (proposed is not null)
                    {
                        return proposed;
                    }

                    continue;   // the proposal deletes this file
                }

                string full = Ample.Audio.Engine.EngineFiles.Resolve(projectRoot, candidate);
                if (Working(candidate) is { } working) return working;   // the unsaved text of an open file
                if (File.Exists(full)) return ComponentText(full);
            }
            catch (AmpleException)
            {
                return null;
            }
        }

        Ample.Storage.Library.Library? lib = library();
        if (lib is null) return null;
        foreach (string candidate in ComponentPlaces(target))
        {
            if (Overlay is not null && Overlay.ContainsKey(candidate))
            {
                continue;   // the proposal deletes it: the library must not find the project file again
            }

            if (LibraryComponent(lib, candidate) is { } found) return ComponentText(found);   // the same bound: a library folder can hold files of somebody else
        }

        return null;
    }

    /// <summary>The text of a file of components that an <c>import</c> names, read from the files of a saved state (a revision of the history).
    /// Nothing is read from the project folder: what is not in the state is not found (issue 150).</summary>
    /// <param name="target">The name as written in the import (with or without the extension).</param>
    /// <param name="files">The files of the state by relative path.</param>
    public static string? ReadComponentFileFrom(string target, IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(files);
        if (target.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal))
        {
            return BuiltInComponents.Read(target);   // a component that ships with AMPLE is the same in every state
        }

        foreach (string candidate in ComponentPlaces(target))
        {
            if (files.TryGetValue(candidate.Replace('\\', '/'), out string? text))
            {
                return text;
            }
        }

        return null;
    }

    /// <summary>The components a song can see: its own, and what its imports bring, with the problems of putting them together (conflicts, missing files, cycles).</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The visible components; empty when the song neither declares nor imports any.</returns>
    public ComponentRegistryResult Components(string songText, SpecData spec) =>
        MayHaveComponents.IsMatch(songText) || BuiltInComponents.MentionedIn(songText) ? ComponentRegistry.Resolve(songText, "song", ReadComponentFile, spec) : new ComponentRegistryResult([], [], []);

    /// <summary>Expands the modules of a song text and the instances of its components.</summary>
    public ExpandedSong Expand(string songText, SpecData spec)
    {
        ComponentRegistryResult registry = Components(songText, spec);
        ExpandedSong plain = ModuleExpander.Expand(songText, spec, Find, registry.Sources, SessionLayer(), ProjectLayer());
        ExpandedSong expanded = LatencyCompensation.Apply(plain, spec);
        if (!string.Equals(expanded.Text, plain.Text, StringComparison.Ordinal)) expanded = expanded with { Text = AmpleMigration.RenamePorts(expanded.Text, spec) };   // the compensation writes the internal port name too
        if (registry.Issues.Count == 0) return expanded;
        return expanded with { Diagnostics = [.. expanded.Diagnostics, .. registry.Issues.Select(i => new ModuleDiagnostic(i.Code, i.Message, i.Line, i.File, i.Severity))] };
    }

    /// <summary>The options that make the editors know the components of a song (imported ones included): the host adds them to the options of a parse.</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The components to give <see cref="ParseOptions.Components"/>, and the problems.</returns>
    public (IReadOnlyList<ComponentDefinition> Components, IReadOnlyList<Diagnostic> Issues) ComponentsForEditors(string songText, SpecData spec) => ComponentsForEditors(songText, spec, Components(songText, spec));

    /// <summary>The same, for a project that is not on disk: the files are given by a reader (a Lite project that the browser keeps).</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="read">Reads a project file by its relative path, or gives null.</param>
    /// <returns>The components to give <see cref="ParseOptions.Components"/>, and the problems.</returns>
    public static (IReadOnlyList<ComponentDefinition> Components, IReadOnlyList<Diagnostic> Issues) ComponentsForEditors(string songText, SpecData spec, Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(songText);
        ArgumentNullException.ThrowIfNull(read);
        return ComponentsForEditors(songText, spec, MayHaveComponents.IsMatch(songText) || BuiltInComponents.MentionedIn(songText) ? ComponentRegistry.Resolve(songText, "song", t => read(t), spec) : new ComponentRegistryResult([], [], []));
    }

    internal static (IReadOnlyList<ComponentDefinition> Components, IReadOnlyList<Diagnostic> Issues) ComponentsForEditors(string songText, SpecData spec, ComponentRegistryResult registry)
    {
        string[] lines = songText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int ImportLine(string file) => Math.Max(0, Array.FindIndex(lines, l => l.TrimStart().StartsWith("import", StringComparison.Ordinal) && l.Contains(file, StringComparison.Ordinal)));
        List<Diagnostic> issues = [];
        foreach (RegistryIssue i in registry.Issues)
        {
            // a problem inside an imported file is shown at the import line of the song that brought it
            int line = i.File is null ? i.Line : ImportLine(i.File);
            string message = i.File is null ? i.Message : $"In {i.File}: {i.Message}";
            issues.Add(new Diagnostic(i.Code, i.Severity, line + 1, 1, Math.Max(2, lines.ElementAtOrDefault(line)?.TrimEnd().Length ?? 1) + 1, message, string.Empty, null, null));
        }

        return (registry.Visible, issues);
    }

    /// <summary>
    /// Parses a song for building: every <c>use</c> is expanded into its blocks (see <see cref="ModuleExpander"/>). The diagnostics of the
    /// expanded text are moved to the line of the <c>use</c> they come from, module problems are added, and a module that differs from
    /// the one pinned in <c>ample.lock</c> is a warning (AMP5328). A song without <c>use</c> is parsed as it is.
    /// </summary>
    public AmpleDocument ParseExpanded(string text, SpecData spec) => ParseExpanded(text, spec, CancellationToken.None);

    /// <summary>The same for a check that may be overtaken by a newer one.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="token">Ends the parse with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The document.</returns>
    public AmpleDocument ParseExpanded(string text, SpecData spec, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // the notes of a note pipeline replace the expression in the blocks the build sees (the text of the song is not touched)
        ExpandedSong expanded = Expand(text, spec);
        if (expanded.Used.Count == 0 && expanded.Diagnostics.Count == 0 && expanded.Components is not { Count: > 0 } && ReferenceEquals(expanded.Text, text))
        {
            ParseOptions plain = BuildOptions(spec);
            plain.Cancel = token;
            return Parser.Parse(text, spec, plain);
        }

        ParseOptions buildOptions = BuildOptions(spec);
        buildOptions.Cancel = token;
        buildOptions.InstanceDirectives = expanded.Directives;
        buildOptions.BlockVersions = expanded.BlockVersions;
        buildOptions.ObservationHelperSites = expanded.ObservationHelperSites;
        buildOptions.DeferCheckDirectives = true;   // applied below, on the lines of the song, once every diagnostic is there
        AmpleDocument x = Parser.Parse(expanded.Text, spec, buildOptions);
        List<Diagnostic> all = [];
        foreach (Diagnostic d in x.Diagnostics)
        {
            int index = Math.Clamp(d.Line - 1, 0, Math.Max(0, expanded.LineOrigin.Count - 1));
            int origin = expanded.LineOrigin.Count == 0 ? 0 : expanded.LineOrigin[index];
            bool generated = origin != index;
            all.Add(generated ? d with { Line = origin + 1, Col = 1, EndCol = 2, Message = (expanded.Components is { Count: > 0 } ? "In a module or component: " : "In a module: ") + d.Message, Fix = null, Related = null } : d with { Fix = null, Related = null });
        }

        all.AddRange(expanded.Diagnostics.Select(m => new Diagnostic(m.Code, m.Severity, m.Line + 1, 1, 2, m.Message, string.Empty, null, null)));
        all.AddRange(ComponentNotes(expanded));
        string lockFile = System.IO.Path.Combine(projectRoot, Ample.Engine.Library.LockFile.FileName);
        if (ProjectText(Ample.Engine.Library.LockFile.FileName, lockFile) is { } locked)
        {
            try
            {
                IReadOnlyList<LockEntry> pinned = Ample.Engine.Library.LockFile.Parse(locked).Where(e => e.Section == "module").ToList();
                foreach (ModuleUsage u in expanded.Used)
                {
                    LockEntry? pin = pinned.FirstOrDefault(p => p.Name == u.Name);
                    if (pin is not null && pin.Hash != u.Hash)
                    {
                        all.Add(new Diagnostic("AMP5328", Severity.Warning, 1, 1, 2, $"Module \"{u.Name}\" has changed since it was pinned in ample.lock. Review it, then run 'ample lock update'.", string.Empty, null, null));
                    }
                }
            }
            catch (AmpleException)
            {
                // A damaged lock file is reported by the lock commands.
            }
        }

        return new AmpleDocument
        {
            Text = text,
            Lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')],
            Project = x.Project,
            Features = x.Features,
            Assist = x.Assist,
            Lint = x.Lint,
            Blocks = x.Blocks,
            Layout = x.Layout,
            Settings = x.Settings,
            SettingsLine = x.SettingsLine,
            ProjectLayers = x.ProjectLayers,
            CapabilityPolicy = x.CapabilityPolicy,
            CapabilitySettings = x.CapabilitySettings,
            Capabilities = x.Capabilities,
            Limits = x.Limits,
            Observations = [.. x.Observations, .. expanded.Observations.Select((e, i) => e with { Seq = x.Observations.Count + i + 1 })],
            Diagnostics = CheckDirectives.Apply(
                [.. all.Select((d, i) => (d, i)).OrderBy(p => p.d.Line).ThenBy(p => p.d.Col).ThenBy(p => p.i).Select(p => p.d)],
                text,
                x.Project?.Strict ?? ProjectStrict,
                spec,
                x.Lint),
        };
    }

    /// <summary>
    /// The pins a song should get the first time it uses components (requirement R-A: the first use pins, a later change is AMP2203): the whole lock with the missing component entries added, or null when every component is pinned already.
    /// The host writes it (through the command bus, so that it is journaled).
    /// </summary>
    /// <param name="expanded">The expanded song.</param>
    /// <returns>The text of the new lock file, or null when there is nothing to add.</returns>
    public string? LockWithNewComponents(ExpandedSong expanded)
    {
        IReadOnlyList<LockEntry> added = MissingComponentPins(expanded);
        if (added.Count == 0) return null;
        return Ample.Engine.Library.LockFile.Serialize([.. ReadLock(), .. added]);
    }

    /// <summary>
    /// The component entries a song would add to ample.lock (id@version with the semantic hash), without writing anything: what the next normal build pins.
    /// A Live Preview build reports them instead of pinning (plan/live-preview 6.3). A damaged lock file throws AMP5296, as for the pin itself.
    /// </summary>
    /// <param name="expanded">The expanded song.</param>
    /// <returns>The missing entries; empty when every component is pinned or the song uses none.</returns>
    public IReadOnlyList<LockEntry> MissingComponentPins(ExpandedSong expanded)
    {
        ArgumentNullException.ThrowIfNull(expanded);
        if (expanded.Components is not { Count: > 0 } used) return [];
        List<LockEntry> entries = ReadLock();
        IEnumerable<ModuleUsage> usages = used.Select(c => new ModuleUsage(ExpandedSong.ComponentPrefix + c.Id, c.Version, c.Semantic, c.Origin, 0));
        return [.. Pins(usages).Where(p => !entries.Any(e => e.Section == "component" && e.Id == p.Id))];
    }

    private List<LockEntry> ReadLock()
    {
        string lockFile = System.IO.Path.Combine(projectRoot, Ample.Engine.Library.LockFile.FileName);
        return File.Exists(lockFile) ? [.. Ample.Engine.Library.LockFile.Parse(File.ReadAllText(lockFile))] : [];
    }

    /// <summary>What the song should know about the components it used (requirement R-A): a component whose code changed since it was pinned (AMP2203), a seal that no longer matches (AMP2210), an unsealed one (AMP2211) and a deprecated version (AMP2220).</summary>
    private List<Diagnostic> ComponentNotes(ExpandedSong expanded)
    {
        List<Diagnostic> notes = [];
        if (expanded.Components is not { Count: > 0 } used) return notes;
        IReadOnlyList<LockEntry> pinned = [];
        string lockFile = System.IO.Path.Combine(projectRoot, Ample.Engine.Library.LockFile.FileName);
        if (ProjectText(Ample.Engine.Library.LockFile.FileName, lockFile) is { } locked)
        {
            try
            {
                pinned = [.. Ample.Engine.Library.LockFile.Parse(locked).Where(e => e.Section == "component")];
            }
            catch (AmpleException)
            {
                // A damaged lock file is reported by the lock commands.
            }
        }

        foreach (ComponentUsage u in used)
        {
            int line = u.Line + 1;
            LockEntry? pin = pinned.FirstOrDefault(p => p.Id == $"{u.Id}@{u.Version}");
            if (pin is not null && pin.Hash != u.Semantic)
                notes.Add(new Diagnostic("AMP2203", Severity.Warning, line, 1, 2, $"The component {u.Name} {u.Version} has changed since it was pinned in ample.lock (semantic hash {ComponentHashing.Abbreviate(pin.Hash)} is now {ComponentHashing.Abbreviate(u.Semantic)}): the song may sound different. Review it, then accept the change (ample lock update).", "A sealed version cannot change; this component is not sealed, or its seal is void.", null, null));
            if (u.Signature is not null && u.PublicKey is not null && u.Seal == SealState.Valid && !Ample.Storage.Security.SigningKeys.Verify(u.PublicKey, Encoding.UTF8.GetBytes(u.Payload), u.Signature))
                notes.Add(new Diagnostic("AMP2210", Severity.Warning, line, 1, 2, $"The signature of {u.Name} {u.Version} does not match its content: it was not made by the key it names, or the content was changed.", "Do not trust it; ask the author for a fresh version.", null, null));
            if (u.Seal == SealState.Invalid) notes.Add(new Diagnostic("AMP2210", Severity.Warning, line, 1, 2, $"The seal of {u.Name} {u.Version} does not match: {u.SealReason}", "It counts as unsealed until it is sealed again.", null, null));
            else if (u.Seal == SealState.Valid && u.SealReason.Length > 0)
            {
                string legacy = $"The component {u.Name} {u.Version} is {u.SealReason}";
                notes.Add(new Diagnostic("AMP2210", Severity.Info, line, 1, 2, legacy, "The seal still holds for everything else it covers.", null, null));
            }
            else if (u.Seal == SealState.Unsealed && !u.Id.StartsWith(BuiltInComponents.IdPrefix, StringComparison.Ordinal)) notes.Add(new Diagnostic("AMP2211", Severity.Info, line, 1, 2, $"The component {u.Name} {u.Version} is not sealed: it builds, but it is a development version and nothing about it is trusted.", "Seal a version to make it immutable.", null, null));
            if (u.Deprecated is not null) notes.Add(new Diagnostic("AMP2220", Severity.Warning, line, 1, 2, $"The component {u.Name} {u.Version} is deprecated" + (u.Deprecated.Length > 0 ? ": " + u.Deprecated : "."), string.Empty, null, null));
        }

        return notes;
    }

    /// <summary>The notes of a midi block (a project MIDI file, one track or all) for a note pipeline: start and length in micro-beats, rounded half up; the tempo map does not matter because beats are quarter notes.</summary>
    public PipeValue? ReadMidiNotes(BlockNode block)
    {
        try
        {
            string? full = Ample.Audio.Engine.BuiltInRenderers.MidiFile(projectRoot, block);
            if (full is null) return null;
            Ample.Audio.Midi.SmfFile file = Ample.Audio.Midi.SmfReader.Parse(Ample.Audio.Engine.BuiltInRenderers.ReadMidiFile(full), Ample.Audio.Midi.SmfLimits.Standard);
            string selected = block.Parameters.FirstOrDefault(p => p.Name == "track")?.Value.Trim('"') ?? "all";
            int[] tracks = selected == "all" || selected.Length == 0 ? [.. Enumerable.Range(0, file.Tracks.Count)] : int.TryParse(selected, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int one) && one < file.Tracks.Count ? [one] : [];
            long ppq = file.TicksPerQuarter;
            List<PipeNote> events = [];
            foreach (int index in tracks)
            {
                foreach (Ample.Audio.Midi.MidiNoteSpan n in Ample.Audio.Midi.MidiNotePairer.Pair(file.Tracks[index], index).Notes)
                {
                    if (events.Count >= 100_000) break;
                    long at = ((n.StartTick * 2_000_000L) + ppq) / (2 * ppq), end = ((n.EndTick * 2_000_000L) + ppq) / (2 * ppq);
                    events.Add(new PipeNote(at, Math.Max(1, end - at), n.Pitch, Math.Clamp(n.Velocity, 1, 127), string.Empty, string.Empty));
                }
            }

            long last = events.Count == 0 ? 0 : events.Max(e => e.At + e.Len);
            return new PipeValue { Events = events, Span = Math.Max(1, (last + NotePipeline.Bar - 1) / NotePipeline.Bar) * NotePipeline.Bar };
        }
        catch (Exception e) when (e is AmpleException or IOException or Ample.Audio.Midi.SmfFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets or sets the session layer of the observation options (<c>logging.level</c>, <c>diagnostics.assertions</c> ...): a temporary override of the editor,
    /// the command line or an API call. It wins over the song and the instances, never changes the music, and is not written anywhere.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ObservationSession { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="ParseExpanded(string, SpecData)"/> also reads the values of the blocks as the build reads them, as the editor does.
    /// A build leaves it off: it says these at the block that fails and goes on with the others.</summary>
    public bool ReadsBlocks { get; set; }

    /// <summary>Gets or sets what earlier parses of the song made of its note pipelines (the host keeps one per session), or null for none.</summary>
    public NoteFlowCache? NoteFlowCache { get; set; }

    /// <summary>Gets or sets whether the parses check the migration fix they offer (<see cref="ParseOptions.MigrationCheck"/>); a host that checks it when it is chosen turns it off.</summary>
    public bool MigrationCheck { get; set; } = true;

    /// <summary>The session layer as the parser takes it (for a host that parses without expanding), or null when nothing is set.</summary>
    public ConfigLayerInput? SessionLayerInput => SessionLayer();

    /// <summary>Gets or sets the project defaults of the observation options (settings.observation of the project file): the layer under the song.</summary>
    public IReadOnlyDictionary<string, string> ObservationProject { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Gets or sets the capabilities of the project (settings.capabilities of the project file), or null when this service has no project layer. They are passed to each parse of this service and never shared.</summary>
    public IReadOnlyDictionary<string, string>? ProjectCapabilities { get; init; }

    /// <summary>Gets the <c>limits</c> of the project settings (plan instrument-depth D3), or null for the defaults.</summary>
    public IReadOnlyDictionary<string, string>? ProjectLimits { get; init; }

    /// <summary>Gets the experimental features the project switches on (project.json settings), or null.</summary>
    public IReadOnlyList<string>? ProjectExperimental { get; init; }

    /// <summary>Gets whether the project asks for strict checks (<c>"strict": true</c> in the project.json settings): every warning counts as an error.</summary>
    public bool ProjectStrict { get; init; }

    /// <summary>The project layer as the parser takes it, or null when the project sets nothing.</summary>
    public ConfigLayerInput? ProjectLayerInput => ProjectLayer();

    private ConfigLayerInput? ProjectLayer() => ObservationProject is not { Count: > 0 } project ? null
        : new ConfigLayerInput(new ConfigSource(ConfigLayer.Project, ".ample/project.json"), project.ToDictionary(p => p.Key, p => (p.Value, 0), StringComparer.Ordinal));

    private ConfigLayerInput? SessionLayer() => ObservationSession is not { Count: > 0 } session ? null
        : new ConfigLayerInput(new ConfigSource(ConfigLayer.Session, "session"), session.ToDictionary(p => p.Key, p => (p.Value, 0), StringComparer.Ordinal));

    /// <summary>The module files of a project's own <c>modules/</c> folder (name and path).</summary>
    public IReadOnlyList<(string Name, string Path)> ProjectModules()
    {
        string folder = System.IO.Path.Combine(projectRoot, "modules");
        return Directory.Exists(folder)
            ? [.. Ample.Audio.IO.LinkWalk.Files(folder, "*" + Extension)
                .Order(StringComparer.Ordinal).Select(f => (System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/')[..^Extension.Length], f))]
            : [];
    }

    /// <summary>The modules that songs use, as lock entries (hashed by content).</summary>
    public static IReadOnlyList<LockEntry> Pins(IEnumerable<ModuleUsage> used) =>
        [.. used.GroupBy(u => u.Name).Select(g => g.First()).Select(u => u.Name.StartsWith(ExpandedSong.ComponentPrefix, StringComparison.Ordinal) ? new LockEntry("component", $"{u.Name[ExpandedSong.ComponentPrefix.Length..]}@{u.Version}", u.Name[ExpandedSong.ComponentPrefix.Length..], u.Hash, 0, string.Empty) : new LockEntry("module", $"{u.Name}@{u.Version}", u.Name, u.Hash, u.Size, string.Empty))];

    /// <summary>Checks the pinned modules against the files now: ok, changed (AMP5328) or missing (AMP5320).</summary>
    public IReadOnlyList<LockCheck> VerifyPins(IEnumerable<LockEntry> pins)
    {
        List<LockCheck> checks = [];
        foreach (LockEntry e in pins.Where(p => p.Section == "module"))
        {
            ModuleSource? source = Find(e.Name);
            if (source is null)
            {
                checks.Add(new LockCheck(e, "missing", $"AMP5320: module '{e.Name}' is not in the project, its linked folders or the packs."));
                continue;
            }

            string hash = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(source.Text)));
            checks.Add(hash == e.Hash ? new LockCheck(e, "ok", string.Empty) : new LockCheck(e, "changed", $"AMP5328: module '{e.Name}' has changed since it was pinned. Review it, then run 'ample lock update'."));
        }

        return checks;
    }

    private string? FindPath(string name, out string origin)
    {
        origin = "project";
        foreach (string candidate in new[] { "modules/" + name + Extension, name + Extension })
        {
            if (SavedState is not null) break;   // looked up in the state before; the project folder is not that state
            try
            {
                string full = Ample.Audio.Engine.EngineFiles.Resolve(projectRoot, candidate);
                // a pipe or a device is no module: its open can wait for ever (security finding 288)
                if (File.Exists(full) && Ample.Audio.IO.PlainFile.Is(full))
                {
                    return full;
                }
            }
            catch (AmpleException)
            {
                return null;
            }
        }

        Ample.Storage.Library.Library? lib = library();
        if (lib is null)
        {
            return null;
        }

        foreach (string candidate in new[] { "modules/" + name, name })
        {
            Resolution r = lib.Resolve(new AssetRef(candidate), projectRoot, projectId);
            if (InProjectNow(r)) continue;
            if (r.Status is "found" or "changed" && r.FullPath is not null && r.FullPath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            {
                origin = r.Where ?? "library";
                return r.FullPath;
            }
        }

        return null;
    }
}
