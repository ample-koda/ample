using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// The one way the server reads and writes files in the working folder of an assistant task (security finding 160). The sandbox of Codex may write there, so it
/// can put a link in the place of any file or folder of it, the folder <c>project</c> too, while the server follows a link with its own rights. Here no part of
/// a path below the working folder may be a link, and the private folder (.ample) of the copy is refused at any depth.
/// </summary>
/// <remarks>
/// The check of a path and its use are two steps, and Codex can swap a folder in between (finding 163). So every read and every write goes through
/// <see cref="TaskFolder"/>, which holds the folder open and works in what it holds. Code that can only take a path (a parser that looks for the files a song
/// names, a program that reads audio) gets a copy outside the working folder: <see cref="Copy"/> for one file, <see cref="Snapshot"/> for the proposal.
/// </remarks>
internal static class TaskFiles
{
    /// <summary>The largest text file of a task that is read whole.</summary>
    public const long MaxTextBytes = 2_000_000;

    /// <summary>The largest file of a task that is read or copied out of the working folder at all (a sound, a score, a PDF).</summary>
    public const long MaxFileBytes = 200L * 1024 * 1024;

    /// <summary>The most bytes that are read for the texts of one proposal.</summary>
    public const long MaxProposalBytes = 64L * 1024 * 1024;

    /// <summary>The most bytes that one copy of a proposal takes: a snapshot for a parser, or its sounds for a build or an Accept.</summary>
    public const long MaxCopyBytes = 500L * 1024 * 1024;

    /// <summary>The most files of a proposal.</summary>
    public const int MaxFiles = 20_000;

    private static readonly UTF8Encoding Utf8 = new(false);

    // what a parser of a song never reads: the snapshot leaves it out
    private static readonly HashSet<string> SoundFiles = new([".wav", ".mp3", ".flac", ".ogg", ".aif", ".aiff", ".m4a", ".sf2", ".sf3"], StringComparer.OrdinalIgnoreCase);

    /// <summary>For tests: runs on this thread between the check of a path and the use of its folder, where Codex could swap a folder.</summary>
    [ThreadStatic]
    internal static Action? BeforeUse;

