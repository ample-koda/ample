using System.IO;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// The temporary copy of a project that the assistant works in (plan/native-studio-gaps.md R1): the real project is not touched before the person accepts.
/// <see cref="Create"/> copies the text files of the project (not its private folder, no links, no big or binary files), remembers what each one looked like,
/// <see cref="Changes"/> compares the copy with that, and <see cref="Apply"/> writes the chosen changes into the project, refusing a file that changed in the
/// project in the meantime. Every path from the copy goes through <see cref="ProjectPath"/> twice (once to read it, once to write it).
/// </summary>
public sealed class AssistantWorkspace
{
    // the check of a file and the write after it are one step, also when two assistants are accepted at the same moment
    private static readonly object Applying = new();

    /// <summary>The largest file that is copied.</summary>
    public const int MaxFileBytes = 512 * 1024;

    /// <summary>The largest tracker text: a whole module of notes is one file.</summary>
    public const int MaxTrackerBytes = 4 * 1024 * 1024;

    /// <summary>The most files that are copied.</summary>
    public const int MaxFiles = 2000;

    /// <summary>The most bytes that are copied in all.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>The name of the folder of the copy inside the work folder (what the assistant sees as its project).</summary>
    public const string CopyName = "project";

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { ".git", ".vs", "bin", "obj", "node_modules", ".ample" };
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly Dictionary<string, string> before;   // relative path (with /) -> hash of the text when copied

    private AssistantWorkspace(string projectRoot, string root, Dictionary<string, string> before, int skipped)
    {
        ProjectRoot = projectRoot;
        Root = root;
        this.before = before;
        Skipped = skipped;
    }

    /// <summary>The real project.</summary>
    public string ProjectRoot { get; }

    /// <summary>The work folder of the task (the copy lies inside it; the assistant may also keep scratch files there).</summary>
    public string Root { get; }

    /// <summary>The copy of the project the assistant edits.</summary>
    public string CopyRoot => Path.Combine(Root, CopyName);

    /// <summary>The number of files that were left out (too big, binary, or past the limits).</summary>
    public int Skipped { get; }

    /// <summary>Copies the project into <paramref name="workRoot"/> (a new folder).</summary>
    public static AssistantWorkspace Create(string projectRoot, string workRoot)
    {
        string project = Path.GetFullPath(projectRoot);
        string root = Path.GetFullPath(workRoot);
        if (!Directory.Exists(project)) throw new AssistantException("The project folder is not there.");
        if (ProjectPath.IsInside(project, root) || ProjectPath.IsInside(root, project)) throw new AssistantException("The work folder of the assistant must lie outside the project.");
        string copy = Path.Combine(root, CopyName);
        Directory.CreateDirectory(copy);
        Dictionary<string, string> before = new(StringComparer.Ordinal);
        int skipped = 0;
        long bytes = 0;
        Stack<string> folders = new();
        folders.Push(project);
        while (folders.Count > 0)
        {
            string folder = folders.Pop();
            foreach (string directory in Directory.EnumerateDirectories(folder))
            {
                if (SkippedFolders.Contains(Path.GetFileName(directory)) || SteersAnAssistant(Path.GetFileName(directory)) || IsLink(directory)) continue;
                folders.Push(directory);
            }

            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (SteersAnAssistant(Path.GetFileName(file))) continue;
                FileInfo info = new(file);
                if (IsLink(file) || info.Length > MostBytes(file) || before.Count >= MaxFiles || bytes + info.Length > MaxBytes) { skipped++; continue; }
                byte[] data = File.ReadAllBytes(file);
                if (Array.IndexOf(data, (byte)0, 0, Math.Min(data.Length, 8192)) >= 0) { skipped++; continue; }   // binary
                string relative = Path.GetRelativePath(project, file).Replace('\\', '/');
                string target = Path.Combine(copy, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, data);
                before[relative] = Hash(data);
                bytes += data.Length;
            }
        }

