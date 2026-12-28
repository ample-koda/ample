using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Engine.Modules;

/// <summary>
/// The one factory of the parse options of a project. Every host (the server, the native Studio, the command line, the language server, the playback host, the
/// metrics probe) takes its options here, so a layer of the project (a limit, a capability, strict ...) counts in all of them or in none. A new option of a
/// project goes into <see cref="ProjectOptions"/>; <c>ParseOptionsFactoryTests</c> fails on a host that makes its own.
/// </summary>
public sealed partial class ModuleService
{
    /// <summary>The options of the editor of a song: the project layers, the rules of the editors (<see cref="ParseOptions.Editor"/>), the checks of the files a
    /// block names, and the components the song can see with their problems.</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>New options; nothing in them is shared with another parse, and they stay usable after the service is disposed.</returns>
    public ParseOptions EditorOptions(string songText, SpecData spec)
    {
        ParseOptions options = ProjectOptions(ParseOptions.Editor);
        if (SavedState is null) options.SetShift = SetShifts.Resolver(projectRoot);   // a project folder that is no copy of a pack gets no migration word (SetTuning)
        if (SavedState is null) options.SequenceBends = SequencerBends.Resolver(projectRoot);   // a sequence file without a bent note over a bar line gets none either (TiedBends)
        if (SavedState is null) options.SfzOffsets = SfzOffsets.Resolver(projectRoot);   // nor a block whose SFZ file moves no key (SfzKeys)
        options.Preflight = FileChecks(options, spec);
        options.SongPreflight = CurveChecks(options);
        return WithComponents(options, ComponentsForEditors(songText, spec));
    }

    /// <summary>The same options for a song that imports files which are copied into the project after this parse: only their components are added, and only their
    /// "cannot be found" is left out.</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="coming">The components and their files. A component of the project itself goes before one with the same name and version.</param>
    /// <returns>New options.</returns>
    public ParseOptions EditorOptions(string songText, SpecData spec, ComingComponents coming)
    {
        ArgumentNullException.ThrowIfNull(songText);
        ArgumentNullException.ThrowIfNull(coming);
        ParseOptions options = EditorOptions(songText, spec);
        IReadOnlyList<ComponentDefinition> own = options.Components ?? [];
        HashSet<(string, string)> here = [.. own.Select(c => (c.Name, $"{c.Version}"))];
        options.Components = [.. own, .. coming.Components.Where(c => !here.Contains((c.Name, $"{c.Version}")))];
        string[] lines = songText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        bool Comes(Diagnostic d) => d.Code == "AMP2216" && lines.ElementAtOrDefault(d.Line - 1) is { } line && line.TrimStart().StartsWith("import", StringComparison.Ordinal)
            && coming.Files.Any(f => line.Contains(f, StringComparison.Ordinal));
        options.ExtraDiagnostics = [.. options.ExtraDiagnostics.Where(d => !Comes(d))];
        return options;
    }

    /// <summary>The options of the editor of a song whose files are given by a reader and that has no project settings (a Remix project that the browser keeps).</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="read">Reads a file of the project by its relative path, or gives null.</param>
    /// <returns>New options.</returns>
    public static ParseOptions EditorOptions(string songText, SpecData spec, Func<string, string?> read)
    {
        ParseOptions options = ParseOptions.Editor;
        options.ReadFile = read;
        return WithComponents(options, ComponentsForEditors(songText, spec, read));
    }

    /// <summary>The options of a song as it was in a saved state: the project layers of now, the files (and the component files) of that state. The files on disk
    /// are of another moment, so nothing that reads them (the checks of the files a block names, the tuning of a sample folder) takes part.</summary>
    /// <param name="songText">The song text of that state.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="files">The text files of that state, by relative path.</param>
    /// <returns>New options.</returns>
    public ParseOptions SnapshotOptions(string songText, SpecData spec, IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        ParseOptions options = ProjectOptions(ParseOptions.Editor);
        options.TrackerMusic = null;   // the music of a tracker file is read with ReadFile then, from that state
        options.ReadFile = relative => files.TryGetValue(relative.Replace('\\', '/'), out string? text) ? text : null;
        return WithComponents(options, ComponentsForEditors(songText, spec, target => ReadComponentFileFrom(target, files)));
    }

    /// <summary>The options of a song as it is written, read for something else than an editor: the project layers, the files and the components, without the rules
    /// of the editors and without the checks of the files a block names (a project on a remote server has only a mirror here, without most of its files).</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>New options.</returns>
    public ParseOptions WrittenOptions(string songText, SpecData spec) => WithComponents(ProjectOptions(new ParseOptions()), ComponentsForEditors(songText, spec));

    /// <summary>The options of the body of a module file: the project layers, and no composition line is asked.</summary>
    /// <returns>New options.</returns>
    public ParseOptions ModuleBodyOptions()
    {
        ParseOptions options = ProjectOptions(new ParseOptions());
        options.RequireProjectLine = false;
        return options;
    }

