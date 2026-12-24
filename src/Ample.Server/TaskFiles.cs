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
            foreach (string file in LinkWalk.Files(task.ProjectDir, pattern))
            {
                string parent = Path.GetDirectoryName(file)!;
                if (parent != at)
                {
                    folder?.Dispose();
                    folder = null;
                    at = parent;
                    BeforeUse?.Invoke();
                    try { folder = TaskFolder.Open(task.Workspace, parent); }
                    catch (Exception ex) when (ex is AmpleException or IOException) { /* a link, or gone since */ }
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
        catch (Exception ex) when (ex is AmpleException or IOException)
        {
            return false;
        }
    }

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

    /// <summary>Opens a file of the working folder for reading, and only gives it when the open file lies in that folder.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <returns>The open file.</returns>
    public static FileStream Open(AiTask task, string full)
    {
        BeforeUse?.Invoke();
        using TaskFolder folder = TaskFolder.Open(task.Workspace, Path.GetDirectoryName(full)!);
        return folder.OpenRead(Path.GetFileName(full));
    }

    /// <summary>All bytes of a file of the working folder, as <see cref="Open"/> gives them.</summary>
    /// <param name="task">The task.</param>
    /// <param name="full">A path of <see cref="InProject"/> or <see cref="InWork"/>.</param>
    /// <returns>The bytes.</returns>
    public static byte[] ReadBytes(AiTask task, string full)
    {
        using FileStream file = Open(task, full);
        using MemoryStream bytes = new();
        file.CopyTo(bytes);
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
            folder.Add(Path.GetFileName(full), input);
            return folder;
        }
        catch
        {
            folder.Dispose();
            throw;
        }
    }

    /// <summary>A copy of the proposal without its sound files, for a parser that opens the files a song names by itself.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The folder of the copy: the root of the project.</returns>
    public static PrivateFolder Snapshot(AiTask task)
    {
        PrivateFolder folder = new(task);
        try
        {
            foreach (string file in Directory.Exists(task.ProjectDir) ? ProjectFiles(task) : [])
            {
                if (SoundFiles.Contains(Path.GetExtension(file))) continue;
                try
                {
                    using FileStream input = Open(task, file);
                    folder.Add(Path.GetRelativePath(task.ProjectDir, file), input);
                }
                catch (Exception ex) when (ex is AmpleException or FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
                {
                    // gone, or swapped for a link, since the listing: not a file of the proposal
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
        /// <param name="source">The bytes.</param>
        public void Add(string relative, Stream source)
        {
            File = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            using FileStream output = new(File, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(output);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* removed at the next start */ }
        }
    }
}
