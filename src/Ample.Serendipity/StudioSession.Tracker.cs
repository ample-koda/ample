using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>What the tracker asks of the project.</summary>
public sealed partial class StudioSession
{
    /// <summary>Builds one block of a song for a sample, beside whatever else is built. The song is not saved, and the takes go where every take goes.</summary>
    /// <param name="doc">The song as a build reads it.</param>
    /// <param name="options">What to build.</param>
    /// <param name="cancellationToken">Cancels.</param>
    /// <returns>The report and the bank with the takes.</returns>
    internal async Task<(BuildReport Report, Takebank Bank)> BuildForSampleAsync(AmpleDocument doc, BuildOptions options, CancellationToken cancellationToken)
    {
        using IDisposable lease = buildLifetime.Acquire();
        using IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        Guid projectId = await ProjectIdForBuildAsync(cancellationToken).ConfigureAwait(false);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        BuildReport report = await BuildWithControl(projectId, bank).BuildAsync(doc, options with { Store = TakeStore.PlainForNow }, cancellationToken).ConfigureAwait(false);
        lock (toPack)
        {
            toPack.UnionWith(report.Blocks.Where(b => b.Status == "rendered" && b.TakeId is not null).Select(b => b.TakeId!));
        }

        return (report, bank);
    }
}