    /// <summary>The full path of a file of the proposal (below <c>project</c>), checked.</summary>
    /// <param name="task">The task.</param>
    /// <param name="relative">The path in the project.</param>
    /// <returns>The full path; the file may not exist yet.</returns>
    /// <exception cref="AmpleException">AMP5201 or AMP5202 for a path that leaves the folder or is not a valid name; AMP5458 for a link or the private folder.</exception>
    public static string InProject(AiTask task, string relative)
    {
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new AmpleException("AMP5458", $"'{relative}' is in the private folder (.ample): a task does not use it.");
        // the text first, on the project folder: "../x" must not reach a file beside it in the working folder
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), task.ProjectDir, relative);
        return NoLink(task, full, relative);
    }

    /// <summary>The full path of a file of the working folder, checked as <see cref="InProject"/>.</summary>
    /// <param name="task">The task.</param>
    /// <param name="relative">The path in the working folder.</param>
    /// <returns>The full path; the file may not exist yet.</returns>
    public static string InWork(AiTask task, string relative)
    {
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new AmpleException("AMP5458", $"'{relative}' is in the private folder (.ample): a task does not use it.");
        return NoLink(task, ProjectPath.Resolve(new PhysicalFileSystem(), task.Workspace, relative), relative);
    }

    /// <summary>
    /// The files of the proposal, without links; refused when the folder of the proposal itself is a link. A name counts only when that file is there in the
    /// folder that is held, so a folder swapped during the listing gives no names from outside.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <param name="pattern">The names to list.</param>
    /// <returns>The full paths.</returns>
    /// <exception cref="AmpleException">
    /// AMP5458: the folder is a link, or a folder in it could not be listed. That one is not left out: a proposal reads a file that is not in the list as removed.
    /// </exception>
    public static IReadOnlyList<string> ProjectFiles(AiTask task, string pattern = "*")
    {
        try
        {
            NoLink(task, task.ProjectDir, "project");
            return ListProject(task, pattern);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows says "access denied" for a folder that is being replaced, Linux that it is not there
            throw new AmpleException("AMP5458", "The files of the proposal could not be listed: a folder changed at that moment, or it cannot be read. Try again.", ex);
        }
    }

    private static List<string> ListProject(AiTask task, string pattern)
    {
        List<string> found = [];
        TaskFolder? folder = null;
        string? at = null;
        try
        {
            int seen = 0;
            foreach (string file in LinkWalk.Files(task.ProjectDir, pattern))
            {
                if (++seen > MaxFiles) throw new AmpleException("AMP5458", $"The proposal has more than {MaxFiles} files. Remove what does not belong to it.");
                string parent = Path.GetDirectoryName(file)!;
                if (parent != at)
                {
                    folder?.Dispose();
                    folder = null;
                    at = parent;
                    BeforeUse?.Invoke();
                    try { folder = TaskFolder.Open(task.Workspace, parent); }
                    catch (Exception ex) when (ex is AmpleException or DirectoryNotFoundException) { /* a link, or gone since; any other error is no answer and gets out */ }
                }

                if (folder is not null && IsThere(folder, Path.GetFileName(file))) found.Add(file);
            }
        }
        finally
        {
            folder?.Dispose();
        }

        return found;
    }

    private static bool IsThere(TaskFolder folder, string name)
    {
        try
        {
            folder.OpenRead(name).Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;   // there, and the reader says that it cannot be read
        }
        catch (Exception ex) when (ex is AmpleException or FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;   // there, and another program holds it: the reader says so
        }
    }

    /// <summary>
    /// Whether a file that is not in the list of the proposal is really gone. A listing misses a file for other reasons too, so the file itself is asked for in
    /// the folder that is held.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <param name="relative">The path in the project.</param>
    /// <returns>True when it is gone; false when a link or something else that is no plain file is at its place.</returns>
    /// <exception cref="AmpleException">AMP5458: it is there after all, or that cannot be told.</exception>
    public static bool IsGone(AiTask task, string relative)
    {
        string full = Path.GetFullPath(relative, task.ProjectDir);
        try
        {
            using TaskFolder folder = TaskFolder.Open(task.Workspace, Path.GetDirectoryName(full)!);
            folder.OpenRead(Path.GetFileName(full)).Dispose();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (AmpleException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unread(relative, ex);
        }

        throw Unread(relative, null);
    }

    private static AmpleException Unread(string shown, Exception? ex) =>
        new("AMP5458", $"'{shown}' of the proposal could not be read: it changed at that moment, or another program holds it. Try again.", ex);

    /// <summary>
    /// The text of a listed file of the proposal, or null when it is larger than <see cref="MaxTextBytes"/> or no text. A binary file is read up to its first zero
    /// byte only.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="ProjectFiles"/>.</param>
    /// <param name="budget">What all texts together may take.</param>
    /// <returns>The text or null.</returns>
    /// <exception cref="AmpleException">AMP5458: it cannot be read, or the texts are too large together.</exception>
    public static string? ListedText(AiTask task, string full, Budget budget) =>
        ReadListed(task, full, (file, shown) => PlainText(file, budget, shown));

    /// <summary>
    /// Reads a listed file of the proposal, as <see cref="Open"/> gives it. A file that cannot be read (another program holds it, it changed
    /// or went) is never taken for a file that is not there: every reader of the list of the proposal goes through here (issue 3438).
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="ProjectFiles"/>.</param>
    /// <param name="read">Reads the open file; it gets the path as the proposal shows it.</param>
    /// <returns>What was read.</returns>
    /// <exception cref="AmpleException">AMP5458: it cannot be read.</exception>
    internal static T ReadListed<T>(AiTask task, string full, Func<FileStream, string, T> read)
    {
        string shown = Path.GetRelativePath(task.ProjectDir, full).Replace('\\', '/');
        try
        {
            using FileStream file = Open(task, full);
            return read(file, shown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Unread(shown, ex);
        }
    }

    private static string? PlainText(FileStream file, Budget budget, string shown)
    {
        if (file.Length > MaxTextBytes) return null;
        using MemoryStream bytes = new();
        byte[] buffer = new byte[16 * 1024];
        for (int read; (read = file.Read(buffer, 0, buffer.Length)) > 0;)
        {
            budget.Take(read, shown);
            if (bytes.Length + read > MaxTextBytes || Array.IndexOf(buffer, (byte)0, 0, read) >= 0) return null;   // it can grow while it is read
            bytes.Write(buffer, 0, read);
        }

        return Utf8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
    }

    /// <summary>What the files of one act may take together. It is counted before a file is read and again while it is read, for it can grow meanwhile.</summary>
    /// <param name="bytes">The most bytes.</param>
    internal sealed class Budget(long bytes)
    {
        private readonly long limit = bytes;
        private long left = bytes;

        /// <summary>Whether a file of this size still fits; nothing is counted yet.</summary>
        /// <param name="size">Its size now.</param>
        /// <param name="shown">Its name.</param>
        public void Check(long size, string shown)
        {
            if (size > left) throw new AmpleException("AMP5458", $"The files of the proposal are too large together: '{shown}' goes over the limit of {limit / (1024 * 1024)} MB.");
        }

        /// <summary>Counts bytes that were read.</summary>
        /// <param name="read">The bytes.</param>
        /// <param name="shown">The name of the file.</param>
        public void Take(long read, string shown)
        {
            Check(read, shown);
            left -= read;
        }
    }

    /// <summary>Copies an open file of the working folder, at most <paramref name="max"/> bytes and within the budget.</summary>
    /// <param name="input">The open file.</param>
    /// <param name="output">Where it goes.</param>
    /// <param name="shown">Its name.</param>
    /// <param name="max">The most bytes of this file.</param>
    /// <param name="budget">What all files together may take, or null.</param>
    /// <exception cref="AmpleException">AMP5458: too large. What was copied by then is for the caller to remove.</exception>
    public static void CopyBounded(FileStream input, Stream output, string shown, long max = MaxFileBytes, Budget? budget = null)
    {
        long total = input.Length;
        if (total > max) throw TooLarge(shown, max);
        budget?.Check(total, shown);
        total = 0;
        byte[] buffer = new byte[81920];
        for (int read; (read = input.Read(buffer, 0, buffer.Length)) > 0;)
        {
            total += read;
            if (total > max) throw TooLarge(shown, max);
            budget?.Take(read, shown);
            output.Write(buffer, 0, read);
        }
    }

    private static AmpleException TooLarge(string shown, long max) => new("AMP5458", $"'{shown}' is larger than {max / (1024 * 1024)} MB.");

    /// <summary>The text of a file of the proposal, or null when it does not exist, is too large, or its path is refused.</summary>
    /// <param name="task">The task.</param>
    /// <param name="relative">The path in the project.</param>
    /// <returns>The text or null.</returns>
    public static string? ProjectText(AiTask task, string relative)
    {
        try { return ReadText(task, InProject(task, relative)); }
        catch (AmpleException) { return null; }
    }

    /// <summary>The text of a checked path of the working folder, or null when it does not exist or is too large.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <returns>The text or null.</returns>
    public static string? ReadText(AiTask task, string full)
    {
        if (!File.Exists(full)) return null;
        using FileStream file = Open(task, full);
        return file.Length > MaxTextBytes ? null : ProjectPath.ReadBoundedText(file, MaxTextBytes);
    }

    /// <summary>
    /// Opens a file of the working folder for reading, and only gives it when the open file lies in that folder. A file that another program holds for a moment (a virus
    /// scanner, a backup) is waited for, 60 ms at most.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <returns>The open file.</returns>
    public static FileStream Open(AiTask task, string full)
    {
        BeforeUse?.Invoke();
        using TaskFolder folder = TaskFolder.Open(task.Workspace, Path.GetDirectoryName(full)!);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return folder.OpenRead(Path.GetFileName(full));
            }
            catch (IOException ex) when (attempt < 5 && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(attempt * attempt * 2);   // 2, 8, 18 and 32 ms
            }
        }
    }

    /// <summary>All bytes of a file of the working folder, as <see cref="Open"/> gives them.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="max">The most bytes.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="AmpleException">AMP5458: the file is larger.</exception>
    public static byte[] ReadBytes(AiTask task, string full, long max = MaxFileBytes)
    {
        using FileStream file = Open(task, full);
        using MemoryStream bytes = new();
        CopyBounded(file, bytes, Path.GetFileName(full), max);
        return bytes.ToArray();
    }

    /// <summary>A copy of one file for code that takes a path; it lies outside the working folder and goes away with the returned object.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <returns>The folder of the copy; <see cref="PrivateFolder.File"/> is the copy.</returns>
    public static PrivateFolder Copy(AiTask task, string full)
    {
        PrivateFolder folder = new(task);
        try
        {
            using FileStream input = Open(task, full);
            folder.Add(Path.GetFileName(full), input, new Budget(MaxFileBytes));
            return folder;
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A copy of the proposal for a parser that opens the files a song names by itself. Its sound files are left out, but for those that a tracker names: the check of a
    /// song reads the samples of its trackers.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <returns>The folder of the copy: the root of the project.</returns>
    public static PrivateFolder Snapshot(AiTask task)
    {
        PrivateFolder folder = new(task);
        Budget budget = new(MaxCopyBytes);
        try
        {
            IReadOnlyList<string> files = Directory.Exists(task.ProjectDir) ? ProjectFiles(task) : [];
            List<string>? named = null;
            foreach (string file in files)
            {
                if (SoundFiles.Contains(Path.GetExtension(file)))
                {
                    named ??= TrackerTexts(task, files);
                    if (!named.Exists(text => text.Contains(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase))) continue;
                }

                try
                {
                    using FileStream input = Listed(task, file);
                    folder.Add(Path.GetRelativePath(task.ProjectDir, file), input, budget);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
                {
                    // gone, or swapped for a link, since the listing: not a file of the proposal
                }
                catch (IOException ex)
                {
                    throw Unread(Path.GetRelativePath(task.ProjectDir, file), ex);
                }
            }

            return folder;
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    // the texts that may name the samples of a tracker: a tracker text, and a song with a tracker in it
    private static List<string> TrackerTexts(AiTask task, IReadOnlyList<string> files)
    {
        List<string> texts = [];
        foreach (string file in files)
        {
            bool song = file.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase);
            if (!song && !file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (ReadText(task, file) is { } text && (!song || text.Contains("tracker", StringComparison.Ordinal))) texts.Add(text);
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                // gone, or swapped for a link, since the listing: not a file of the proposal
            }
        }

        return texts;
    }

    /// <summary>Removes a file of the working folder; one that cannot be removed stays.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    public static void TryDelete(AiTask task, string full)
    {
        try
        {
            using TaskFolder folder = TaskFolder.Open(task.Workspace, Path.GetDirectoryName(full)!);
            folder.Delete(Path.GetFileName(full));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            // it goes away with the working folder
        }
    }

    // opens a listed file; one that was swapped for a link since is not there any more for a copy (too large stays an error of its own)
    private static FileStream Listed(AiTask task, string file)
    {
        try { return Open(task, file); }
        catch (AmpleException ex) { throw new FileNotFoundException(ex.Message, file, ex); }
    }

    /// <summary>Makes a folder of the working folder, with the folders above it.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    public static void MakeFolder(AiTask task, string full) => TaskFolder.Open(task.Workspace, full, create: true).Dispose();

    /// <summary>Moves a file within the working folder; an existing file is never replaced.</summary>
    /// <param name="task">The task.</param>
    /// <param name="from">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="to">The new path, checked the same way.</param>
    public static void Move(AiTask task, string from, string to)
    {
        BeforeUse?.Invoke();
        using TaskFolder source = TaskFolder.Open(task.Workspace, Path.GetDirectoryName(from)!);
        using (FileStream file = source.OpenRead(Path.GetFileName(from))) Write(task, to, file, overwrite: false);
        source.Delete(Path.GetFileName(from));
    }

    /// <summary>Writes a text (UTF-8, no byte order mark) in the working folder, as <see cref="Write(AiTask, string, Stream, bool)"/>.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="text">The text.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void WriteText(AiTask task, string full, string text, bool overwrite = true) => WriteBytes(task, full, Utf8.GetBytes(text), overwrite);

    /// <summary>Writes bytes in the working folder, as <see cref="Write(AiTask, string, Stream, bool)"/>.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="data">The bytes.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void WriteBytes(AiTask task, string full, byte[] data, bool overwrite = true)
    {
        using MemoryStream source = new(data, writable: false);
        Write(task, full, source, overwrite);
    }

    /// <summary>Copies a file of the server into the working folder, as <see cref="Write(AiTask, string, Stream, bool)"/>.</summary>
    /// <param name="task">The task.</param>
    /// <param name="from">The file to copy; the caller decides that it may be read.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void CopyIn(AiTask task, string from, string full, bool overwrite = true)
    {
        using FileStream source = File.OpenRead(from);
        Write(task, full, source, overwrite);
    }

    /// <summary>Writes a file of the working folder: a new file beside it, checked while it is open, renamed over the old one.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <param name="source">The bytes.</param>
    /// <param name="overwrite">Whether an existing file is replaced; without it an existing file is an <see cref="IOException"/>.</param>
    public static void Write(AiTask task, string full, Stream source, bool overwrite)
    {
        string parent = Path.GetDirectoryName(full)!;
        NoLink(task, parent, Path.GetFileName(full));
        BeforeUse?.Invoke();
        using TaskFolder folder = TaskFolder.Open(task.Workspace, parent, create: true);
        folder.Write(Path.GetFileName(full), source, overwrite);
        // it went into the folder that was held; when that folder is not at this path any more, the caller has to know
        NoLink(task, parent, Path.GetFileName(full));
    }

    private static string NoLink(AiTask task, string full, string shown) => AiService.HasLink(task.Workspace, full)
        ? throw new AmpleException("AMP5458", $"'{shown}' is, or lies inside, a link; links are not followed.")
        : full;

    /// <summary>
    /// A folder of the server beside the working folder of a task, where the sandbox of Codex may not write. What is left of one after a crash is removed at the
    /// next start, with the other folders there that belong to no task.
    /// </summary>
    internal sealed class PrivateFolder : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="PrivateFolder"/> class: an empty folder.</summary>
        /// <param name="task">The task.</param>
        public PrivateFolder(AiTask task)
        {
            Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(task.Workspace)) + "." + Guid.NewGuid().ToString("N") + ".private";
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Root);
            else Directory.CreateDirectory(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File = Root;
        }

        /// <summary>Gets the folder.</summary>
        public string Root { get; }

        /// <summary>Gets the file that was put in last (the only one of <see cref="Copy"/>).</summary>
        public string File { get; private set; }

        /// <summary>Puts a file in.</summary>
        /// <param name="relative">Its path in the folder, from a listing.</param>
        /// <param name="source">The open file.</param>
        /// <param name="budget">What the files of the folder may take together.</param>
        public void Add(string relative, FileStream source, Budget budget)
        {
            File = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            using FileStream output = new(File, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyBounded(source, output, relative, budget: budget);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed at the next start */ }
        }
    }
}
