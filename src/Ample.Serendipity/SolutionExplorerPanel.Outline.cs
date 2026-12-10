using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block of a song as the outline under the song file lists it.</summary>
/// <param name="Name">The block name.</param>
/// <param name="Type">The block type (the group it is listed in).</param>
/// <param name="Line">The 1-based line of its header.</param>
public sealed record SongOutlineItem(string Name, string Type, int Line);

/// <summary>Reads the structure of a song for the outline under its file in the Solution Explorer.</summary>
public static class SongOutline
{
    /// <summary>The most blocks listed for one song.</summary>
    public const int MaxItems = 2000;

    /// <summary>The biggest song file read for the outline, in bytes.</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>Lists the blocks of a song text in source order (a parse without the project-line rule, so a fragment works too).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<SongOutlineItem> Read(string text, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        AmpleDocument doc = Parser.Parse(text, spec, new ParseOptions { RequireProjectLine = false });
        return [.. doc.Blocks.Where(b => b.Name.Length > 0).Take(MaxItems).Select(b => new SongOutlineItem(b.Name, b.Type, b.Line))];
    }

    /// <summary>Groups the blocks by type (groups by name, the blocks of a group in source order).</summary>
    /// <param name="items">The blocks.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlyList<(string Type, IReadOnlyList<SongOutlineItem> Blocks)> Group(IEnumerable<SongOutlineItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return [.. items.GroupBy(i => i.Type.Length > 0 ? i.Type : "block", StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, (IReadOnlyList<SongOutlineItem>)[.. g]))];
    }
}

public sealed partial class SolutionExplorerPanel
{
    private readonly Dictionary<string, (DateTime Stamp, IReadOnlyList<SongOutlineItem> Items)> outlines = new(PathComparer);
    private readonly HashSet<string> outlineLoading = new(PathComparer);

    /// <summary>Gets or sets the reader of a song file's blocks; it runs off the UI thread (path in, blocks out) and may throw for a file it cannot read.</summary>
    public Func<string, IReadOnlyList<SongOutlineItem>>? OutlineReader { get; set; }

    /// <summary>A block under a song file was chosen: the song's full path and the block name.</summary>
    public event Action<string, string>? BlockRequested;

    private void GoToBlock(Node node)
    {
        if (root is null || !IsUnder(node.Song, root)) return;
        BlockRequested?.Invoke(node.Song, node.Block);
    }

    // Fills the children of an opened song node from the cache; reads the song (off the UI thread) when there is none or the file was saved since.
    private void PrepareOutline(Node song)
    {
        song.Children.Clear();
        string path = song.FullPath;
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        bool have = outlines.TryGetValue(path, out (DateTime Stamp, IReadOnlyList<SongOutlineItem> Items) cached);
        if ((!have || cached.Stamp != stamp) && OutlineReader is { } reader && outlineLoading.Add(path)) Load(path, stamp, reader);
        if (!have) return;   // nothing to show until the first read is done (the next Rebuild shows it)
        foreach ((string type, IReadOnlyList<SongOutlineItem> blocks) in SongOutline.Group(cached.Items))
        {
            Node group = new(path + "#group:" + type, $"{type} ({blocks.Count})", false, false, song) { IsOutline = true, Song = path };
            song.Children.Add(group);
            if (!IsOpen(group)) continue;
            foreach (SongOutlineItem b in blocks)
            {
                group.Children.Add(new Node(path + "#block:" + b.Name, b.Name, false, false, group) { IsOutline = true, Song = path, Block = b.Name });
            }
        }
    }

    private void Load(string path, DateTime stamp, Func<string, IReadOnlyList<SongOutlineItem>> reader)
    {
        string? folder = root;
        _ = Task.Run(() =>
        {
            IReadOnlyList<SongOutlineItem> items;
            try
            {
                items = new FileInfo(path).Length > SongOutline.MaxBytes ? [] : reader(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException or ArgumentException)
            {
                items = [];
            }

            Dispatcher.InvokeAsync(
                () =>
                {
                    outlineLoading.Remove(path);
                    if (!PathComparer.Equals(folder, root)) return;
                    outlines[path] = (stamp, items);
                    Rebuild();
                },
                DispatcherPriority.Background);
        });
    }
}
