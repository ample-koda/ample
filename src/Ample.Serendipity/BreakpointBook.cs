using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>The breakpoints of one file as they are kept on disk.</summary>
/// <param name="Path">The project path of the file (forward slashes).</param>
/// <param name="Lines">The 1-based lines.</param>
/// <param name="Conditions">The condition of some lines (the line as text, then the condition; see DebugCondition), or null.</param>
public sealed record BreakpointFile(string Path, IReadOnlyList<int> Lines, IReadOnlyDictionary<string, string>? Conditions = null);

/// <summary>
/// The breakpoints of the files of one project (plan/native-studio-build-log.md BL6): set in the gutter of the Source editor on a line of helper code (a song or
/// a component file), used by a Debug build. They are view data of the person, never part of the song text: one JSON file per song or component, named by a hash
/// of its project path, in a folder of the Studio's own (named by a hash of the project folder), like the board's groups (<see cref="GroupStore"/>). A file that
/// cannot be read gives no breakpoints. Lines follow edits of the text (<see cref="Follow"/>). Used on the UI thread.
/// </summary>
public sealed class BreakpointBook
{
    /// <summary>The most breakpoints kept for a file.</summary>
    public const int MaxPerFile = 1000;

    /// <summary>The most files read back for a Debug build.</summary>
    public const int MaxFiles = 2000;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<string, SortedSet<int>> byFile = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, string>> conditionsByFile = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="BreakpointBook"/> class.</summary>
    /// <param name="folder">The folder of this project (see <see cref="FolderFor"/>), or null to keep nothing on disk.</param>
    /// <param name="projectRoot">The project folder.</param>
    public BreakpointBook(string? folder, string projectRoot)
    {
        Folder = folder;
        ProjectRoot = Path.GetFullPath(projectRoot);
    }

    /// <summary>Raised with the full path of a file whose breakpoints changed.</summary>
    public event Action<string>? Changed;

    /// <summary>Gets the folder on disk, or null.</summary>
    public string? Folder { get; }

    /// <summary>Gets the project folder.</summary>
    public string ProjectRoot { get; }

    /// <summary>Gets the folder of the breakpoints of a project, under the Studio's own folder.</summary>
    /// <param name="studioFolder">The Studio's own folder.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderFor(string studioFolder, string projectRoot) =>
        Path.Combine(studioFolder, "breakpoints", ReduxPatch.Hash(Path.GetFullPath(projectRoot).ToUpperInvariant())[..24]);

    /// <summary>The breakpoints of a file, in order.</summary>
    /// <param name="fullPath">The file.</param>
    /// <returns>The lines.</returns>
    public IReadOnlyList<int> LinesOf(string fullPath) => [.. SetOf(fullPath)];

    /// <summary>Sets or removes the breakpoint on a line.</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="line">The 1-based line.</param>
    /// <returns>True when the line has a breakpoint now.</returns>
    public bool Toggle(string fullPath, int line)
    {
        if (line < 1) return false;
        SortedSet<int> set = SetOf(fullPath);
        bool now = set.Remove(line) ? false : set.Count < MaxPerFile && set.Add(line);
        if (!now) ConditionsOf(fullPath, create: false)?.Remove(line);
        Store(fullPath, set);
        return now;
    }

    /// <summary>The condition of a breakpoint, or empty.</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="line">The 1-based line.</param>
    /// <returns>The condition text.</returns>
    public string ConditionAt(string fullPath, int line) => ConditionsOf(fullPath, create: false)?.GetValueOrDefault(line) ?? string.Empty;

    /// <summary>The conditions of a file by line.</summary>
    /// <param name="fullPath">The file.</param>
    /// <returns>The conditions.</returns>
    public IReadOnlyDictionary<int, string> ConditionsOfFile(string fullPath) => new Dictionary<int, string>(ConditionsOf(fullPath, create: false) ?? []);

    /// <summary>Sets (or clears, with empty text) the condition of the breakpoint on a line; the line gets a breakpoint when it has none.</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="condition">The condition, or empty for none.</param>
    public void SetCondition(string fullPath, int line, string? condition)
    {
        if (line < 1) return;
        SortedSet<int> set = SetOf(fullPath);
        if (set.Count < MaxPerFile) set.Add(line);
        Dictionary<int, string> map = ConditionsOf(fullPath, create: true)!;
        if (string.IsNullOrWhiteSpace(condition)) map.Remove(line);
        else map[line] = condition.Trim();
        Store(fullPath, set);
    }

