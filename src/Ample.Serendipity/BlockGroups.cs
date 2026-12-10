using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>A group of blocks on the board: view data of one song, never part of its text (as on the web: "Groups live in this view; the source is unchanged").</summary>
/// <param name="Id">The id (group-N).</param>
/// <param name="Title">The title.</param>
/// <param name="Members">The blocks in it.</param>
/// <param name="Collapsed">True when the board shows the group as one card (B4); a file from before this field reads as false.</param>
public sealed record BoardGroup(string Id, string Title, IReadOnlyList<string> Members, bool Collapsed = false);

/// <summary>The lines of a group to the blocks outside it: what comes in and what goes out (the ports of the group on the web).</summary>
/// <param name="Ins">The links from outside to a member.</param>
/// <param name="Outs">The links from a member to outside.</param>
public sealed record GroupLines(IReadOnlyList<GraphLink> Ins, IReadOnlyList<GraphLink> Outs);

/// <summary>
/// The groups of a song, as the web keeps them (web/app/graph.js groupBlocks, ungroup, pruneGroups, containerView): two or more blocks that are in no group yet make one, an
/// ungroup only removes the grouping, a group whose blocks are gone shrinks and goes below two. Pure; <see cref="GroupStore"/> keeps them on disk.
/// </summary>
public static class BlockGroups
{
    /// <summary>Makes a group of the chosen blocks that exist and are in no group yet.</summary>
    /// <param name="groups">The groups now.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="chosen">The chosen blocks.</param>
    /// <returns>The new groups and the new group, or the reason it was refused.</returns>
    public static (IReadOnlyList<BoardGroup>? Groups, BoardGroup? Made, string? Error) Group(IReadOnlyList<BoardGroup> groups, IEnumerable<string> blocks, IEnumerable<string> chosen)
    {
        ArgumentNullException.ThrowIfNull(groups);
        HashSet<string> taken = new(groups.SelectMany(g => g.Members), StringComparer.Ordinal);
        HashSet<string> wanted = new(chosen ?? [], StringComparer.Ordinal);
        List<string> members = [.. (blocks ?? []).Where(b => wanted.Contains(b) && !taken.Contains(b)).Distinct(StringComparer.Ordinal)];
        if (members.Count < 2) return (null, null, "Select two or more blocks that are not in a group yet.");
        int n = 1;
        while (groups.Any(g => g.Id == $"group-{n}")) n++;
        BoardGroup made = new($"group-{n}", $"Group {n}", members);
        return ([.. groups, made], made, null);
    }

    /// <summary>The longest title of a group.</summary>
    public const int MaxTitle = 60;

    /// <summary>Gives a group another title (B4): trimmed, one line, 1 to <see cref="MaxTitle"/> characters, and not the title of another group.</summary>
    /// <param name="groups">The groups now.</param>
    /// <param name="id">The group.</param>
    /// <param name="title">The title that was typed.</param>
    /// <returns>The new groups, or null and what is wrong.</returns>
    public static (IReadOnlyList<BoardGroup>? Groups, string? Error) Rename(IReadOnlyList<BoardGroup> groups, string id, string? title)
    {
        ArgumentNullException.ThrowIfNull(groups);
        string clean = string.Concat((title ?? string.Empty).Where(c => !char.IsControl(c))).Trim();
        if (clean.Length == 0) return (null, "A group needs a title.");
        if (clean.Length > MaxTitle) return (null, $"A title has at most {MaxTitle} characters.");
        if (groups.All(g => g.Id != id)) return (null, "That group no longer exists.");
        if (groups.Any(g => g.Id != id && string.Equals(g.Title, clean, StringComparison.OrdinalIgnoreCase))) return (null, "Another group has that title.");
        return ([.. groups.Select(g => g.Id == id ? g with { Title = clean } : g)], null);
    }

    /// <summary>Collapses a group to one card on the board, or expands it again (B4).</summary>
    /// <param name="groups">The groups now.</param>
    /// <param name="id">The group.</param>
    /// <param name="collapsed">True to collapse.</param>
    /// <returns>The new groups (the same ones when the group is unknown).</returns>
    public static IReadOnlyList<BoardGroup> SetCollapsed(IReadOnlyList<BoardGroup> groups, string id, bool collapsed) =>
        [.. (groups ?? []).Select(g => g.Id == id ? g with { Collapsed = collapsed } : g)];

    /// <summary>The board of a song with its collapsed groups drawn as one card each (B4).</summary>
    /// <param name="graph">The whole graph.</param>
    /// <param name="groups">The groups (pruned to the blocks of the song).</param>
    /// <returns>The graph the board shows.</returns>
    public static BlockGraph WithCards(BlockGraph graph, IReadOnlyList<BoardGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.WithGroupCards([.. (groups ?? []).Where(g => g.Collapsed).Select(g => (g.Id, g.Title, g.Members))]);
    }

