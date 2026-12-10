using System.Globalization;
using System.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>One line of a dry run: what happens to one thing.</summary>
/// <param name="Action">What happens ("delete", "move to x", "restore", "remove take").</param>
/// <param name="Path">The project path, take or line it is about.</param>
/// <param name="Bytes">Its size, or null when a size means nothing here.</param>
public sealed record DryRunItem(string Action, string Path, long? Bytes)
{
    /// <summary>Gets the size as people read it, or an empty text.</summary>
    public string SizeText => Bytes is { } b ? ReduxCleanup.Size(b) : string.Empty;
}

/// <summary>
/// The dry run of a dangerous action (todo M12): before takes or caches are cleared, a file is restored, paths are moved or deleted, the person sees what will
/// happen (every item, the counts and the sizes) and chooses. One model for every action, shown by the one <see cref="DryRunWindow"/>; the work itself is done by
/// the caller only after the confirm, from the same plan.
/// </summary>
/// <param name="Title">The window title ("Delete 3 items").</param>
/// <param name="Summary">The sentence on top: what happens, in plain words.</param>
/// <param name="Items">The items (all of them: the window shows the first <see cref="ShownItems"/>).</param>
/// <param name="Notes">What stays, what it means afterwards (each a paragraph).</param>
/// <param name="Choices">The answers that act, the first is the default; Cancel is added after them by the window.</param>
public sealed record DryRunPlan(string Title, string Summary, IReadOnlyList<DryRunItem> Items, IReadOnlyList<string> Notes, IReadOnlyList<string> Choices)
{
    /// <summary>The most items the window lists (the counts and sizes always cover all of them).</summary>
    public const int ShownItems = 2000;

    /// <summary>Gets how many items the plan has.</summary>
    public int Count => Items.Count;

    /// <summary>Gets the bytes of the items whose size is known.</summary>
    public long Bytes => Items.Sum(i => i.Bytes ?? 0);

    /// <summary>Gets whether there is anything to do.</summary>
    public bool HasWork => Items.Count > 0;

    /// <summary>Gets the line of totals ("12 files, 3.4 MB").</summary>
    public string TotalLine
    {
        get
        {
            string count = Counted(Count, "item");
            return Items.Any(i => i.Bytes is not null) ? count + ", " + ReduxCleanup.Size(Bytes) : count;
        }
    }

    /// <summary>The plan of Tools > Clear the takes of this song: every take that goes (by block), what it frees.</summary>
    /// <param name="name">The song's file name.</param>
    /// <param name="plan">The takebank's dry run.</param>
    /// <returns>The plan.</returns>
    public static DryRunPlan ForSongClear(string name, StorageCleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<DryRunItem> items = [.. plan.ByBlock.Select(l => new DryRunItem("remove " + Counted(l.Takes, "take"), l.Name, l.Bytes))];
        if (items.Count == 0 && plan.TakeIds.Count > 0) items.Add(new DryRunItem("remove " + Counted(plan.TakeIds.Count, "take"), name, plan.Bytes));
        return new DryRunPlan(
            "Clear the takes of " + name,
            $"This removes {Counted(plan.TakeIds.Count, "take")} of {name} and frees {ReduxCleanup.Size(plan.Bytes)} on disk.",
            items,
            [
                "Playback stops. The next build or play makes the takes again, which can take a while for a big song.",
                "Chosen, final and baked takes stay. A block with the same name in another song of this project loses its takes too.",
            ],
            ["Clear the takes"]);
    }

