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
    public static async ValueTask WriteTextAsync(IFileSystem fs, string path, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? throw new ArgumentException("The path has no directory.", nameof(path));
        string temp = Path.Combine(directory, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + TempSuffix);
        try
        {
            await fs.WriteAllBytesDurableAsync(temp, new UTF8Encoding(false).GetBytes(text), cancellationToken).ConfigureAwait(false);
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

    /// <summary>Moves a temporary file to its place; when that fails the temporary file is removed and the error is thrown on.</summary>
    /// <param name="temp">The temporary file.</param>
    /// <param name="path">Its place.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    public static void MoveOrDelete(string temp, string path, bool overwrite)
    {
        try
        {
            File.Move(temp, path, overwrite);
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
