using System.Text;
using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>Writes files so that a crash or an I/O error at any step leaves either the complete old file or the complete new file, never a partial one: write a temporary file in the same folder, flush it, rename it over the target, flush the folder.</summary>
public static class AtomicFile
{
    /// <summary>The suffix of temporary files; <c>ample doctor</c> reports leftovers.</summary>
    public const string TempSuffix = ".ample-tmp";

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Atomically replaces a file with UTF-8 text (no byte order mark).</summary>
    public static ValueTask WriteTextAsync(IFileSystem fs, string path, string text, CancellationToken cancellationToken = default) =>
        WriteBytesAsync(fs, path, new UTF8Encoding(false).GetBytes(text), cancellationToken);

    /// <summary>The same for bytes.</summary>
    public static async ValueTask WriteBytesAsync(IFileSystem fs, string path, byte[] bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? throw new ArgumentException("The path has no directory.", nameof(path));
        string temp = Path.Combine(directory, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + TempSuffix);
        try
        {
            await fs.WriteAllBytesDurableAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            fs.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(fs, temp);
            throw;
        }

        fs.FlushDirectory(directory);
    }

    /// <summary>
    /// Makes a new temporary file next to <paramref name="path"/> under a name nobody can know beforehand, created exclusively: a file or a link that is already there is
    /// never opened, so a project cannot plant one to be overwritten or written through. The caller writes it, moves it and deletes it on failure.
    /// </summary>
    /// <param name="path">The file the temporary file is for (its folder must exist).</param>
    /// <param name="temp">The path of the temporary file.</param>
    /// <returns>The open, empty file.</returns>
    public static FileStream CreateTemp(string path, out string temp)
    {
        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full) ?? throw new ArgumentException("The path has no directory.", nameof(path));
        temp = Path.Combine(directory, Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..12] + TempSuffix);
        return new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    /// <summary>
    /// Writes <paramref name="data"/> to <paramref name="path"/> through a temporary file of <see cref="CreateTemp"/>. Without <paramref name="overwrite"/> an existing file is
    /// never replaced (an <see cref="IOException"/>, also when it appears while this runs). The temporary file is removed on failure.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="data">The bytes.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void WriteNew(string path, ReadOnlySpan<byte> data, bool overwrite)
    {
        string temp;
        using (FileStream stream = CreateTemp(path, out temp))
        {
            try
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            catch
            {
                stream.Dispose();
                TryDelete(temp);
                throw;
            }
        }

        MoveOrDelete(temp, path, overwrite);
    }

    /// <summary>
    /// Replaces <paramref name="path"/> with UTF-8 text (no byte order mark) through a temporary file of <see cref="CreateTemp"/>: a file or a link at a fixed
    /// temporary name (<c>&lt;file&gt;.tmp</c>) is never opened or written through (issue #2546). The temporary file is removed on failure.
    /// </summary>
    /// <param name="path">The file (its folder must exist).</param>
    /// <param name="text">The text.</param>
    public static void ReplaceText(string path, string text) => WriteNew(path, Utf8.GetBytes(text), overwrite: true);

    /// <summary>
    /// Writes <paramref name="data"/> into a new temporary file of <see cref="CreateTemp"/> next to <paramref name="path"/>, for a caller that moves it itself (a move
    /// that waits for a scanner). The caller removes it with <see cref="TryDelete(string)"/> when the move fails.
    /// </summary>
    /// <param name="path">The file the temporary file is for (its folder must exist).</param>
    /// <param name="data">The bytes.</param>
    /// <returns>The path of the temporary file.</returns>
    public static string WriteTemp(string path, ReadOnlySpan<byte> data)
    {
        string temp;
        using (FileStream stream = CreateTemp(path, out temp))
        {
            try
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            catch
            {
                stream.Dispose();
                TryDelete(temp);
                throw;
            }
        }

        return temp;
    }

    /// <summary><see cref="WriteTemp"/> for text: UTF-8 without a byte order mark, as <c>File.WriteAllText</c> writes it.</summary>
    /// <param name="path">The file the temporary file is for.</param>
    /// <param name="text">The text.</param>
    /// <returns>The path of the temporary file.</returns>
    public static string WriteTempText(string path, string text) => WriteTemp(path, Utf8.GetBytes(text));

    /// <summary>Puts what was written to a file on the disk itself, for a file that another program or another API wrote: a power cut after this does not empty it.</summary>
    /// <param name="path">The file.</param>
    public static void FlushToDisk(string path)
    {
        using Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        RandomAccess.FlushToDisk(handle);
    }

    /// <summary>
    /// Makes an empty temporary file of <see cref="CreateTemp"/> and closes it, for an API that opens the file by its path (a zip, a cipher, a copy). The name is
    /// random and the file was created exclusively; the caller removes it on failure.
    /// </summary>
    /// <param name="path">The file the temporary file is for (its folder must exist).</param>
    /// <returns>The path of the temporary file.</returns>
    public static string ReserveTemp(string path)
    {
        using (CreateTemp(path, out string temp))
        {
            return temp;
        }
    }

    /// <summary>
    /// Opens a file for reading and lets everybody else write, replace and delete it. <c>File.ReadAllText</c> and <c>File.OpenRead</c> do not: on Windows a save by another program fails
    /// while they read. What is read can then be half written, so this is for a file whose reader sees that (JSON, or a text that is read again when it changes).
    /// A program that holds the file for itself (a virus scanner, a backup) is waited for, 60 ms at most.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="pause">Waits this many milliseconds between two tries (a test passes its own).</param>
    /// <returns>The open file.</returns>
    /// <exception cref="IOException">The file is not there, or is still held: that says nothing about what is in it.</exception>
    public static FileStream OpenShared(string path, Action<int>? pause = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception ex) when (attempt < OpenTries && ex is IOException or UnauthorizedAccessException && File.Exists(path))
            {
                (pause ?? Thread.Sleep)(attempt * attempt * 2);
            }
        }
    }

    private const int OpenTries = 5;   // waits 2, 8, 18 and 32 ms

    /// <summary>Reads a whole text as <c>File.ReadAllText</c> does (UTF-8, a byte order mark is honoured) without keeping anybody from saving the file (<see cref="OpenShared"/>).</summary>
    /// <param name="path">The file.</param>
    /// <returns>The text.</returns>
    public static string ReadShared(string path)
    {
        using StreamReader reader = new(OpenShared(path), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>The same, without waiting on the thread.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <returns>The text.</returns>
    public static async Task<string> ReadSharedAsync(string path, CancellationToken cancellationToken = default)
    {
        using StreamReader reader = new(OpenShared(path), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The number of tries of <see cref="MoveOver"/>.</summary>
    public const int Tries = 10;

    /// <summary>
    /// Moves a file over another. Windows refuses that while a reader has the old file open ("access is denied") and while a scanner or the search indexer has the
    /// new one ("used by another process"), mostly for some milliseconds: it is tried again there, at most about half a second in all. The first pauses are
    /// short, so a reader costs little. The file to move stays when the last try fails; the error is the one of that try.
    /// </summary>
    /// <param name="from">The file to move.</param>
    /// <param name="to">Where it goes (replaced when it is there).</param>
    /// <param name="pause">Waits this many milliseconds between two tries (a test passes its own).</param>
    /// <exception cref="IOException">The last try failed.</exception>
    /// <exception cref="UnauthorizedAccessException">The last try failed: the file is still open somewhere, or it may not be replaced.</exception>
    public static void MoveOver(string from, string to, Action<int>? pause = null)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < Tries && ex is IOException or UnauthorizedAccessException && MayPass(from, to))
            {
                (pause ?? Thread.Sleep)(attempt * attempt * 2);   // 2, 8, 18, 32, 50, 72, 98, 128, 162 ms
            }
        }
    }

    // whether waiting can help: not for a file that is gone, nor for a folder or a read-only file in the place
    private static bool MayPass(string from, string to) =>
        OperatingSystem.IsWindows() && File.Exists(from) && !Directory.Exists(to) && (!File.Exists(to) || !new FileInfo(to).IsReadOnly);

    /// <summary>Moves a temporary file to its place; when that fails the temporary file is removed and the error is thrown on.</summary>
    /// <param name="temp">The temporary file.</param>
    /// <param name="path">Its place.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void MoveOrDelete(string temp, string path, bool overwrite)
    {
        try
        {
            if (overwrite) MoveOver(temp, path);
            else File.Move(temp, path, overwrite: false);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Removes a temporary file, quietly.</summary>
    /// <param name="temp">The file.</param>
    public static void TryDelete(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a leftover temporary file is reported by the doctor
        }
    }

    private static void TryDelete(IFileSystem fs, string path)
    {
        try
        {
            fs.DeleteFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The leftover temporary file is reported by the doctor; the original failure is more important.
        }
    }
}
