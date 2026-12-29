using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>What taking a proposal over did.</summary>
/// <param name="Written">The files that were written or deleted on the disk.</param>
/// <param name="Skipped">The files that were refused, with the reason.</param>
/// <param name="Edits">The changes that belong in an open editor.</param>
/// <param name="Conflicts">The files that both sides changed in the same place (they are in <paramref name="Skipped"/> too).</param>
public sealed record AssistantApplied(
    IReadOnlyList<string> Written, IReadOnlyList<string> Skipped, IReadOnlyList<AssistantEdit> Edits, IReadOnlyList<AssistantConflict> Conflicts)
{
    /// <summary>The part of the disk.</summary>
    /// <param name="written">The files that were written or deleted.</param>
    /// <param name="skipped">The files that were refused.</param>
    public void Deconstruct(out IReadOnlyList<string> written, out IReadOnlyList<string> skipped) => (written, skipped) = (Written, Skipped);
}

/// <summary>What the person changed since the assistant got its copy.</summary>
/// <param name="Updated">The files of the copy that have the text of now.</param>
/// <param name="Behind">The files that could not be brought up to date, because the proposal changes the same lines.</param>
public sealed record AssistantRefresh(IReadOnlyList<string> Updated, IReadOnlyList<string> Behind)
{
    /// <summary>Nothing changed.</summary>
    public static readonly AssistantRefresh None = new([], []);

    /// <summary>Gets the line for the person, or an empty text.</summary>
    public string Lines => (Updated.Count > 0 ? "Your changes since then go along: " + string.Join(", ", Updated) + "." : string.Empty)
        + (Behind.Count > 0 ? " The assistant still has the older text of " + string.Join(", ", Behind) + ": its proposal changes the same lines." : string.Empty);

    /// <summary>Gets what the model is told, or an empty text.</summary>
    public string NoteForModel =>
        (Updated.Count > 0 ? "\n(The person changed these files since your last answer; your copy has them as they are now: " + string.Join(", ", Updated) + ". Read them again.)" : string.Empty)
        + (Behind.Count > 0 ? "\n(The person also changed lines that your proposal changes in " + string.Join(", ", Behind) + "; your copy does not have that.)" : string.Empty);
}

/// <summary>
/// The part of the copy that knows the open editors. Three texts are kept apart: the file on the disk, the text the copy was given (which can be the one of an
/// editor), and the text of the editor now. A proposal is the change from the second one, and is put on top of the third.
/// </summary>
public sealed partial class AssistantWorkspace
{
    private const int MostNames = 8;
    private const string NotShown = "it is not what was shown any more, look at it again";

    // two spellings of one file on Windows are one file
    private static readonly StringComparison PathCase = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Gets the files that were copied from their editor, because they were not saved.</summary>
    public IReadOnlyList<string> Unsaved { get; private init; } = [];

    /// <summary>Gets the text files that are not in the copy because of their size or the limits (a sound or a picture is not named here).</summary>
    public IReadOnlyList<string> Omitted { get; private init; } = [];

    /// <summary>The sentence for the person about the text files that were left out.</summary>
    /// <returns>The sentence, or an empty text.</returns>
    public string OmittedForPerson() => Omitted.Count == 0 ? string.Empty : $"The assistant cannot see (too big, or past the limits): {Names(Omitted)}.";

    /// <summary>What the model is told about its copy: which files hold work that is not saved, and which ones are missing.</summary>
    /// <returns>The lines, or an empty text.</returns>
    public string NoteForModel() =>
        (Unsaved.Count == 0 ? string.Empty : $"\n(Your copy has these files as the person sees them now, not saved yet: {Names(Unsaved)}.)")
        + (Omitted.Count == 0 ? string.Empty : $"\n(These text files of the project are not in your copy, because of their size: {Names(Omitted)}. Say so when it matters for the answer.)");

