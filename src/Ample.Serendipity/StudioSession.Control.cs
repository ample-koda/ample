using Ample.Audio.IO;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>
/// The control store in the native builds (plan/native-studio-gaps.md I8): every build of the Studio hands the engine the project's <see cref="ControlService"/>, so
/// a seed that was set or randomized, a take that was selected and a pinned melody count, as they do in the builds of the server and the CLI.
/// </summary>
public sealed partial class StudioSession
{
    // a build of the engine with the control store of the project: a build only reads it (seeds, selected takes, pinned melodies), so it needs neither the
    // journal nor the project slot and runs beside saves, Redux and other builds (plan/pulse/architecture.md 13.5)
    private ControlledBuild BuildWithControl(Guid projectId, Takebank bank) => new(this, projectId, bank);

    private sealed class ControlledBuild(StudioSession session, Guid projectId, Takebank bank)
    {
        public async Task<BuildReport> BuildAsync(AmpleDocument doc, BuildOptions options, CancellationToken cancellationToken)
        {
            BuildEngine engine = new(bank, session.Spec, projectId, session.ProjectRoot) { ShowProjectPaths = true };
            ControlService control = ControlService.ForBuild(Clock, session.ProjectRoot, bank, engine, doc.Project?.MasterSeed ?? 0);
            BuildOptions full = await session.WithPluginsAsync(doc, options, cancellationToken).ConfigureAwait(false);
            return await engine.BuildAsync(doc, full with { Control = full.Control ?? control }, cancellationToken).ConfigureAwait(false);
        }
    }
}
