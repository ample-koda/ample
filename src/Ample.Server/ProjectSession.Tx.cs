using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Server;

/// <summary>The project session as .ampletx export and import see it (the same code runs in the native Studio).</summary>
public sealed partial class ProjectSession : ITxProject
{
    string ITxProject.Root => Root;

    string ITxProject.AmpleRoot => AmpleRoot;

    Takebank ITxProject.Bank => Bank;

    SpecData ITxProject.Spec => Spec;

    BuildEngine ITxProject.Engine => Engine;

    ProjectManifest ITxProject.Manifest => Manifest;

    PhysicalFileSystem ITxProject.Fs => Fs;

    SystemClock ITxProject.Clock => Clock;

    async Task<TxDoc> ITxProject.TxDocAsync(string relative, CancellationToken cancellationToken)
    {
        DocSession d = await DocAsync(relative, cancellationToken).ConfigureAwait(false);
        return new TxDoc(d.Text, d.Saved);
    }

    bool ITxProject.IsDocDirty(string relative) => IsDocDirty(relative);

    IReadOnlyList<string> ITxProject.DirtyDocs() => DirtyDocs();

    AmpleDocument ITxProject.ParseExpanded(string text) => Modules().ParseExpanded(text, Spec);

    Task<IReadOnlyList<IBlockRenderer>> ITxProject.RenderersAsync(CancellationToken cancellationToken) => RenderersAsync(cancellationToken);

    ControlService ITxProject.NewControl(AmpleDocument doc, IReadOnlyList<IBlockRenderer> renderers) => NewControl(doc, renderers);

    ModuleService ITxProject.Modules() => Modules();

    Task<string> ITxProject.BuildStagedMasterAsync(string stage, string songPath, string songText, IReadOnlyDictionary<string, string> extraFiles, string output, CancellationToken ct) =>
        AiService.BuildStagedMasterAsync(this, stage, songPath, songText, extraFiles, output, ct);
}