    /// <summary>
    /// Brings the copy up to what the person has now (while nothing works in it): the open files as their editors show them, the others as they are on the disk. What
    /// the assistant proposes stays proposed, on top of the newer text; a file where both changed the same lines stays as it was.
    /// </summary>
    /// <param name="editors">The open files.</param>
    /// <returns>What changed.</returns>
    public AssistantRefresh Refresh(IReadOnlyList<AssistantEditor> editors)
    {
        ArgumentNullException.ThrowIfNull(editors);
        lock (Applying)
        {
            List<string> updated = [], behind = [];
            Dictionary<string, Given> start = new(before);
            foreach (string relative in before.Keys.ToList().Concat(editors.Where(e => e.Dirty).Select(e => e.Path)).Distinct(StringComparer.FromComparison(PathCase)))
            {
                try
                {
                    AssistantEditor? open = editors.FirstOrDefault(e => string.Equals(e.Path, relative, PathCase));
                    if (IsAllowedPath(relative) && RefreshOne(relative, open) is { } done) (done ? updated : behind).Add(relative);
                }
                catch (Exception exception) when (exception is AmpleException or IOException or UnauthorizedAccessException)
                {
                    behind.Add(relative);
                }
            }

            // also when only a save was seen: after a restart the disk would else be compared with the file from before it
            if (before.Count != start.Count || before.Any(p => !start.TryGetValue(p.Key, out Given? was) || was != p.Value)) SaveBaseline();
            return new AssistantRefresh(updated, behind);
        }
    }

    // null: nothing new; true: the copy has it; false: the proposal changes the same lines
    private bool? RefreshOne(string relative, AssistantEditor? open)
    {
        PhysicalFileSystem fs = new();
        string target = ProjectPath.Resolve(fs, ProjectRoot, relative), copied = ProjectPath.Resolve(fs, CopyRoot, relative);
        byte[]? disk = File.Exists(target) && !IsLink(target) ? File.ReadAllBytes(target) : null;
        byte[]? now = open is { Dirty: true } ? Utf8.GetBytes(open.Text) : disk;
        if (now is null || now.Length > MaxTrackerBytes || Array.IndexOf(now, (byte)0) >= 0) return null;   // gone from the project: taking over says so
        string? diskNow = open is { Dirty: true } ? disk is null ? string.Empty : Hash(disk) : null;
        if (!before.TryGetValue(relative, out Given? given))
        {
            if (File.Exists(copied)) return false;   // both made a file with this name
            if (before.Count >= MaxFiles) return null;
            Write(CopyRoot, relative, now);
            Keep(relative, now, diskNow);
            return true;
        }

        if (Hash(now) == given.Hash)
        {
            before[relative] = given with { Disk = diskNow };   // saved, or not any more: the same text
            return null;
        }

        byte[]? proposed = File.Exists(copied) ? File.ReadAllBytes(copied) : null;
        if (proposed is null) return false;   // the assistant deleted it
        if (Hash(proposed) != given.Hash)
        {
            if (GivenText(relative) is not { } start || AiDiff.MergeInto(start, TextOf(now), TextOf(proposed)) is not { } both) return false;
            Write(CopyRoot, relative, Utf8.GetBytes(both));
        }
        else
        {
            Write(CopyRoot, relative, now);
        }

        Keep(relative, now, diskNow);
        return true;
    }

    /// <summary>Removes the texts a copy was given.</summary>
    /// <param name="workRoot">The work folder of the task.</param>
    internal static void DeleteGiven(string workRoot)
    {
        string folder = GivenOf(workRoot);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    // next to the work folder, as the baseline: the assistant, which may write the work folder, cannot change what its proposal is compared with
    private static string GivenOf(string workRoot) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(workRoot)) + ".given";

    private static string Names(IReadOnlyList<string> paths) =>
        string.Join(", ", paths.Take(MostNames)) + (paths.Count > MostNames ? $" and {paths.Count - MostNames} more" : string.Empty);

