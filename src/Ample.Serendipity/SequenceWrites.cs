using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// The changes of sequence files that are on their way to the disk, one list for all songs of a project (two songs can use the same file). Until a change is on
/// the disk its text is the text of the file (<see cref="TextOf"/>), also when the write failed: it is tried again by whoever needs the files
/// (<see cref="SettleAsync"/>, asked by every build), so a build never reads the text from before without a word. A file that was changed in another place since
/// the change was made is left as it is. Any thread.
/// </summary>
/// <param name="save">Writes a file.</param>
/// <param name="read">Reads a file, or null when there is none.</param>
internal sealed class SequenceWrites(Func<string, string, CancellationToken, Task> save, Func<string, string?> read)
{
    private const int MostRefusals = 64;

    private readonly object gate = new();
    private readonly Dictionary<string, Chain> waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Refusal> refusals = [];   // the last ones, for who was waiting for them
    private Task last = Task.CompletedTask;
    private long refused;

    /// <summary>A change that was not written, because its file has another text than the one it was made on. It is not tried again.</summary>
    /// <param name="Number">Its number: a later one has a higher number.</param>
    /// <param name="Full">The full path.</param>
    /// <param name="Before">The text the change was made on, or null when there was no file.</param>
    /// <param name="NewText">The text of the change (not called Text: a scan takes that for an editor that is read off its thread).</param>
    /// <param name="Why">What the person is told.</param>
    internal sealed record Refusal(long Number, string Full, string? Before, string NewText, string Why);

    // the changes of one file that build on each other, from the text that is on the disk
    private sealed class Chain(string? onDisk)
    {
        public string? OnDisk { get; set; } = onDisk;   // null: there is no file, which is something else than an empty one

        public Change? Newest { get; set; }

        public string? Refused { get; set; }   // why none of them fits any more: the file was changed or removed in another place
    }

    private sealed class Change(Chain chain, string text)
    {
        public Chain Chain { get; } = chain;

        public string Text { get; } = text;

        public string? Error { get; set; }

        public bool Done { get; set; }
    }

    /// <summary>Gets whether a change is not on the disk yet.</summary>
    public bool Any
    {
        get { lock (gate) return waiting.Count > 0 || !last.IsCompleted; }
    }

    /// <summary>The text of a file whose change is not on the disk yet, or null.</summary>
    /// <param name="full">The full path.</param>
    /// <returns>The text.</returns>
    public string? TextOf(string full)
    {
        lock (gate) return waiting.GetValueOrDefault(full)?.Newest?.Text;
    }

    /// <summary>Writes a change, after the ones before it.</summary>
    /// <param name="full">The full path.</param>
    /// <param name="before">The text the change was made on; empty for an empty file, null for a file that is not there yet.</param>
    /// <param name="text">The new text.</param>
    /// <returns>Null when it is on the disk, else why not. Never throws.</returns>
    public Task<string?> PutAsync(string full, string? before, string text)
    {
        lock (gate)
        {
            if (!waiting.TryGetValue(full, out Chain? chain)) waiting[full] = chain = new Chain(before);
            else if (chain.Newest is { } newest && newest.Text != before) return Task.FromResult<string?>(Changed(full));   // made on a text that is not the file any more
            Change change = new(chain, text);
            chain.Newest = change;
            return Queue(full, change);
        }
    }

