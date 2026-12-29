using System.IO;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block of a song as the outline under the song file lists it.</summary>
/// <param name="Name">The block name.</param>
/// <param name="Type">The block type (the group it is listed in).</param>
/// <param name="Line">The 1-based line of its header.</param>
public sealed record SongOutlineItem(string Name, string Type, int Line)
{
    /// <summary>Gets the group of the song the block is in (its id and its title), or null.</summary>
    public (string Id, string Title)? Group { get; init; }
}

/// <summary>Reads the structure of a song for the outline under its file in the Project panel.</summary>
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
        Dictionary<string, (string, string)> groups = new(StringComparer.Ordinal);
        foreach (BoardGroup g in BlockGroups.FromView(ViewLines.Parse(text))) foreach (string member in g.Members) groups.TryAdd(member, (g.Id, g.Shown));
        return [.. doc.Blocks.Where(b => b.Name.Length > 0).Take(MaxItems)
            .Select(b => new SongOutlineItem(b.Name, b.Type, b.Line) { Group = groups.TryGetValue(b.Name, out (string, string) own) ? own : null })];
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

    /// <summary>Gets or sets what gives the colours of the groups of a song file that is open (AMPLE Metal), or null.</summary>
    internal Func<string, GroupColours?>? GroupColoursOf { get; set; }

    /// <summary>A block under a song file was chosen: the song's full path and the block name.</summary>
    public event Action<string, string>? BlockRequested;

    /// <summary>
    /// Raised by the menu of a block under a song: the song's full path, the block and what is asked (<c>open</c>, <c>rack</c> or the name of another view,
    /// <c>play</c>, <c>duplicate</c>, <c>delete</c>).
    /// </summary>
    public event Action<string, string, string>? BlockActionRequested;

    private IEnumerable<object> BlockItems(Node node)
    {
        System.Windows.Controls.MenuItem Ask(string header, string action) => Item(header, "", () => BlockActionRequested?.Invoke(node.Song, node.Block, action));
        yield return Ask("Open", "open");
        yield return Item("Show in the text", "Enter", () => GoToBlock(node));
        yield return Ask("Show in the rack", "rack");
        foreach (string view in new[] { "Board", "Playlist", "Mixer" }) yield return Ask(view, view);
        yield return Ask("Play on its own", "play");
        yield return new System.Windows.Controls.Separator();
        yield return Item("Copy name", "", () => System.Windows.Clipboard.SetText(node.Block));
        yield return Ask("Duplicate", "duplicate");
        yield return Ask("Delete", "delete");
    }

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
        if (StudioMaterials.On)
        {
            OutlineByGroup(song, path, cached.Items);
            return;
        }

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

    // AMPLE Metal lists a song by its groups, in the order of the song, each with its colour and its count; a block says its type at the right
    private void OutlineByGroup(Node song, string path, IReadOnlyList<SongOutlineItem> items)
    {
        GroupColours? colours = GroupColoursOf?.Invoke(path);
        shownColours[path] = colours;
        Node Row(SongOutlineItem b, Node parent) => new(path + "#block:" + b.Name, b.Name, false, false, parent)
        {
            IsOutline = true,
            Song = path,
            Block = b.Name,
            Aside = b.Type,
            Swatch = colours?.TintOf(b.Name) ?? OtherBlocks,   // one without a colour too, so the names stand under each other
        };
        if (items.All(i => i.Group is null))
        {
            foreach (SongOutlineItem b in items) song.Children.Add(Row(b, song));   // a song without groups has no "other" blocks
            return;
        }

        foreach (IGrouping<(string Id, string Title)?, SongOutlineItem> group in items.GroupBy(i => i.Group).OrderBy(g => g.Key is null))
        {
            Node head = new(GroupKey(path, group.Key?.Id), group.Key?.Title ?? "Other blocks", false, false, song)
            {
                IsOutline = true,
                Song = path,
                Swatch = colours?.OfGroup(group.Key?.Id) ?? OtherBlocks,
                Aside = group.Count().ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            song.Children.Add(head);
            if (!IsOpen(head)) continue;
            foreach (SongOutlineItem b in group) head.Children.Add(Row(b, head));
        }
    }

    private readonly Dictionary<string, GroupColours?> shownColours = new(PathComparer);   // what the rows of a song were drawn with

    /// <summary>Draws the rows again when the colours of an open song are others: a tint or a group changed (AMPLE Metal).</summary>
    /// <param name="path">The song.</param>
    internal void FollowColours(string path)
    {
        if (Normalize(path) is not { } song || !shownColours.TryGetValue(song, out GroupColours? shown)) return;
        GroupColours? now = GroupColoursOf?.Invoke(song);
        if (ReferenceEquals(shown, now)) return;
        shownColours[song] = now;   // a song that is closed in the panel draws no rows, so nothing else would note that these were seen
        Rebuild();
    }

    private static readonly System.Windows.Media.Color OtherBlocks = System.Windows.Media.Color.FromRgb(0x94, 0x8E, 0xA0);

    /// <summary>Gets the names of the rows as they stand, for a test.</summary>
    internal IReadOnlyList<string> RowNames => [.. rows.Select(r => r.Node.Name)];

    private static string GroupKey(string path, string? id) => path + "#group:" + (id ?? "-");

    /// <summary>Opens the blocks of a song under its file, and chooses the row of a block when its group is open (AMPLE Metal); raises no event.</summary>
    /// <param name="path">The song.</param>
    /// <param name="block">The chosen block, or null.</param>
    internal void FollowSong(string path, string? block)
    {
        if (!StudioMaterials.On || root is null || Normalize(path) is not { } song || !IsUnder(song, root) || Find(song) is not { } node) return;
        bool changed = false;
        if (followed.Add(song))
        {
            // once for each song: what the person closes stays closed
            for (Node? at = node; at is not null; at = at.Parent) changed |= expanded.Add(at.FullPath);
        }

        if (block is not null && outlines.TryGetValue(song, out (DateTime Stamp, IReadOnlyList<SongOutlineItem> Items) known) && known.Items.FirstOrDefault(i => i.Name == block) is { } item)
        {
            changed |= expanded.Add(GroupKey(song, item.Group?.Id));
            selectedPath = song + "#block:" + block;
            anchorPath = selectedPath;
            if (!changed) SetSelection([selectedPath]);
            else selection.Clear();
            if (changed) selection.Add(selectedPath);
        }

        if (changed) Rebuild();
    }

    private readonly HashSet<string> followed = new(PathComparer);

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
