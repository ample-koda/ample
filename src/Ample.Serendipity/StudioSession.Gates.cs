using Ample.Engine.Engine;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// What the locks of a session guard (plan/pulse/architecture.md 13.5). The project slot (<see cref="LockProjectAsync"/>): one open writer of the project
/// and one journal at a time in this process (the instance lock refuses a second, the journal's hash chain needs one writer). The build gate: builds and
/// dry runs share it, a clean-up of the takebank has it alone. The plan claims: one render of a plan at a time over all builds of the session.
/// </summary>
public sealed partial class StudioSession
{
    private readonly PlanClaims planClaims = new();

    /// <summary>Gets what the dry passes of the SoundFont twins of this project learned (13.6): a gm take is measured once per session.</summary>
    public Ample.Audio.Streaming.TwinMeasures Measures { get; } = new();

    /// <summary>
    /// The project id a build needs, after a moment with the writer lock in the project slot, as every build had before: it is refused (AMP5204) while
    /// another program holds the project, and an older format is upgraded here. The build itself then runs without the slot and without the lock: it
    /// writes only to the takebank (content addressed, safe beside other writers) and reads the control store.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait for the slot.</param>
    /// <returns>The project id.</returns>
    private async Task<Guid> ProjectIdForBuildAsync(CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        return open.Manifest.Id;
    }
}