        AssistantWorkspace made = new(project, root, before, skipped);
        made.SaveBaseline();   // R1: a copy outlives a restart of the Studio, with what it was compared with
        return made;
    }

    /// <summary>
    /// Opens a copy that an earlier run of the Studio made (R1: a conversation that survives a restart), with the baseline it saved. Every saved path must be one
    /// the assistant may change and every hash one of SHA-256 (the file is text from disk); otherwise the copy is refused and its conversation cannot be resumed.
    /// </summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="workRoot">The work folder of the task.</param>
    /// <returns>The copy.</returns>
    public static AssistantWorkspace Open(string projectRoot, string workRoot)
    {
        string project = Path.GetFullPath(projectRoot);
        string root = Path.GetFullPath(workRoot);
        if (ProjectPath.IsInside(project, root) || ProjectPath.IsInside(root, project)) throw new AssistantException("The work folder of the assistant must lie outside the project.");
        string file = BaselineOf(root);
        if (!Directory.Exists(Path.Combine(root, CopyName)) || !File.Exists(file)) throw new AssistantException("The copy of this conversation is gone.");
        Dictionary<string, string>? saved;
        try
        {
            saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            throw new AssistantException("The copy of this conversation cannot be read: " + exception.Message);
        }

        if (saved is null || saved.Count > MaxFiles || saved.Any(p => !IsAllowedPath(p.Key) || !IsHash(p.Value))) throw new AssistantException("The copy of this conversation is not valid.");
        return new AssistantWorkspace(project, root, new Dictionary<string, string>(saved, StringComparer.Ordinal), 0);
    }

    /// <summary>
    /// The file that keeps what the copy is compared with: next to the work folder, not in it, so Codex (whose sandbox may write the work folder) cannot change it.
    /// </summary>
    /// <param name="workRoot">The work folder of the task.</param>
    /// <returns>The file.</returns>
    public static string BaselineOf(string workRoot) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(workRoot)) + ".baseline.json";

    private void SaveBaseline()
    {
        string file = BaselineOf(Root);
        Ample.Audio.IO.AtomicFile.ReplaceText(file, System.Text.Json.JsonSerializer.Serialize(before));
    }

    private static bool IsHash(string? text) => text is { Length: 64 } && text.All(c => char.IsAsciiDigit(c) || c is >= 'A' and <= 'F');

    /// <summary>What the assistant changed in the copy, as it differs from what was copied (new, changed and deleted text files).</summary>
    public IReadOnlyList<AssistantChange> Changes()
    {
        string copy = CopyRoot;
        List<AssistantChange> changes = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (Directory.Exists(copy))
        {
            foreach (string file in Ample.Audio.IO.LinkWalk.Files(copy))
            {
                if (IsLink(file)) continue;
                string relative = Path.GetRelativePath(copy, file).Replace('\\', '/');
                if (!IsAllowedPath(relative)) continue;
                seen.Add(relative);
                byte[] data = File.ReadAllBytes(file);
                bool known = before.TryGetValue(relative, out string? hash);
                if (known && hash == Hash(data)) continue;
                if (!known && IsFetchedAudio(relative) && data.Length <= MaxFetchedBytes)
                {
                    changes.Add(new AssistantChange(relative, "added", 0, 0, string.Empty, $"+++ {relative}\n(audio file, {data.Length / 1024} KB)"));
                    continue;
                }

                if (!known && IsNewSound(relative, data))
                {
                    changes.Add(new AssistantChange(relative, "added", 0, 0, string.Empty, $"+++ {relative}\n(sound, {data.Length / 1024} KB)"));
                    continue;
                }

                if (data.Length > MostBytes(relative) || Array.IndexOf(data, (byte)0, 0, Math.Min(data.Length, 8192)) >= 0) continue;   // not text: not offered
                string oldText = known ? OriginalText(relative) : string.Empty;
                changes.Add(Describe(relative, known ? "modified" : "added", oldText, Utf8.GetString(data)));
            }
        }

        foreach (string relative in before.Keys.Where(k => !seen.Contains(k)))
        {
            changes.Add(Describe(relative, "deleted", OriginalText(relative), string.Empty));
        }

        return [.. changes.OrderBy(c => c.Path, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Writes the changes of <paramref name="paths"/> into the project. A file that the project has changed since the copy was made (or that appeared in the
    /// project meanwhile) is not written: the answer lists it in <c>Skipped</c>, so the person decides and nothing is overwritten without a word.
    /// </summary>
    /// <returns>The files that were written or deleted, and the ones that were refused with a reason.</returns>
    public (IReadOnlyList<string> Written, IReadOnlyList<string> Skipped) Apply(IEnumerable<string> paths)
    {
        lock (Applying) return ApplyAlone(paths);
    }

    private (IReadOnlyList<string> Written, IReadOnlyList<string> Skipped) ApplyAlone(IEnumerable<string> paths)
    {
        List<string> written = [];
        List<string> skipped = [];
        PhysicalFileSystem fs = new();
        foreach (string relative in paths.Distinct(StringComparer.Ordinal))
        {
            string? reason = null;
            try
            {
                if (!IsAllowedPath(relative)) { skipped.Add($"{relative}: not a path the assistant may change"); continue; }
                string target = ProjectPath.Resolve(fs, ProjectRoot, relative);
                string source = ProjectPath.Resolve(fs, CopyRoot, relative);
                bool known = before.TryGetValue(relative, out string? hash);
                bool exists = File.Exists(target);
                if (known && (!exists || Hash(File.ReadAllBytes(target)) != hash)) reason = "it changed in the project since the assistant started";
                else if (!known && exists) reason = "a file with this name appeared in the project since the assistant started";
                if (reason is not null) { skipped.Add($"{relative}: {reason}"); continue; }
                if (!File.Exists(source))
                {
                    if (exists) File.Delete(target);   // the assistant deleted it
                    before.Remove(relative);
                }
                else
                {
                    byte[] data = File.ReadAllBytes(source);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    AtomicFile.WriteNew(target, data, overwrite: true);   // never a fixed temporary name in the project (issue #1841)
                    before[relative] = Hash(data);   // what the project has now is what the copy is compared with from here on
                }

                written.Add(relative);
            }
            catch (Exception exception) when (exception is AmpleException or IOException or UnauthorizedAccessException)
            {
                skipped.Add($"{relative}: {exception.Message}");
            }
        }

        if (written.Count > 0)
        {
            try { SaveBaseline(); }   // the new baseline counts after a restart too
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { skipped.Add("the copy could not note what was taken over: " + exception.Message); }
        }

        return (written, skipped);
    }

    /// <summary>Removes the work folder (the copy and everything the assistant kept there).</summary>
    public void Delete()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
            if (File.Exists(BaselineOf(Root))) File.Delete(BaselineOf(Root));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // a file is still held by a program: the folder is left for the next clean-up
        }
    }

    /// <summary>
    /// A file or folder that gives an assistant instructions, hooks or programs to start (finding 72): it is never copied, never written by the assistant and never taken over.
    /// </summary>
    public static bool SteersAnAssistant(string name) =>
        name is not null && (name.Equals(".claude", StringComparison.OrdinalIgnoreCase) || name.Equals(".mcp.json", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CLAUDE.md", StringComparison.OrdinalIgnoreCase) || name.Equals("CLAUDE.local.md", StringComparison.OrdinalIgnoreCase)
            || name.Equals(".codex", StringComparison.OrdinalIgnoreCase));

    /// <summary>The folder a fetched sample lands in.</summary>
    public const string FetchedFolder = "assets/web/";

    /// <summary>The largest fetched sample.</summary>
    public const int MaxFetchedBytes = 25_000_000;

    /// <summary>Whether a new file is a fetched sample: audio under <see cref="FetchedFolder"/>. Next to it a proposal only carries <see cref="IsNewSound"/>.</summary>
    public static bool IsFetchedAudio(string relative) =>
        relative is not null && (relative.StartsWith(FetchedFolder, StringComparison.Ordinal) || relative.StartsWith("samples/", StringComparison.Ordinal)) && Ample.Audio.IO.SampleLicence.AudioExtension(new Uri("https://x/" + Uri.EscapeDataString(Path.GetFileName(relative)))).Length > 0;

    /// <summary>Whether a new file is the sound of a tracker instrument (the sample tools and the import of a module make them): a .wav that really is one. No other binary file
    /// is offered.</summary>
    /// <param name="relative">The path in the copy.</param>
    /// <param name="data">The file.</param>
    /// <returns>True for a WAV file of a size that is taken.</returns>
    public static bool IsNewSound(string relative, byte[] data) =>
        relative is not null && data is not null && relative.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && data.Length is >= 12 and <= MaxFetchedBytes
            && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WAVE"u8);

    private static int MostBytes(string path) => Ample.Engine.Tracker.TrackerAssist.IsText(path) ? MaxTrackerBytes : MaxFileBytes;

    /// <summary>A path the assistant may change: relative, inside the project, not in a private or skipped folder.</summary>
    public static bool IsAllowedPath(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || ProjectPath.IsPrivate(relative)) return false;
        string[] parts = relative.Split('/');
        return !parts.Any(p => p.Length == 0 || p == "." || p == ".." || SkippedFolders.Contains(p) || SteersAnAssistant(p)) && !Path.IsPathRooted(relative);
    }

    private string OriginalText(string relative)
    {
        string file = Path.Combine(ProjectRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            return File.Exists(file) ? Utf8.GetString(File.ReadAllBytes(file)) : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private static AssistantChange Describe(string relative, string status, string oldText, string newText)
    {
        List<DiffLine> lines = LineDiff.Compute(oldText, newText);
        int added = lines.Count(l => l.Kind == DiffKind.New);
        int removed = lines.Count(l => l.Kind == DiffKind.Old);
        StringBuilder diff = new();
        diff.Append("--- ").AppendLine(relative).Append("+++ ").AppendLine(relative);
        foreach (DiffLine line in lines.Where(l => l.Kind != DiffKind.Same).Take(2000))
        {
            diff.Append(line.Kind == DiffKind.New ? '+' : '-').AppendLine(line.Text);
        }

        return new AssistantChange(relative, status, added, removed, string.Empty, diff.ToString(), status == "deleted" ? null : newText);
    }

    private static bool IsLink(string path) => new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
