using System.Text;
using Ample.Core.Abstractions;

namespace Ample.Storage.History;

/// <summary>Merging a branch into the open one: where the two parted, the three states, and the checkpoint of the result.</summary>
public sealed partial class HistoryService
{
    // the other branch of a merge or a promote; without a trigger, as the samples: an AMPLE from before it refuses a trigger it does not know
    private const string MergeTable =
        "CREATE TABLE IF NOT EXISTS h_node_merges (node_id TEXT PRIMARY KEY REFERENCES h_nodes(node_id), other_id TEXT NOT NULL);";

    /// <summary>Reads what a merge of a branch into the open one works with. Nothing is written.</summary>
    /// <param name="from">The branch.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The files where the two parted, those on the disk and those of the branch.</returns>
    public async ValueTask<MergeSides> ReadMergeAsync(string from, CancellationToken cancellationToken = default)
    {
        LineInfo source = ActiveLine(from), target = ActiveLine(CurrentLine);
        if (source.Name == target.Name) throw new AmpleException("AMP5243", $"{from} is the open branch. Open the branch that gets the changes first.");
        string? start = Parted(target.Head, source.Head);
        return new MergeSides(
            source.Name,
            source.Head,
            target.Name,
            target.Head,
            start is null ? null : await PeekAsync(start, cancellationToken).ConfigureAwait(false),
            await OnDiskAsync(cancellationToken).ConfigureAwait(false),
            await PeekAsync(source.Head, cancellationToken).ConfigureAwait(false),
            start == source.Head);
    }

    /// <summary>
    /// Writes the result of a merge into the open branch, as a new checkpoint. Work that is in no checkpoint gets an automatic one first. The merge is remembered, so a later
    /// one starts from here.
    /// </summary>
    /// <param name="sides">What was read and shown.</param>
    /// <param name="files">Every file after the merge.</param>
    /// <param name="cancellationToken">Stops it before it starts.</param>
    /// <returns>The new checkpoint.</returns>
    /// <exception cref="AmpleException">AMP5244: a branch or a file changed since it was read. Nothing is written then.</exception>
    public async ValueTask<NodeInfo> MergeAsync(MergeSides sides, IReadOnlyDictionary<string, string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(files);
        LineInfo target = ActiveLine(sides.To);
        bool sameHeads = CurrentLine == sides.To && ActiveLine(sides.From).Head == sides.FromHead && target.Head == sides.ToHead;
        if (!sameHeads || !SameFiles(await OnDiskAsync(cancellationToken).ConfigureAwait(false), sides.Mine))
        {
            throw new AmpleException("AMP5244", $"{sides.From} or {sides.To} changed since the merge was shown. Look at it again, then merge.");
        }

        Places(files);   // refused before anything is written
        if (target.Kind == "studio") Quality.QualityService.Enforce(root, bank, clock, "promote");   // the main branch gets the work of another one, as in a promote
        if (await IsDirtyAsync(cancellationToken).ConfigureAwait(false))
        {
            string message = $"Automatic checkpoint before {sides.From} was merged into {sides.To}";
            await Bus.RunWithStartRecordAsync(
                "history.checkpoint",
                Json(new { message, line = sides.To, auto = true }),
                async start => await AdvanceAsync(sides.To, "auto", message, null, start.Seq, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
        }

        Dictionary<string, string> ids = new(StringComparer.Ordinal);
        foreach ((string path, string text) in files)
        {
            ids[path] = await bank.PutDataAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), cancellationToken).ConfigureAwait(false);
        }

        NodeInfo? made = null;
        await Bus.RunWithStartRecordAsync("history.merge", Json(new { from = sides.From, to = sides.To, head = sides.FromHead }), async start =>
        {
            string message = $"Merged {sides.From} into {sides.To}";
            made = await AdvanceAsync(sides.To, "merge", message, ids, start.Seq, cancellationToken, other: sides.FromHead).ConfigureAwait(false);
            await RestoreAsync(made.Files, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return made!;
    }

    private async ValueTask<Dictionary<string, string>> OnDiskAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (string file in ListSources(fs, root))
        {
            result[Path.GetRelativePath(root, file).Replace('\\', '/')] = await fs.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static bool SameFiles(Dictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out string? text) && text == f.Value);

    // the newest checkpoint that both have behind them, also through a merge or a promote; null when there is none
    private string? Parted(string a, string b)
    {
        IReadOnlyList<NodeInfo> all = AllNodes();
        Dictionary<string, string> others = all.Where(n => n.OtherId is not null).ToDictionary(n => n.NodeId, n => n.OtherId!, StringComparer.Ordinal);
        Dictionary<string, NodeInfo> byId = all.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        HashSet<string> first = Behind(byId, others, a), second = Behind(byId, others, b);
        return all.LastOrDefault(n => first.Contains(n.NodeId) && second.Contains(n.NodeId))?.NodeId;   // a checkpoint is always made after the ones behind it
    }

    private static HashSet<string> Behind(Dictionary<string, NodeInfo> all, Dictionary<string, string> others, string head)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> open = new([head]);
        while (open.TryPop(out string? id))
        {
            if (!all.TryGetValue(id, out NodeInfo? node) || !seen.Add(id)) continue;
            if (node.ParentId is { } parent) open.Push(parent);
            if (others.TryGetValue(id, out string? other)) open.Push(other);
        }

        return seen;
    }

    private Dictionary<string, string> Others(IReadOnlyList<NodeInfo> all)
    {
        Dictionary<string, string> others = new(StringComparer.Ordinal);
        Run(c =>
        {
            if ((long)Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'h_node_merges'")! == 0) return;   // opened to read, and older
            foreach ((string node, string other) in Query(c, "SELECT node_id, other_id FROM h_node_merges", r => (r.GetString(0), r.GetString(1)))) others[node] = other;
        });
        if (all.All(n => n.Kind != "promote" || others.ContainsKey(n.NodeId))) return others;

        // a promote from before merges were remembered took over the files of a checkpoint: the newest one before it with the same files
        Dictionary<string, string> states = new(StringComparer.Ordinal);
        foreach (NodeInfo n in all)
        {
            string state = StateOf(n);
            if (n.Kind == "promote" && states.TryGetValue(state, out string? same)) others.TryAdd(n.NodeId, same);
            states[state] = n.NodeId;
        }

        return others;
    }
}
