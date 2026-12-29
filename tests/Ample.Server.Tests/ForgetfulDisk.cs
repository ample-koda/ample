namespace Ample.Server.Tests;

/// <summary>
/// A model of a disk and a power cut. It follows a real folder step by step and knows which changes were flushed. A name that is made, moved or removed is sure when a folder it was
/// changed in is flushed; until then it can be kept or lost, each apart from the others. The content of a file is sure when the file was flushed, else it is empty. A move is
/// one change: the file has its old name or its new one. Files that end in <c>.busy</c> are locks and do not count.
/// </summary>
internal sealed class ForgetfulDisk
{
    private readonly string root;
    private readonly Dictionary<string, Item> now = [], sure = [];   // by path under the folder
    private readonly List<Change> open = [];

    public ForgetfulDisk(string root)
    {
        this.root = root;
        foreach (string path in Look()) now[path] = sure[path] = new Item(IsFolder(path), IsFolder(path) ? [] : File.ReadAllBytes(Full(path)));
    }

    /// <summary>Takes in a step that was done.</summary>
    /// <param name="step">Its name, as TxDisk gives it.</param>
    /// <param name="full">Its path.</param>
    public void Step(string step, string full)
    {
        string path = Path.GetRelativePath(root, full);
        HashSet<string> there = [.. Look()];
        if (step == "move")
        {
            // the one file that is gone from where it was
            string from = now.Keys.Single(p => !now[p].Folder && !there.Contains(p));
            Add(new Change([from], path, now[from]));
        }
        else if (step == "write")
        {
            Add(new Change([], path, new Item(false, [])));
        }

        foreach (string gone in now.Keys.Where(p => !there.Contains(p)).ToArray()) Add(new Change([gone], null, null));
        foreach (string made in there.Where(p => !now.ContainsKey(p)).Order(StringComparer.Ordinal)) Add(new Change([], made, new Item(IsFolder(made), [])));
        if (step is "write" or "append" or "flush file") now[path].Bytes = File.ReadAllBytes(full);
        if (step != "flush folder") return;
        string folder = path == "." ? string.Empty : path;
        foreach (Change c in open.Where(c => c.Touches(folder)).ToArray())
        {
            c.Do(sure);
            open.Remove(c);
        }
    }

    /// <summary>Every state that a power cut at this moment can leave.</summary>
    /// <returns>What tells it from another one, which changes were kept, and what makes it in an empty folder.</returns>
    public IEnumerable<(string Print, string Kept, Action<string> Make)> Cut()
    {
        Assert.InRange(open.Count, 0, 12);
        for (int kept = 0; kept < 1 << open.Count; kept++)
        {
            Dictionary<string, Item> left = new(sure);
            Change[] chosen = [.. open.Where((_, i) => (kept & (1 << i)) != 0)];
            foreach (Change c in chosen) c.Do(left);
            // a file whose folder was lost is lost
            IEnumerable<KeyValuePair<string, Item>> reached = left.Where(f => Above(f.Key).All(a => left.TryGetValue(a, out Item? at) && at.Folder));
            (string Path, bool Folder, byte[] Bytes)[] files =
                [.. reached.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (f.Key, f.Value.Folder, f.Value.Bytes))];
            yield return (
                string.Join('|', files.Select(f => f.Path + (f.Folder ? "/" : ":" + Convert.ToHexString(f.Bytes)))),
                $"{chosen.Length} of {open.Count} changes ({string.Join(", ", chosen.Select(c => c.ToString()))})",
                to =>
                {
                    foreach ((string path, bool folder, byte[] bytes) in files)
                    {
                        if (folder) Directory.CreateDirectory(Path.Combine(to, path));
                        else File.WriteAllBytes(Path.Combine(to, path), bytes);
                    }
                }
            );
        }
    }

    private void Add(Change change)
    {
        change.Do(now);
        open.Add(change);
    }

    private IEnumerable<string> Look() => Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Where(p => !p.EndsWith(".busy", StringComparison.Ordinal)).Select(p => Path.GetRelativePath(root, p));

    private string Full(string path) => Path.Combine(root, path);

    private bool IsFolder(string path) => Directory.Exists(Full(path));

    private static IEnumerable<string> Above(string path)
    {
        for (string? at = Path.GetDirectoryName(path); !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at)) yield return at;
    }

    private sealed class Item(bool folder, byte[] bytes)
    {
        public bool Folder => folder;

        public byte[] Bytes { get; set; } = bytes;
    }

    private sealed record Change(string[] Gone, string? Made, Item? What)
    {
        public bool Touches(string folder) => Gone.Append(Made).OfType<string>().Any(p => Path.GetDirectoryName(p) == folder);

        public void Do(Dictionary<string, Item> names)
        {
            foreach (string gone in Gone) names.Remove(gone);
            if (Made is not null) names[Made] = What!;
        }

        public override string ToString() => $"{string.Join(' ', Gone)}>{Made}";
    }
}
