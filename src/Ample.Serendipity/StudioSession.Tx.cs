using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>What a song tab tells an .ampletx export: its project path, the text in the editor and whether it has changes that are not saved.</summary>
/// <param name="Relative">The project path.</param>
/// <param name="Text">The text in the editor.</param>
/// <param name="Dirty">Whether it has changes that are not saved.</param>
public sealed record OpenText(string Relative, string Text, bool Dirty);

/// <summary>
/// .ampletx export and import in the native Studio (plan M3): the same code as the server (<see cref="TxExport"/>, <see cref="TxImport"/> in Ample.Plugins),
/// on this project, with the open tabs as the editor texts. The FLAC listening test of a Derived export needs a staged build of the server and is not offered here.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>What an export would do (the files that go in, the Derived boundaries, the size), without writing anything.</summary>
    /// <param name="request">The export.</param>
    /// <param name="open">The open tabs.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The impact, as the web shows it.</returns>
    internal async Task<JsonObject> TxPreviewAsync(TxExportRequest request, IReadOnlyList<OpenText> open, CancellationToken cancellationToken)
    {
        using TxProject project = await TxProjectAsync(open, cancellationToken).ConfigureAwait(false);
        TxPrepared prepared = await TxExport.PrepareAsync(project, request, cancellationToken).ConfigureAwait(false);
        try
        {
            return TxExport.Impact(project, prepared);
        }
        finally
        {
            TxExport.DropTemp(prepared);
        }
    }

    /// <summary>The trackers of a song that play plugins of this computer: their Derived sound is what another computer can play.</summary>
    /// <param name="relative">The song.</param>
    /// <param name="open">The open tabs.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The names of the blocks.</returns>
    internal async Task<string[]> TxTrackersWithPluginsAsync(string relative, IReadOnlyList<OpenText> open, CancellationToken cancellationToken)
    {
        using TxProject project = await TxProjectAsync(open, cancellationToken).ConfigureAwait(false);
        TxDoc doc = await project.TxDocAsync(relative, cancellationToken).ConfigureAwait(false);
        return [.. TxTrackers.WithPlugins(project, project.ParseExpanded(doc.Text), cancellationToken).Select(t => t.Block)];
    }

    /// <summary>Writes the package into the project (an existing package is never overwritten).</summary>
    /// <param name="request">The export.</param>
    /// <param name="open">The open tabs.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What was written.</returns>
    internal async Task<JsonObject> TxExportAsync(TxExportRequest request, IReadOnlyList<OpenText> open, CancellationToken cancellationToken)
    {
        using TxProject project = await TxProjectAsync(open, cancellationToken).ConfigureAwait(false);
        TxPrepared prepared = await TxExport.PrepareAsync(project, request, cancellationToken).ConfigureAwait(false);
        JsonObject written = await TxExport.WriteAsync(project, prepared, cancellationToken).ConfigureAwait(false);   // as the server: the write ends its own temporary files
        written["impact"] = TxExport.Impact(project, prepared);
        return written;
    }

    /// <summary>What an import would do: per file of the package, where it goes and what is there now, and how the song's references change.</summary>
    /// <param name="request">The import.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The plan, as the web shows it.</returns>
    internal async Task<JsonObject> TxImportPlanAsync(TxImportRequest request, CancellationToken cancellationToken)
    {
        using TxProject project = await TxProjectAsync([], cancellationToken).ConfigureAwait(false);
        using Ample.Storage.Package.TxPackage package = TxImport.Open(project, request.Package);
        return TxImport.Plan(project, package, request);
    }

    /// <summary>Carries out an import.</summary>
    /// <param name="request">The import.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What was written.</returns>
    internal async Task<JsonObject> TxImportAsync(TxImportRequest request, CancellationToken cancellationToken)
    {
        using TxProject project = await TxProjectAsync([], cancellationToken).ConfigureAwait(false);
        using Ample.Storage.Package.TxPackage package = TxImport.Open(project, request.Package);
        return await TxImport.ApplyAsync(project, package, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The imports of this project that stopped halfway.</summary>
    /// <returns>Their id, song, package and whether they can be finished.</returns>
    internal JsonArray TxStoppedImports() => TxImportJournal.Pending(ProjectRoot);

    /// <summary>Finishes an import that stopped halfway, or takes it back.</summary>
    /// <param name="id">The import.</param>
    /// <param name="finish">Whether it is finished.</param>
    internal void TxResolveImport(string id, bool finish) => _ = finish ? TxImportJournal.Finish(ProjectRoot, id) : TxImportJournal.TakeBack(ProjectRoot, id);

    private async Task<TxProject> TxProjectAsync(IReadOnlyList<OpenText> open, CancellationToken cancellationToken)
    {
        Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
        ProjectManifest manifest;
        using (OpenProject read = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false)) manifest = read.Manifest;
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        BuildEngine engine = new(bank, Spec, projectId, ProjectRoot, FindAmpleRoot()) { ShowProjectPaths = true };
        return new TxProject(this, manifest, bank, engine, open);
    }

    // the Studio's project as the shared export and import code sees it; made per export or import, so it holds no lock between them
    private sealed class TxProject(StudioSession session, ProjectManifest manifest, Takebank bank, BuildEngine engine, IReadOnlyList<OpenText> open) : ITxProject, IDisposable
    {
        private readonly ModuleService modules = session.Modules();

        public string Root => session.ProjectRoot;

        public string AmpleRoot { get; } = FindAmpleRoot();

        public Takebank Bank => bank;

        public SpecData Spec => session.Spec;

        public BuildEngine Engine => engine;

        public ProjectManifest Manifest => manifest;

        PhysicalFileSystem ITxTarget.Fs => StudioSession.Fs;

        SystemClock ITxTarget.Clock => StudioSession.Clock;

        public async Task<TxDoc> TxDocAsync(string relative, CancellationToken cancellationToken)
        {
            string full = ProjectPath.Resolve(StudioSession.Fs, Root, relative);
            string saved = File.Exists(full) ? await File.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false) : string.Empty;
            OpenText? tab = open.FirstOrDefault(t => string.Equals(t.Relative, relative, StringComparison.OrdinalIgnoreCase));
            return new TxDoc(tab?.Text ?? saved, saved);
        }

        public bool IsDocDirty(string relative) => open.Any(t => t.Dirty && string.Equals(t.Relative, relative, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<string> DirtyDocs() => [.. open.Where(t => t.Dirty).Select(t => t.Relative)];

        public AmpleDocument ParseExpanded(string text) => modules.ParseExpanded(text, Spec);

        public async Task<IReadOnlyList<IBlockRenderer>> RenderersAsync(CancellationToken cancellationToken)
        {
            AmpleDocument none = Parser.Parse(string.Empty, Spec, new ParseOptions { RequireProjectLine = false });
            BuildOptions options = await session.WithPluginsAsync(none, new BuildOptions("bake", null, null), cancellationToken).ConfigureAwait(false);
            return options.ExtraRenderers ?? [];
        }

        public ControlService NewControl(AmpleDocument doc, IReadOnlyList<IBlockRenderer> renderers) =>
            ControlService.ForBuild(StudioSession.Clock, Root, bank, engine, doc.Project?.MasterSeed ?? 0);

        public ModuleService Modules() => modules;

        public Task<string> BuildStagedMasterAsync(string stage, string songPath, string songText, IReadOnlyDictionary<string, string> extraFiles, string output, CancellationToken ct) =>
            throw new AmpleException("AMP5462", "The FLAC listening test of a Derived export runs in the web Studio; export without FLAC here.");

        public void Dispose() => modules.Dispose();
    }
}