    /// <summary>The plan of Tools > Project storage > Clean up: the takes by reason and the temporary folders.</summary>
    /// <param name="plan">The takebank's dry run of the whole project.</param>
    /// <returns>The plan.</returns>
    public static DryRunPlan ForProjectClean(StorageCleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<DryRunItem> items = [.. plan.ByReason.Select(l => new DryRunItem("remove " + Counted(l.Takes, "take"), l.Name, l.Bytes))];
        items.AddRange(plan.TempFolders.Select(f => new DryRunItem("remove folder", f, null)));
        if (plan.TempFolders.Count > 0 && plan.TempBytes > 0) items.Add(new DryRunItem("frees", "the temporary folders", plan.TempBytes));
        return new DryRunPlan(
            "Clean up the project",
            $"This removes {Counted(plan.TakeIds.Count, "take")} and frees {ReduxCleanup.Size(plan.Bytes + plan.TempBytes)}.",
            items,
            [
                $"Protected takes stay ({ReduxCleanup.Size(plan.ProtectedBytes)}); the next build makes the others again.",
                "Sizes are what each line frees. Data that a kept take also uses stays and is not counted.",
                $"Free on the take data disk now {ReduxCleanup.Size(plan.FreeBefore)}, after the clean-up about {ReduxCleanup.Size(plan.FreeAfter)}.",
            ],
            ["Clean up"]);
    }

    /// <summary>The plan of a delete in the Solution Explorer: every file that goes (a folder with what is in it), counted and sized, before anything is deleted.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="relatives">The project paths that were chosen (a path inside a chosen folder counts once).</param>
    /// <returns>The plan.</returns>
    /// <exception cref="AmpleException">A path leaves the project, is a link, does not exist, or there are more than <see cref="StudioSession.MaxTreeFiles"/> files.</exception>
    public static DryRunPlan ForDelete(string root, IReadOnlyList<string> relatives)
    {
        ArgumentNullException.ThrowIfNull(relatives);
        List<DryRunItem> items = [];
        int folders = 0;
        IReadOnlyList<string> outermost = ProjectPathRules.Outermost(relatives);
        foreach (string relative in outermost)
        {
            string full = ProjectPathRules.Resolve(root, relative);   // refuses a way out, the private folder and a link
            if (File.Exists(full)) items.Add(new DryRunItem("delete", relative, new FileInfo(full).Length));
            else if (Directory.Exists(full)) folders += Walk(full, relative, items);
            else throw new AmpleException("AMP5243", $"{relative} does not exist.");
        }

        string what = outermost.Count == 1 ? outermost[0] : Counted(outermost.Count, "item");
        int files = items.Count(i => i.Bytes is not null);
        string summary = $"Delete {what}: {Counted(files, "file")}" + (folders > 0 ? $" in {Counted(folders, "folder")}" : string.Empty)
            + $", {ReduxCleanup.Size(items.Sum(i => i.Bytes ?? 0))}.";
        return new DryRunPlan(
            "Delete " + what,
            summary,
            items,
            ["A folder goes with everything in it. AMPLE Redux keeps a copy of every file, so it can be brought back.", "An open file that is deleted is closed first."],
            ["Delete"]);
    }

    /// <summary>The plan of a move or rename: the paths that move (with their sizes) and the lines of songs and modules that can follow.</summary>
    /// <param name="root">The project folder (for the sizes).</param>
    /// <param name="title">What the move is ("Move 3 items into samples").</param>
    /// <param name="moves">The planned moves.</param>
    /// <returns>The plan.</returns>
    public static DryRunPlan ForMove(string root, string title, IReadOnlyList<ProjectMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        List<DryRunItem> items = [];
        foreach (ProjectMove move in moves) items.Add(new DryRunItem("move to " + move.Destination, move.Source, SizeOf(root, move.Source)));
        List<PathEdit> edits = [.. moves.SelectMany(m => m.Plan.Edits)];
        foreach (PathEdit edit in edits) items.Add(new DryRunItem("line follows: " + edit.New.Trim(), $"{edit.File}:{edit.Line.ToString(CultureInfo.InvariantCulture)}", null));
        string summary = edits.Count == 0
            ? title + ". No song or module names it."
            : $"{title}. {Counted(edits.Count, "line")} in songs and modules name it and can follow.";
        IReadOnlyList<string> choices = edits.Count == 0 ? ["Move"] : ["Move and change the lines", "Move only the files"];
        return new DryRunPlan(title, summary, items, ["An open file that moves is closed and opened again where it went; save its changes first."], choices);
    }

