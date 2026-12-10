using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// Writes Redux steps into the black box journal of the project (<c>.ample/blackbox</c>), one record per step with the kind <c>studio.step.&lt;kind&gt;</c>. The journal can be
/// written by one process at a time, so every batch takes the project slot of the session first (the same slot saves and builds use) and opens the project and the journal
/// only for the time of the batch.
/// </summary>
public sealed class JournalReduxSink(string projectRoot, Func<CancellationToken, Task<IDisposable>> lockProject) : IReduxSink
{
    /// <summary>The longest text (characters) kept whole in a record; a bigger change keeps only its hashes.</summary>
    public const int InlineLimit = 256 * 1024;

    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    /// <inheritdoc/>
    public async ValueTask WriteAsync(IReadOnlyList<ReduxStep> batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (ReduxStep step in batch)
        {
            await journal.AppendAsync("ui", "studio.step." + step.Kind.ToString().ToLowerInvariant(), "ok", step.GroupId, Payload(step), null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Makes the JSON of a record: what happened, to which file, the hashes of the text before and after and the small change between them (or the text itself).</summary>
    /// <param name="step">The step.</param>
    /// <returns>The JSON text.</returns>
    /// <summary>Reads a page of the black box, newest first, inside the project slot (the same slot the writes use).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="lockProject">Takes the project slot.</param>
    /// <param name="before">Only records before this sequence number (long.MaxValue for the newest).</param>
    /// <param name="matches">Which records are wanted.</param>
    /// <param name="maximum">At most this many (1 to 200).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The records, newest first.</returns>
    public static async Task<IReadOnlyList<JournalRecord>> ReadPageAsync(
        string projectRoot, Func<CancellationToken, Task<IDisposable>> lockProject, long before, Func<JournalRecord, bool> matches, int maximum, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lockProject);
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        return await journal.ReadPageAsync(long.MaxValue, before, matches, maximum, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives the size of the black box and the budget of the project, inside the project slot.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="lockProject">Takes the project slot.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The bytes used and the budget.</returns>
    public static async Task<(long Bytes, long Budget)> SizeAsync(string projectRoot, Func<CancellationToken, Task<IDisposable>> lockProject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lockProject);
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        long bytes = await JournalRetention.StorageBytesAsync(Fs, projectRoot, cancellationToken).ConfigureAwait(false);
        return (bytes, open.Manifest.Settings.BlackBox.BudgetBytes);
    }

    /// <summary>Previews a cleanup with the project's own rules, inside the project slot; nothing changes.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="lockProject">Takes the project slot.</param>
    /// <param name="cancellationToken">Stops the preview.</param>
    /// <returns>The exact preview and the rules.</returns>
    public static async Task<(CompactionPreview Preview, BlackBoxSettings Rules)> PreviewCleanupAsync(
        string projectRoot, Func<CancellationToken, Task<IDisposable>> lockProject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lockProject);
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        BlackBoxSettings rules = open.Manifest.Settings.BlackBox;
        return (await journal.PreviewCompactionAsync(rules, cancellationToken).ConfigureAwait(false), rules);
    }

    /// <summary>Cleans up exactly what was previewed: when a record was added since the preview, nothing happens and AMP5285 says to preview again.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="lockProject">Takes the project slot.</param>
    /// <param name="throughSequence">The last record the preview covered.</param>
    /// <param name="cancellationToken">Stops the cleanup.</param>
    /// <returns>What was done.</returns>
    public static async Task<CompactionResult> CleanupAsync(
        string projectRoot, Func<CancellationToken, Task<IDisposable>> lockProject, long throughSequence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lockProject);
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        return await journal.CompactAsync(open.Manifest.Settings.BlackBox, throughSequence, cancellationToken).ConfigureAwait(false);
    }

    public static string Payload(ReduxStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        Dictionary<string, object?> payload = new()
        {
            ["path"] = step.Path,
            ["kind"] = step.Kind.ToString(),
            ["description"] = step.Description,
            ["group"] = step.GroupId,
            ["revision"] = step.Revision,
            ["at"] = step.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };
        if (step.Before is not null) payload["beforeHash"] = ReduxPatch.Hash(step.Before);
        if (step.After is not null)
        {
            payload["afterHash"] = ReduxPatch.Hash(step.After);
            payload["length"] = step.After.Length;
        }

        if (step.Before is not null && step.After is not null)
        {
            ReduxPatch patch = ReduxPatch.Compute(step.Before, step.After);
            if (patch.Removed.Length <= InlineLimit && patch.Inserted.Length <= InlineLimit) payload["patch"] = new { start = patch.Start, removed = patch.Removed, inserted = patch.Inserted };
            else payload["tooLarge"] = true;   // the hashes say what it was; the file itself is in the saved versions and the recovery draft
        }
        else if (step.After is not null)
        {
            if (step.After.Length <= InlineLimit) payload["text"] = step.After;
            else payload["tooLarge"] = true;
        }

        return JsonSerializer.Serialize(payload);
    }
}
