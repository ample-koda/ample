using Ample.Engine.Engine;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>Pulse through the segment engine for the open project (plan/pulse/quick-start.md).</summary>
public sealed partial class StudioSession
{
    /// <summary>How a song of this project starts in Pulse: its own <c>settings { pulse.* }</c> before the project's.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The options.</returns>
    public async Task<PulseOptions> PulseOptionsAsync(string text, CancellationToken cancellationToken = default)
    {
        ProjectSettings settings = await ReadProjectSettingsAsync(cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => PulseOptions.Resolve(settings.Pulse, Outline(text).Settings), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How Pulse plays a song whose parse for play is there already (Play in Pulse: no parse of its own).</summary>
    /// <param name="parsed">The song as Play parses it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The options.</returns>
    public async Task<PulseOptions> PulseOptionsAsync(AmpleDocument parsed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ProjectSettings settings = await ReadProjectSettingsAsync(cancellationToken).ConfigureAwait(false);
        return PulseOptions.Resolve(settings.Pulse, parsed.Settings);
    }

    private Ample.Audio.Engine.SampleFingerprints? fingerprints;
    private readonly object fingerprintsGate = new();

    /// <summary>Gets what the sample files of this project hold (made on first use; the hashes are kept on this computer, outside the project).</summary>
    internal Ample.Audio.Engine.SampleFingerprints Fingerprints
    {
        get
        {
            lock (fingerprintsGate)
            {
                return fingerprints ??= new Ample.Audio.Engine.SampleFingerprints(
                    ProjectRoot, SampleCheckStore.HashesFile(ProjectRoot), SampleCheckStore.Mode(SampleCheckStore.Choice(ProjectRoot)));
            }
        }
    }

    private void DisposeFingerprints()
    {
        lock (fingerprintsGate) fingerprints?.Dispose();
    }

    /// <summary>Opens a song for playing through the segment engine, with no build first.</summary>
    /// <param name="text">The song text as it stands.</param>
    /// <param name="options">How it starts.</param>
    /// <param name="log">Told what is approximated and what cannot be played; any thread.</param>
    /// <param name="cancellationToken">Stops the opening.</param>
    /// <param name="racks">The running plugins for trackers that play live, or null; the caller disposes them after the session.</param>
    /// <returns>The session; dispose it to stop.</returns>
    public async Task<PulseSession> OpenPulseAsync(string text, PulseOptions options, Action<string>? log, CancellationToken cancellationToken = default,
        Ample.Audio.Tracker.TrackerLiveRacks? racks = null)
    {
        Guid id;
        using (IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false))
        using (OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false))
        {
            id = open.Manifest.Id;
        }

        return await Task.Run(
            async () =>
            {
                Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
                BuildEngine engine = new(bank, Spec, id, ProjectRoot) { ShowProjectPaths = true };
                return await PulseSession.OpenAsync(engine, bank, Spec, ParseForPlay(text), ProjectRoot, options, Fingerprints, log, cancellationToken, racks).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }
}
