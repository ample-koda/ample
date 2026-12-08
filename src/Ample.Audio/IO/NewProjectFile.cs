using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>
/// Writes a NEW file of a project, the one rule of every "Extract to a file" (a sequence, NT10; the voices of a drum-voice, NT9): the wanted path or the first free
/// one (<c>-2</c>, <c>-3</c> ...), resolved with <c>ProjectPath.Resolve(fs, root, path)</c> before and after its folder is made (a link that leads out is refused), the private
/// folder refused, written to a new temporary file of <c>AtomicFile.CreateTemp</c> first, and an existing file is never replaced.
/// </summary>
public static class NewProjectFile
{
    /// <summary>A path that does not exist yet: the path itself, or the same with <c>-2</c>, <c>-3</c> ... before the extension; null when the first 99 are taken.</summary>
    /// <param name="path">The wanted path.</param>
    /// <param name="exists">Tells whether a path is taken.</param>
    /// <returns>A free path, or null.</returns>
    public static string? FreeName(string path, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(exists);
        if (!exists(path)) return path;
        int dot = path.LastIndexOf('.');
        string stem = dot > path.LastIndexOf('/') ? path[..dot] : path, extension = dot > path.LastIndexOf('/') ? path[dot..] : string.Empty;
        for (int n = 2; n < 100; n++)
        {
            string next = $"{stem}-{n}{extension}";
            if (!exists(next)) return next;
        }

        return null;
    }

    /// <summary>Writes the text to a new file of the project.</summary>
    /// <param name="root">The folder of the project.</param>
    /// <param name="wanted">The wanted project path.</param>
    /// <param name="text">The text.</param>
    /// <param name="accept">Whether a path may hold this kind of file (its extension; relative).</param>
    /// <param name="error">Why nothing was written, or null.</param>
    /// <returns>The project path that was written, or null.</returns>
    public static string? Write(string root, string wanted, string text, Func<string, bool> accept, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(accept);
        error = null;
        PhysicalFileSystem fs = new();
        bool Taken(string relative)
        {
            try
            {
                string full = ProjectPath.Resolve(fs, root, relative);
                return File.Exists(full) || Directory.Exists(full);
            }
            catch (AmpleException)
            {
                return true;   // a path the project refuses is never used
            }
        }

        string? path = FreeName(wanted, Taken);
        if (path is null || Path.IsPathRooted(path) || !accept(path) || ProjectPath.IsPrivate(path)) { error = "There is no free file name for it."; return null; }
        try
        {
            string full = ProjectPath.Resolve(fs, root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            full = ProjectPath.Resolve(fs, root, path);   // again, now that the folder exists: no link of the new folder may lead out
            // a temporary file under a name nobody can know, created exclusively, and a move that never replaces (issue #1841: the fixed name "<file>.extract.tmp"
            // overwrote a project file of that name, or wrote through a link there)
            try
            {
                AtomicFile.WriteNew(full, new System.Text.UTF8Encoding(false).GetBytes(text.TrimEnd() + "\n"), overwrite: false);
            }
            catch (IOException) when (File.Exists(full) || Directory.Exists(full))
            {
                error = path + " appeared meanwhile.";
                return null;
            }

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            error = ex.Message;
            return null;
        }
    }
}
