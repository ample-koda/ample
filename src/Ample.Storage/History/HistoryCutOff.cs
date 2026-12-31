using System.Text.Json;
using Ample.Storage.BlackBox;

namespace Ample.Storage.History;

/// <summary>A merge or a promote that started and never ended: the program stopped in the middle of it.</summary>
/// <param name="Seq">The record of its start in AMPLE Redux.</param>
/// <param name="Kind"><c>merge</c> or <c>promote</c>.</param>
/// <param name="From">The branch the work came from; empty when the record does not say.</param>
/// <param name="To">The branch it went to; empty when the record does not say.</param>
/// <param name="At">When it started.</param>
public sealed record CutOffChange(long Seq, string Kind, string From, string To, DateTimeOffset At)
{
    /// <summary>What a person is told, the same in every program (the web Studio makes the same sentence in <c>web/lib/history-cutoff.mjs</c>).</summary>
    /// <param name="on">The day and time as the program shows them, or empty.</param>
    /// <returns>The sentences.</returns>
    public string Said(string on)
    {
        string which = From.Length > 0 && To.Length > 0 ? $"The {Kind} of {From} into {To}" : $"A {Kind}";
        return $"{which}{(string.IsNullOrEmpty(on) ? string.Empty : " on " + on)} was cut off. No checkpoint was made. The folder may hold a part of it.";
    }
}

/// <summary>Finds the merges and promotes that were cut off, among the commands that AMPLE Redux saw start and not end.</summary>
public static class HistoryCutOff
{
    // records, not changes: a merge or promote that ended is two (start and end), so this is about the last 100 of them
    private const int Newest = 200;

    private static bool IsOurs(string kind) => kind is "history.merge" or "history.promote";

    /// <summary>
    /// The merges and promotes among the interrupted commands, oldest first. One that failed with an error is not among them: it put the files back and said so. Neither is
    /// one whose checkpoint is there: the program stopped after the change and before its end record.
    /// </summary>
    /// <param name="interrupted">Starts without an end, as <see cref="Journal.FindInterruptedAsync"/> gives them.</param>
    /// <param name="hasCheckpoint">Tells whether the history holds the checkpoint of a start record (<see cref="HistoryService.HasCheckpointOf"/>).</param>
    /// <returns>The changes that were cut off.</returns>
    public static IReadOnlyList<CutOffChange> Of(IReadOnlyList<InterruptedCommand> interrupted, Func<long, bool> hasCheckpoint)
    {
        ArgumentNullException.ThrowIfNull(interrupted);
        ArgumentNullException.ThrowIfNull(hasCheckpoint);
        List<CutOffChange> found = [];
        foreach (JournalRecord start in interrupted.Select(i => i.Start).Where(s => IsOurs(s.Kind) && !hasCheckpoint(s.Seq)).OrderBy(s => s.Seq))
        {
            (string from, string to) = Sides(start.PayloadJson);
            found.Add(new CutOffChange(start.Seq, start.Kind == "history.promote" ? "promote" : "merge", from, to, start.At));
        }

        return found;
    }

    /// <summary>
    /// Reads what an earlier run was cut off in: only records up to <paramref name="through"/>, the newest record at the open, so a change that this run began is not
    /// taken for one. AMPLE Redux is read a segment at a time and a writer gets its turn in between; of a very long one only the newest merges and promotes are looked at.
    /// </summary>
    /// <param name="journal">AMPLE Redux of the project.</param>
    /// <param name="through">The newest record at the open (<see cref="Journal.LastSequence"/>).</param>
    /// <param name="hasCheckpoint">As for <see cref="Of"/>.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The changes that were cut off.</returns>
    public static async ValueTask<IReadOnlyList<CutOffChange>> ReadAsync(
        Journal journal, long through, Func<long, bool> hasCheckpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (through < 1) return [];
        IReadOnlyList<JournalRecord> ours = await journal.ReadPageAsync(through, long.MaxValue, r => IsOurs(r.Kind), Newest, cancellationToken).ConfigureAwait(false);
        HashSet<string> ended = [.. ours.Where(r => r.Phase is "ok" or "failed" or "resolved").Select(r => r.Correlation)];
        return Of([.. ours.Where(r => r.Phase == "start" && !ended.Contains(r.Correlation)).Select(r => new InterruptedCommand(r))], hasCheckpoint);
    }

    /// <summary>
    /// As <see cref="ReadAsync"/>, for the line a program shows at its open: whatever stops the read, the answer is "none" and the reason goes to
    /// <paramref name="failed"/>. The history is shown without the line rather than not at all.
    /// </summary>
    /// <param name="journal">AMPLE Redux of the project.</param>
    /// <param name="through">The newest record at the open.</param>
    /// <param name="hasCheckpoint">As for <see cref="Of"/>.</param>
    /// <param name="failed">Is told why the read stopped.</param>
    /// <param name="holdStill">Takes the lock of the history after a short wait, or gives null when another AMPLE still has it; null for no lock.</param>
    /// <returns>The changes that were cut off, or none.</returns>
    public static async Task<IReadOnlyList<CutOffChange>> ReadOrNoneAsync(
        Journal journal, long through, Func<long, bool> hasCheckpoint, Action<Exception> failed, Func<IDisposable?>? holdStill = null)
    {
        ArgumentNullException.ThrowIfNull(failed);
        try
        {
            // A merge writes its start record while it has the lock of the history. With the lock in hand nobody is in the middle of one, so a start without
            // an end was cut off; when another AMPLE still has the lock after a short wait, its merge is under way and nothing is named now (the next open asks
            // again).
            using IDisposable? still = holdStill is null ? new Free() : holdStill();
            if (still is null) return [];
            return await ReadAsync(journal, through, hasCheckpoint).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // every kind of failure: a failed task here would fail each route that carries the line, until a restart
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failed(ex);
            return [];
        }
    }

    private sealed class Free : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private static (string From, string To) Sides(string payload)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? (Text(doc.RootElement, "from"), Text(doc.RootElement, "to")) : (string.Empty, string.Empty);
        }
        catch (JsonException)
        {
            return (string.Empty, string.Empty);   // the record is named without its branches rather than not at all
        }
    }

    private static string Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
}