    /// <summary>Moves the breakpoints and their conditions of a file after its text changed (see FollowMap).</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="oldText">The old text.</param>
    /// <param name="newText">The new text.</param>
    public void Follow(string fullPath, string oldText, string newText)
    {
        SortedSet<int> set = SetOf(fullPath);
        if (set.Count == 0) return;
        Dictionary<int, int> map = FollowMap(set, oldText, newText);
        Dictionary<int, string>? conditions = ConditionsOf(fullPath, create: false);
        Dictionary<int, string> moved = [];
        if (conditions is not null) foreach ((int line, string text) in conditions) if (map.TryGetValue(line, out int to)) moved[to] = text;
        SortedSet<int> next = [.. set.Where(map.ContainsKey).Select(l => map[l])];
        if (set.SetEquals(next) && (conditions is null || conditions.Count == moved.Count && conditions.All(c => moved.GetValueOrDefault(c.Key) == c.Value))) return;
        set.Clear();
        set.UnionWith(next);
        if (conditions is not null)
        {
            conditions.Clear();
            foreach ((int line, string text) in moved) conditions[line] = text;
        }

        Store(fullPath, set);
    }

    /// <summary>Replaces the breakpoints of a file (an edit moved them); nothing happens when they are the same.</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="lines">The lines.</param>
    public void Set(string fullPath, IEnumerable<int> lines)
    {
        SortedSet<int> set = SetOf(fullPath);
        SortedSet<int> next = [.. (lines ?? []).Where(l => l > 0).Take(MaxPerFile)];
        if (set.SetEquals(next)) return;
        set.Clear();
        set.UnionWith(next);
        if (ConditionsOf(fullPath, create: false) is { } kept) foreach (int gone in kept.Keys.Where(l => !set.Contains(l)).ToList()) kept.Remove(gone);
        Store(fullPath, set);
    }

    /// <summary>Removes every breakpoint of the project (also of files that are not open).</summary>
    /// <returns>How many were removed.</returns>
    public int ClearAll()
    {
        int removed = 0;
        foreach ((string file, IReadOnlyList<int> lines) in All())
        {
            removed += lines.Count;
            Set(file, []);
        }

        return removed;
    }