    /// <summary>The options of a component file (<c>.amplec</c>) checked on its own: the project layers, no composition line, and its imports read from the project
    /// (inside it only, each at most the size of a project text file).</summary>
    /// <returns>New options.</returns>
    public ParseOptions ComponentFileOptions()
    {
        ParseOptions options = ProjectOptions(ComponentFileOptions(ReadImport));
        options.ReadFile = ReadImport;
        return options;
    }

    /// <summary>The options of a component file whose imports are given by a reader and that has no project settings (a Remix project that the browser keeps).</summary>
    /// <param name="read">Reads a file of the project by its relative path, or gives null.</param>
    /// <returns>New options.</returns>
    public static ParseOptions ComponentFileOptions(Func<string, string?> read) => new() { RequireProjectLine = false, ComponentFile = true, ReadFile = read };

    /// <summary>The options that work out the notes of a pipeline outside a build (a bake, plain notes, the origins and the steps of the piano roll): the project
    /// layers, so a capability the project switches off is off there too, with the files and the MIDI files of the project.</summary>
    /// <returns>New options.</returns>
    public ParseOptions NoteOptions()
    {
        ParseOptions options = ProjectOptions(new ParseOptions());
        options.NoteLimit = NotePipeline.HardCap;
        options.MidiSource = ReadMidiNotes;
        return options;
    }

    /// <summary>The options that work out the notes of a pipeline of a song without project settings, whose files are given by a reader (a Remix project).</summary>
    /// <param name="read">Reads a file of the project by its relative path, or gives null.</param>
    /// <returns>New options.</returns>
    public static ParseOptions NoteOptions(Func<string, string?> read) => new() { ReadFile = read, NoteLimit = NotePipeline.HardCap };

    // a build: the notes of a pipeline replace the expression, with the limit of a build; ParseExpanded is the only way in
    private ParseOptions BuildOptions(SpecData spec)
    {
        ParseOptions options = ProjectOptions(new ParseOptions());
        options.NoteFlowCache = NoteFlowCache;
        options.MigrationCheck = MigrationCheck;
        options.Preflight = FileChecks(options, ReadsBlocks ? spec : null);
        options.SongPreflight = CurveChecks(options);
        options.ApplyNoteFlow = true;
        options.NoteLimit = NotePipeline.DefaultBuildLimit;
        options.MidiSource = ReadMidiNotes;
        return options;
    }

    // the project layers that every parse of this project has, whatever it is for
    private ParseOptions ProjectOptions(ParseOptions options)
    {
        options.ObservationOverride = SessionLayer();
        options.ObservationDefaults = ProjectLayer() is { } projectLayer ? [projectLayer] : [];
        options.ProjectCapabilities = ProjectCapabilities;
        options.ProjectLimits = ProjectLimits;
        options.Experimental = ProjectExperimental;
        options.ProjectStrict = ProjectStrict;
        options.ReadFile = ReadProjectFile;
        options.TrackerMusic = Ample.Audio.Tracker.TrackerEditorMusic.In(projectRoot);
        ExtendOptions(options);
        return options;
    }

    // what this build adds to the options of the checks (nothing in a build without it)
    partial void ExtendOptions(ParseOptions options);

    private static ParseOptions WithComponents(ParseOptions options, (IReadOnlyList<ComponentDefinition> Components, IReadOnlyList<Diagnostic> Issues) found)
    {
        options.Components = found.Components;
        options.ExtraDiagnostics = found.Issues;
        return options;
    }

    // the checks of the files a block names; none for a saved state, since the files on disk are of another moment
    private Func<IReadOnlyList<BlockNode>, IReadOnlyList<string>, IReadOnlyList<Diagnostic>>? FileChecks(ParseOptions options, SpecData? spec = null) =>
        SavedState is null ? (blocks, lines) => BlockPreflight.Check(projectRoot, blocks, lines, FilesBehind, spec, options.Cancel) : null;

    // the curves the build refuses, asked of the renderers of the build; they may read files too, so none for a saved state
    private Func<AmpleDocument, SpecData, IReadOnlyList<Diagnostic>>? CurveChecks(ParseOptions options) =>
        SavedState is null ? (song, spec) => Engine.CurvePreflight.Check(projectRoot, song, spec, options.Cancel) : null;

    // a file of the project as text, or null when it is not there or its path leaves the project or names its private folder
    private string? ReadProjectFile(string relative) => FullPath(relative) is { } full ? ProjectText(relative, full) : null;

    // the same for an import, at most the size of a project text file
    private string? ReadImport(string relative) => FullPath(relative) is not { } full ? null
        : SavedState is null ? ProjectPath.ReadImportText(full) : ProjectText(relative, full);

    private string? FullPath(string relative)
    {
        try
        {
            return EngineFiles.Resolve(projectRoot, relative);
        }
        catch (Exception e) when (e is AmpleException or ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
