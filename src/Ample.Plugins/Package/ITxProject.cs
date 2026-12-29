using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Plugins.Package;

/// <summary>A song as an .ampletx export sees it: the text in the editor and the text on disk.</summary>
/// <param name="Text">The text in the editor.</param>
/// <param name="Saved">The text that was last saved.</param>
public sealed record TxDoc(string Text, string Saved);

/// <summary>What an import of an .ampletx needs: where it goes and what this AMPLE knows. No project has to be open for it, so the command line can make a new one.</summary>
public interface ITxTarget
{
    /// <summary>Gets the project folder.</summary>
    string Root { get; }

    /// <summary>Gets the AMPLE folder of this installation.</summary>
    string AmpleRoot { get; }

    /// <summary>Gets the language spec.</summary>
    SpecData Spec { get; }

    /// <summary>Gets the file system.</summary>
    PhysicalFileSystem Fs { get; }

    /// <summary>Gets the clock.</summary>
    SystemClock Clock { get; }
}

/// <summary>
/// What .ampletx export and import need of an open project. The server's project session and the native Studio's session both give it, so the two
/// make the same packages with one code (<see cref="TxExport"/>, <see cref="TxImport"/>).
/// </summary>
public interface ITxProject : ITxTarget
{
    /// <summary>Gets the project's takebank.</summary>
    Takebank Bank { get; }

    /// <summary>Gets the build engine of the project.</summary>
    BuildEngine Engine { get; }

    /// <summary>Gets the project's manifest.</summary>
    ProjectManifest Manifest { get; }

    /// <summary>Gets the folder where an export makes its temporary files; nothing else of the project is written while it is prepared.</summary>
    string TempRoot => Path.Combine(Root, ProjectLayout.AmpleFolder, "tmp");

    /// <summary>Gets how the takes of the export's build are stored.</summary>
    TakeStore Store => TakeStore.AsConfigured;

    /// <summary>The file of a song on the disk.</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>The full path.</returns>
    string SongFile(string relative) => ProjectPath.Resolve(Fs, Root, relative);

    /// <summary>The song at a project path, with its editor text and saved text.</summary>
    /// <param name="relative">The project path.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The song.</returns>
    Task<TxDoc> TxDocAsync(string relative, CancellationToken cancellationToken);

    /// <summary>Whether a file has changes that are not saved.</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>True when it has.</returns>
    bool IsDocDirty(string relative);

    /// <summary>The files with changes that are not saved.</summary>
    /// <returns>Their project paths.</returns>
    IReadOnlyList<string> DirtyDocs();

    /// <summary>Parses a song with its modules and components expanded.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The parsed song.</returns>
    AmpleDocument ParseExpanded(string text);

    /// <summary>The renderers of the project.</summary>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The renderers.</returns>
    Task<IReadOnlyList<IBlockRenderer>> RenderersAsync(CancellationToken cancellationToken);

    /// <summary>A control service for a build of a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="renderers">The renderers.</param>
    /// <returns>The service.</returns>
    ControlService NewControl(AmpleDocument doc, IReadOnlyList<IBlockRenderer> renderers);

    /// <summary>The module service of the project.</summary>
    /// <returns>The service.</returns>
    ModuleService Modules();

    /// <summary>Builds the master of a song in a stage folder, with extra files laid over the project (the FLAC test of a Derived export).</summary>
    /// <param name="stage">The stage folder.</param>
    /// <param name="songPath">The song's project path.</param>
    /// <param name="songText">The song text.</param>
    /// <param name="extraFiles">Project path to the file that replaces it.</param>
    /// <param name="output">Where the master is written.</param>
    /// <param name="ct">Stops the build.</param>
    /// <returns>The master file.</returns>
    Task<string> BuildStagedMasterAsync(string stage, string songPath, string songText, IReadOnlyDictionary<string, string> extraFiles, string output, CancellationToken ct);
}