    /// <summary>The plan of a restore from AMPLE Redux: the file, its size now and after, and how many lines change.</summary>
    /// <param name="path">The project path of the file.</param>
    /// <param name="now">Its text now (null when it does not exist).</param>
    /// <param name="restored">The text it gets.</param>
    /// <param name="label">The moment ("ar-12 (before)").</param>
    /// <returns>The plan.</returns>
    public static DryRunPlan ForRestore(string path, string? now, string restored, string label)
    {
        ArgumentNullException.ThrowIfNull(restored);
        int changed = ChangedLines(now ?? string.Empty, restored);
        List<DryRunItem> items = [new DryRunItem("restore (" + Counted(changed, "line") + " change)", path, System.Text.Encoding.UTF8.GetByteCount(restored))];
        return new DryRunPlan(
            "Restore " + System.IO.Path.GetFileName(path),
            $"{path} gets its text of {label}: {Counted(changed, "line")} change.",
            items,
            ["The restore is one new change of the file: Undo takes it back. The file is opened when it is not."],
            ["Restore"]);
    }

    /// <summary>The plan of a cleanup without a list of items (AMPLE Redux): the description and the sizes as notes.</summary>
    /// <param name="title">The title.</param>
    /// <param name="description">The description, paragraphs split by blank lines.</param>
    /// <param name="bytesBefore">The size now.</param>
    /// <param name="bytesAfter">The size after.</param>
    /// <returns>The plan.</returns>
    public static DryRunPlan ForSummary(string title, string description, long bytesBefore, long bytesAfter)
    {
        ArgumentNullException.ThrowIfNull(description);
        string[] paragraphs = description.Split(Environment.NewLine + Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        List<DryRunItem> items = [new DryRunItem("frees", title, Math.Max(0, bytesBefore - bytesAfter))];   // the caller only asks when there is work
        return new DryRunPlan(title, paragraphs.FirstOrDefault() ?? title, items, [.. paragraphs.Skip(1)], ["Clean up"]);
    }

    /// <summary>How many lines differ between two texts (a line by line count plus the difference in length, as the checkpoint names count).</summary>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <returns>The count.</returns>
    public static int ChangedLines(string before, string after)
    {
        string[] a = (before ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string[] b = (after ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int changed = Math.Abs(a.Length - b.Length);
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++) if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) changed++;
        return changed;
    }

    /// <summary>A count with its word ("1 file", "3 files").</summary>
    /// <param name="n">The count.</param>
    /// <param name="one">The word for one.</param>
    /// <returns>The text.</returns>
    public static string Counted(int n, string one) => n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : one + "s");

    // the files of a folder for a delete, the deepest first; a link inside refuses the whole delete (as StudioSession.DeleteAsync does); returns the folders
    private static int Walk(string full, string relative, List<DryRunItem> items)
    {
        int folders = 1;
        foreach (string entry in Directory.EnumerateFileSystemEntries(full).Order(StringComparer.OrdinalIgnoreCase))
        {
            string child = ProjectPathRules.Child(relative, System.IO.Path.GetFileName(entry));
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) throw new AmpleException("AMP5285", $"{child} is a link: delete it on its own first.");
            if (Directory.Exists(entry)) folders += Walk(entry, child, items);
            else items.Add(new DryRunItem("delete", child, new FileInfo(entry).Length));
            if (items.Count > StudioSession.MaxTreeFiles) throw new AmpleException("AMP5285", $"More than {StudioSession.MaxTreeFiles} files: delete them in parts.");
        }

        items.Add(new DryRunItem("delete folder", relative, null));   // a folder goes after what is in it, also when it is empty
        return folders;
    }

    // the size of a file, or of the files of a folder (counted up to the cap of a tree; links are not followed), or null when it cannot be read
    private static long? SizeOf(string root, string relative)
    {
        try
        {
            string full = ProjectPathRules.Resolve(root, relative);
            if (File.Exists(full)) return new FileInfo(full).Length;
            if (!Directory.Exists(full)) return null;
            long bytes = 0;
            int seen = 0;
            Stack<string> folders = new();
            folders.Push(full);
            while (folders.Count > 0 && seen < StudioSession.MaxTreeFiles)
            {
                foreach (FileSystemInfo entry in new DirectoryInfo(folders.Pop()).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo d) folders.Push(d.FullName);
                    else if (entry is FileInfo f) { bytes += f.Length; seen++; }
                }
            }

            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            return null;
        }
    }
}