    /// <summary>Waits for a write that something else makes (the tab of a sequence), as for the ones made here.</summary>
    /// <param name="write">The write; its failure is told by who made it.</param>
    public void Follow(Task write)
    {
        lock (gate) last = Task.WhenAll(last, write.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default));
    }

    /// <summary>Waits until the changes made up to now are on the disk; a write that failed is tried once more.</summary>
    /// <param name="cancellationToken">Stops the wait, not the writes.</param>
    /// <returns>Null when they all are, else what could not be written. A change that is refused during the wait is told once: the next one that asks reads the file as it is.</returns>
    public async Task<string?> SettleAsync(CancellationToken cancellationToken = default) => (await SettleAllAsync(cancellationToken).ConfigureAwait(false)).Said;

    /// <summary>As <see cref="SettleAsync"/>, with the changes that were refused during the wait: they are kept nowhere here.</summary>
    /// <param name="cancellationToken">Stops the wait, not the writes.</param>
    /// <returns>What could not be written, or null, and the refused changes.</returns>
    internal async Task<(string? Said, IReadOnlyList<Refusal> Refused)> SettleAllAsync(CancellationToken cancellationToken = default)
    {
        Task before;
        long start;
        lock (gate) (before, start) = (last, refused);
        await before.WaitAsync(cancellationToken).ConfigureAwait(false);
        List<Task<string?>> again = [];
        lock (gate)
        {
            foreach ((string full, Chain chain) in waiting)
            {
                if (chain.Newest is { Error: not null } failed) again.Add(Queue(full, failed));
            }
        }

        string?[] said = await Task.WhenAll(again).WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            Refusal[] meanwhile = [.. refusals.Where(r => r.Number > start)];
            return (said.FirstOrDefault(s => s is not null) ?? meanwhile.FirstOrDefault()?.Why, meanwhile);
        }
    }

    /// <summary>Hands over the changes that could not be written, because nobody will try them again here.</summary>
    /// <param name="keep">Gets the path, the text on the disk (null: no file) and the text of the change; true when it is kept somewhere else.</param>
    /// <param name="only">One file, or null for all of them.</param>
    /// <returns>The files whose change was kept nowhere: they stay here.</returns>
    public IReadOnlyList<string> HandOver(Func<string, string?, string, bool> keep, string? only = null)
    {
        List<string> left = [];
        lock (gate)
        {
            foreach ((string full, Chain chain) in waiting.ToList())
            {
                if (chain.Newest is not { Error: not null } failed) continue;
                if (only is not null && !string.Equals(only, full, StringComparison.OrdinalIgnoreCase)) continue;
                if (keep(full, chain.OnDisk, failed.Text)) waiting.Remove(full);
                else left.Add(full);
            }
        }

        return left;
    }

    // under the gate
    private Task<string?> Queue(string full, Change change)
    {
        Task before = last;
        Task<string?> write = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);   // never throws: what went wrong is an answer
            return await WriteAsync(full, change).ConfigureAwait(false);
        });
        last = write;
        return write;
    }

    private async Task<string?> WriteAsync(string full, Change change)
    {
        string name = Path.GetFileName(full);
        Chain chain = change.Chain;
        try
        {
            lock (gate)
            {
                if (change.Done) return null;   // two that needed the files tried it again
                if (chain.Refused is { } earlier) return earlier;
            }

            string? now = read(full);
            if (now != chain.OnDisk && now != change.Text)
            {
                string why = now is null ? $"{name} was removed in another place, so the change was not written." : Changed(full);
                lock (gate)
                {
                    chain.Refused = why;
                    waiting.Remove(full);
                    if (refusals.Count == MostRefusals) refusals.RemoveAt(0);
                    refusals.Add(new Refusal(++refused, full, chain.OnDisk, chain.Newest?.Text ?? change.Text, why));
                }

                return why;
            }

            await save(full, change.Text, CancellationToken.None).ConfigureAwait(false);
            lock (gate)
            {
                change.Done = true;
                change.Error = null;
                chain.OnDisk = change.Text;
                if (ReferenceEquals(chain.Newest, change)) waiting.Remove(full);   // else a later change is still on its way
            }

            return null;
        }
        catch (Exception ex)
        {
            // any failure is an answer, never a fault of the chain: a remote project fails with other types than a disk,
            // and one that stayed in `last` would fail every later write and build
            bool there = Holds(full, change.Text);   // written here, and not where the file goes too (the server of a remote project)
            lock (gate)
            {
                if (there) chain.OnDisk = change.Text;
                return change.Error = $"{name} was not written: {ex.Message.TrimEnd().TrimEnd('.')}. Open it in a tab or fix the file.";
            }
        }
    }

    private static string Changed(string full) => $"{Path.GetFileName(full)} was changed in another place, so the change was not written.";

    private bool Holds(string full, string text)
    {
        try { return read(full) == text; }
        catch (Exception) { return false; }   // the comparison only says whether it is there
    }
}