    /// <summary>Every file of the project that has breakpoints: the ones in memory and the ones on disk (a file that left the project is skipped).</summary>
    /// <returns>The full paths and their lines.</returns>
    public IReadOnlyList<(string File, IReadOnlyList<int> Lines)> All()
    {
        if (Folder is not null && Directory.Exists(Folder))
        {
            try
            {
                foreach (string stored in Directory.EnumerateFiles(Folder, "*.json").Take(MaxFiles))
                {
                    if (Read(stored) is not { } kept || FullOf(kept.Path) is not { } full || byFile.ContainsKey(full)) continue;
                    byFile[full] = [.. kept.Lines.Where(l => l > 0).Take(MaxPerFile)];
                    conditionsByFile[full] = ConditionsRead(kept, byFile[full]);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // what could be read is used
            }
        }

        return [.. byFile.Where(p => p.Value.Count > 0).Select(p => (p.Key, (IReadOnlyList<int>)[.. p.Value]))];
    }

    /// <summary>
    /// Where breakpoints go after the text changed: a line that is the same in both texts keeps its breakpoint at its new number, a line that was changed
    /// (typed on) keeps it on the line that took its place, a line that was removed loses it.
    /// </summary>
    /// <param name="lines">The breakpoints in the old text.</param>
    /// <param name="oldText">The old text.</param>
    /// <param name="newText">The new text.</param>
    /// <returns>The breakpoints in the new text, in order.</returns>
    public static IReadOnlyList<int> Follow(IEnumerable<int> lines, string oldText, string newText)
    {
        List<int> wanted = [.. (lines ?? []).Distinct()];
        if (wanted.Count == 0) return [];
        Dictionary<int, int> map = FollowMap(wanted, oldText, newText);
        return [.. wanted.Where(map.ContainsKey).Select(l => map[l]).Distinct().Order()];
    }

    /// <summary>Where each line goes after the text changed (a line that is gone is missing from the result).</summary>
    /// <param name="lines">The lines of the old text.</param>
    /// <param name="oldText">The old text.</param>
    /// <param name="newText">The new text.</param>
    /// <returns>Old line to new line.</returns>
    public static Dictionary<int, int> FollowMap(IEnumerable<int> lines, string oldText, string newText)
    {
        List<int> wanted = [.. (lines ?? []).Distinct()];
        if (string.Equals(oldText, newText, StringComparison.Ordinal)) return wanted.ToDictionary(l => l, l => l);
        Dictionary<int, int> map = [];
        List<DiffLine> diff = LineDiff.Compute(oldText ?? string.Empty, newText ?? string.Empty);
        for (int i = 0; i < diff.Count;)
        {
            if (diff[i].Kind == DiffKind.Same)
            {
                map[diff[i].OldNumber] = diff[i].NewNumber;
                i++;
                continue;
            }

            // a run of changed lines: the k-th old line goes to the k-th new line of the run, old lines past the new ones are gone
            List<int> olds = [], news = [];
            for (; i < diff.Count && diff[i].Kind != DiffKind.Same; i++)
            {
                if (diff[i].Kind == DiffKind.Old) olds.Add(diff[i].OldNumber);
                else news.Add(diff[i].NewNumber);
            }

            for (int k = 0; k < olds.Count && k < news.Count; k++) map[olds[k]] = news[k];
        }

        return map;
    }

    private Dictionary<int, string>? ConditionsOf(string fullPath, bool create)
    {
        string full = Path.GetFullPath(fullPath);
        _ = SetOf(fullPath);   // reads the file of the breakpoints, with its conditions, once
        if (conditionsByFile.TryGetValue(full, out Dictionary<int, string>? map)) return map;
        if (!create) return null;
        map = [];
        conditionsByFile[full] = map;
        return map;
    }

    private SortedSet<int> SetOf(string fullPath)
    {
        string full = Path.GetFullPath(fullPath);
        if (byFile.TryGetValue(full, out SortedSet<int>? set)) return set;
        set = [];
        if (RelativeOf(full) is { } relative && Folder is not null && Read(FileOf(relative)) is { } kept)
        {
            set.UnionWith(kept.Lines.Where(l => l > 0).Take(MaxPerFile));
            conditionsByFile[full] = ConditionsRead(kept, set);
        }

        byFile[full] = set;
        return set;
    }

    private void Store(string fullPath, SortedSet<int> set)
    {
        string full = Path.GetFullPath(fullPath);
        if (RelativeOf(full) is { } relative && Folder is not null) Write(FileOf(relative), new BreakpointFile(relative, [.. set], ConditionsText(full, set)));
        Changed?.Invoke(full);
    }

    private static Dictionary<int, string> ConditionsRead(BreakpointFile kept, SortedSet<int> lines)
    {
        Dictionary<int, string> map = [];
        foreach ((string key, string text) in kept.Conditions ?? new Dictionary<string, string>())
        {
            bool number = int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int line);
            if (number && lines.Contains(line) && text.Length is > 0 and <= 500) map[line] = text;
        }

        return map;
    }

    private Dictionary<string, string>? ConditionsText(string full, SortedSet<int> lines)
    {
        if (!conditionsByFile.TryGetValue(full, out Dictionary<int, string>? map)) return null;
        Dictionary<string, string> text = map.Where(c => lines.Contains(c.Key)).ToDictionary(c => c.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), c => c.Value);
        return text.Count == 0 ? null : text;
    }

    // the project path of a file of the project, or null for a file outside it (its breakpoints live only in memory)
    private string? RelativeOf(string full)
    {
        if (!Ample.Audio.IO.ProjectPath.IsInside(ProjectRoot, full)) return null;
        string relative = Path.GetRelativePath(ProjectRoot, full).Replace('\\', '/');
        return relative.Length == 0 || relative == "." || Ample.Audio.IO.ProjectPath.IsPrivate(relative) ? null : relative;
    }

    // a stored path is text from a file: it is resolved inside the project (links that lead out are refused), never joined onto the folder
    private string? FullOf(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Ample.Audio.IO.ProjectPath.IsPrivate(relative)) return null;
        try
        {
            return Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), ProjectRoot, relative);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string FileOf(string relative) => Path.Combine(Folder!, ReduxPatch.Hash(relative)[..32] + ".json");

    private static BreakpointFile? Read(string file)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 1_000_000) return null;
            BreakpointFile? kept = JsonSerializer.Deserialize<BreakpointFile>(File.ReadAllText(file), Json);
            return kept is { Path.Length: > 0, Lines: not null } ? kept : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void Write(string file, BreakpointFile kept)
    {
        try
        {
            if (kept.Lines.Count == 0)
            {
                if (File.Exists(file)) File.Delete(file);
                return;
            }

            Directory.CreateDirectory(Folder!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(kept));
            SafeFile.MoveOver(temp, file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the breakpoints stay in memory for this session
        }
    }
}