    /// <summary>Removes a group (its blocks stay where they are).</summary>
    /// <param name="groups">The groups now.</param>
    /// <param name="id">The group.</param>
    /// <returns>The groups without it.</returns>
    public static IReadOnlyList<BoardGroup> Ungroup(IReadOnlyList<BoardGroup> groups, string id) => [.. (groups ?? []).Where(g => g.Id != id)];

    /// <summary>Drops members that no longer exist (deleted or renamed in the source) and groups with fewer than two members.</summary>
    /// <param name="groups">The groups.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>The groups that still hold.</returns>
    public static IReadOnlyList<BoardGroup> Prune(IReadOnlyList<BoardGroup> groups, IEnumerable<string> blocks)
    {
        HashSet<string> names = new(blocks ?? [], StringComparer.Ordinal);
        return [.. (groups ?? []).Select(g => g with { Members = [.. g.Members.Where(names.Contains)] }).Where(g => g.Members.Count >= 2)];
    }

    /// <summary>The group a block is in, or null.</summary>
    /// <param name="groups">The groups.</param>
    /// <param name="block">The block.</param>
    /// <returns>The group.</returns>
    public static BoardGroup? Of(IReadOnlyList<BoardGroup> groups, string block) => (groups ?? []).FirstOrDefault(g => g.Members.Contains(block));

    /// <summary>The lines of a group to the outside: the links that cross its edge.</summary>
    /// <param name="group">The group.</param>
    /// <param name="links">The links of the song.</param>
    /// <returns>The lines in and out.</returns>
    public static GroupLines Lines(BoardGroup group, IEnumerable<GraphLink> links)
    {
        ArgumentNullException.ThrowIfNull(group);
        HashSet<string> inside = new(group.Members, StringComparer.Ordinal);
        List<GraphLink> all = [.. links ?? []];
        return new GroupLines(
            [.. all.Where(l => !inside.Contains(l.From) && inside.Contains(l.To))],
            [.. all.Where(l => inside.Contains(l.From) && !inside.Contains(l.To))]);
    }

    /// <summary>A short text of the lines of a group: "2 in, 1 out".</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The text.</returns>
    public static string LinesText(GroupLines lines) => $"{lines?.Ins.Count ?? 0} in, {lines?.Outs.Count ?? 0} out";
}

/// <summary>
/// Keeps the groups of the songs of one project on disk, outside the project and outside Redux (view data, like the recovery drafts): one JSON file per song, named by a hash
/// of its project path, in a folder named by a hash of the project folder. A file that cannot be read gives no groups.
/// </summary>
/// <param name="folder">The folder of this project.</param>
public sealed class GroupStore(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The most groups that are kept for a song (more is not read).</summary>
    public const int MaxGroups = 500;

    /// <summary>Gets the folder.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets the folder of the groups of a project, under the Studio's own folder.</summary>
    /// <param name="studioFolder">The Studio's own folder.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderFor(string studioFolder, string projectRoot) =>
        Path.Combine(studioFolder, "groups", ReduxPatch.Hash(Path.GetFullPath(projectRoot).ToUpperInvariant())[..24]);

    private string FileOf(string relativePath) => Path.Combine(Folder, ReduxPatch.Hash(relativePath ?? string.Empty)[..32] + ".json");

    /// <summary>The groups of a song (none when there is no file or it cannot be read).</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <returns>The groups.</returns>
    public IReadOnlyList<BoardGroup> Load(string relativePath)
    {
        try
        {
            string file = FileOf(relativePath);
            if (!File.Exists(file) || new FileInfo(file).Length > 4_000_000) return [];
            List<BoardGroup>? read = JsonSerializer.Deserialize<List<BoardGroup>>(File.ReadAllText(file), Json);
            return [.. (read ?? []).Where(g => g is { Id.Length: > 0, Title: not null, Members: not null }).Take(MaxGroups)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    /// <summary>Writes the groups of a song (through a temporary file); no groups removes the file.</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <param name="groups">The groups.</param>
    /// <returns>True when it was written.</returns>
    public bool Save(string relativePath, IReadOnlyList<BoardGroup> groups)
    {
        try
        {
            string file = FileOf(relativePath);
            if (groups is not { Count: > 0 })
            {
                if (File.Exists(file)) File.Delete(file);
                return true;
            }

            Directory.CreateDirectory(Folder);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(groups.Take(MaxGroups)));
            SafeFile.MoveOver(temp, file);   // a scanner may hold the new file for a moment, as with the settings, breakpoints and drafts
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