    private static string TextOf(byte[] data)
    {
        using StreamReader reader = new(new MemoryStream(data), Utf8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private string? GivenText(string relative)
    {
        try
        {
            string file = ProjectPath.Resolve(new PhysicalFileSystem(), GivenOf(Root), relative);
            return File.Exists(file) ? TextOf(File.ReadAllBytes(file)) : null;
        }
        catch (Exception exception) when (exception is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Keep(string relative, byte[] data, string? disk)
    {
        before[relative] = new Given(Hash(data), disk);
        Write(GivenOf(Root), relative, data);
    }

    private static void Write(string folder, string relative, byte[] data)
    {
        string file = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));   // the path was checked: it is one of the project
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, data);
    }

    // the proposal on top of the text of the editor; gives the reason when it cannot be
    private string? IntoEditor(string relative, AssistantEditor open, byte[]? data, byte[]? disk, List<AssistantEdit> edits, List<AssistantConflict> conflicts)
    {
        if (data is null) return open.Dirty ? "it has changes that are not saved, so it is not deleted" : "it changed in the project since the assistant started";
        if (!before.TryGetValue(relative, out Given? given)) return "a file with this name appeared in the project since the assistant started";
        string proposed = TextOf(data);
        string? text = null;
        if (open.TakeProposal) text = AiDiff.MergeInto(open.Text, open.Text, proposed);   // the person chose it; the line ends stay the ones of the editor
        else if ((GivenText(relative) ?? (disk is not null && Hash(disk) == given.Hash ? TextOf(disk) : null)) is { } start) text = AiDiff.MergeInto(start, open.Text, proposed);
        if (text is null)
        {
            conflicts.Add(new AssistantConflict(open.Path, open.Text, proposed));
            return "you changed the same lines";
        }

        edits.Add(new AssistantEdit(open.Path, open.Text, text));
        Keep(relative, data, disk is null ? string.Empty : Hash(disk));
        return null;
    }

    // what a file was when it was copied: the hash of the text the copy got, and the hash of the file on the disk when that was another text (empty: there was no file)
    private sealed record Given(string Hash, string? Disk)
    {
        public override string ToString() => Disk is null ? Hash : Hash + ":" + Disk;

        // it comes from a file: null when it is not two hashes
        public static Given? Read(string? text)
        {
            string[] parts = (text ?? string.Empty).Split(':');
            if (parts.Length > 2 || !IsHash(parts[0]) || (parts.Length == 2 && parts[1].Length > 0 && !IsHash(parts[1]))) return null;
            return new Given(parts[0], parts.Length == 2 ? parts[1] : null);
        }
    }

    // makes the copy: the file in view first, then the other open files, then the rest, so the limits never leave out what the person works on
    private sealed class Copying(string project, string copy, string givenFolder)
    {
        private readonly HashSet<string> taken = new(StringComparer.FromComparison(PathCase));
        private long bytes;

        public Dictionary<string, Given> Before { get; } = new(StringComparer.Ordinal);

        public List<string> Unsaved { get; } = [];

        public List<string> Omitted { get; } = [];

        public int Skipped { get; private set; }

        public bool Has(string relative) => taken.Contains(relative);

        public void TakeOpen(IReadOnlyList<AssistantEditor> editors, string? active)
        {
            string first = (active ?? string.Empty).Replace('\\', '/');
            if (first.Length > 0 && !editors.Any(e => string.Equals(e.Path, first, PathCase))) TakeOpen(first, null);
            foreach (AssistantEditor editor in editors.OrderBy(e => string.Equals(e.Path, first, PathCase) ? 0 : e.Dirty ? 1 : 2)) TakeOpen(editor.Path, editor);
        }

        // an open file may be as big as a tracker text: it is what the person asks about
        private void TakeOpen(string relative, AssistantEditor? editor)
        {
            if (!IsAllowedPath(relative) || Has(relative)) return;
            string file;
            try { file = ProjectPath.Resolve(new PhysicalFileSystem(), project, relative); }
            catch (AmpleException) { return; }
            FileInfo info = new(file);
            if (info.Exists && IsLink(file)) return;
            if (editor is not { Dirty: true })
            {
                if (info.Exists) TakeFile(relative, file, info, MaxTrackerBytes);
                return;
            }

            taken.Add(relative);
            byte[] data = Utf8.GetBytes(editor.Text);
            if (!Fits(data.Length, MaxTrackerBytes)) { Omitted.Add(relative); Skipped++; return; }
            Put(relative, data, info.Exists ? Hash(File.ReadAllBytes(file)) : string.Empty);
            Unsaved.Add(relative);
        }

        public void TakeFile(string relative, string file, FileInfo info, int most)
        {
            taken.Add(relative);
            if (IsLink(file)) { Skipped++; return; }
            bool fits = Fits(info.Length, most);
            if (!fits || IsBinary(file))
            {
                Skipped++;
                if (!fits && !IsBinary(file)) Omitted.Add(relative);
                return;
            }

            Put(relative, File.ReadAllBytes(file), null);
        }

        private bool Fits(long length, int most) => length <= most && Before.Count < MaxFiles && bytes + length <= MaxBytes;

        private void Put(string relative, byte[] data, string? disk)
        {
            Write(copy, relative, data);
            Write(givenFolder, relative, data);
            Before[relative] = new Given(Hash(data), disk);
            bytes += data.Length;
        }

        private static bool IsBinary(string file)
        {
            byte[] head = new byte[8192];
            using FileStream stream = File.OpenRead(file);
            int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return Array.IndexOf(head, (byte)0, 0, read) >= 0;
        }
    }
}
