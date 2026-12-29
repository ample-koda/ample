namespace Ample.Serendipity;

/// <summary>
/// Searches a project history: every word must be in the message, the branch, a tag, the id or the path of a file that the checkpoint changed. No WPF and no files.
/// </summary>
public sealed class HistorySearch
{
    private readonly IReadOnlyList<(string Id, string[] Texts)> all;

    /// <summary>Initializes a new instance of the <see cref="HistorySearch"/> class.</summary>
    /// <param name="model">The history.</param>
    /// <param name="files">The files of every revision with the id of their content.</param>
    public HistorySearch(HistoryModel model, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> files)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(files);
        all =
        [
            .. model.History.Nodes.Select(n => (n.NodeId, (string[])
            [
                n.Message,
                HistoryModel.ShortId(n.NodeId),
                .. new[] { model.LineOf(n.NodeId) }.OfType<string>(),
                .. model.Lines.Where(l => l.Head == n.NodeId).Select(l => l.Name),   // several branches can end at one checkpoint
                .. model.TagsAt(n.NodeId),
                .. Changed(files.GetValueOrDefault(n.NodeId), n.ParentId is null ? null : files.GetValueOrDefault(n.ParentId)),
            ])),
        ];
    }

    /// <summary>Finds the revisions that match.</summary>
    /// <param name="query">The words, in any order; the case does not matter.</param>
    /// <returns>Their ids; empty when there is no word.</returns>
    public IReadOnlySet<string> Find(string? query)
    {
        string[] words = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        HashSet<string> found = new(StringComparer.Ordinal);
        if (words.Length == 0) return found;
        foreach ((string id, string[] texts) in all)
        {
            if (words.All(w => texts.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)))) found.Add(id);
        }

        return found;
    }

    private static IEnumerable<string> Changed(IReadOnlyDictionary<string, string>? now, IReadOnlyDictionary<string, string>? before)
    {
        now ??= new Dictionary<string, string>();
        before ??= new Dictionary<string, string>();
        return now.Where(f => !before.TryGetValue(f.Key, out string? id) || id != f.Value).Select(f => f.Key).Concat(before.Keys.Where(path => !now.ContainsKey(path)));
    }
}
