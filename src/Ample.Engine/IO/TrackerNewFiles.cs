using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Engine.Tracker;

/// <summary>Writes the sample files of an edit: new files only, all or none, before the text names them. The files of an edit that is refused afterwards go again.</summary>
public static class TrackerNewFiles
{
    /// <summary>Writes the files.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="files">The files by their path in the project.</param>
    /// <returns>Null when all are written, else why none is.</returns>
    public static string? Write(string root, IReadOnlyList<(string Path, byte[] Bytes)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        List<string> written = [];
        try
        {
            foreach ((string path, byte[] bytes) in files)
            {
                string full = Resolve(root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                full = Resolve(root, path);   // the folder is there now: a link in it is seen
                AtomicFile.WriteNew(full, bytes, overwrite: false);
                written.Add(full);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or ArgumentException)
        {
            foreach (string full in written) AtomicFile.TryDelete(full);
            return "The sample could not be written, so nothing is changed: " + ex.Message;
        }
    }

    /// <summary>Takes files away again that an edit wrote and that no text names.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="files">The files.</param>
    public static void Forget(string root, IReadOnlyList<(string Path, byte[] Bytes)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach ((string path, _) in files)
        {
            try
            {
                AtomicFile.TryDelete(Resolve(root, path));
            }
            catch (AmpleException)
            {
                // the place is not in the project any more: then it is not this file
            }
        }
    }

    /// <summary>Writes a sound to a new file.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="folder">The folder in the project.</param>
    /// <param name="name">The wanted name.</param>
    /// <param name="bytes">The WAV.</param>
    /// <returns>The path that it got.</returns>
    /// <exception cref="IOException">It cannot be written.</exception>
    public static string Put(string root, string folder, string name, byte[] bytes)
    {
        string wanted = (folder.Length > 0 ? folder + "/" : string.Empty) + name;
        string path = NewProjectFile.FreeName(wanted, p => File.Exists(Resolve(root, p))) ?? throw new IOException("There are too many files with the name " + name + ".");
        if (Write(root, [(path, bytes)]) is { } problem) throw new IOException(problem);
        return path;
    }

    /// <summary>A name for a file from any text: letters, digits, <c>-</c> and <c>_</c>.</summary>
    /// <param name="stem">The text.</param>
    /// <returns>The name, never empty, at most 60 characters.</returns>
    public static string SafeStem(string stem)
    {
        ArgumentNullException.ThrowIfNull(stem);
        string safe = new string([.. stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]).Trim('-');
        while (safe.Contains("--", StringComparison.Ordinal)) safe = safe.Replace("--", "-", StringComparison.Ordinal);
        if (safe.Length > 60) safe = safe[..60].TrimEnd('-');
        return safe.Length == 0 ? "file" : safe;
    }

    /// <summary>A path for a new file that no file or folder of the project has; a path that the project refuses is never free.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="wanted">The wanted path.</param>
    /// <param name="taken">Paths that this work itself is going to write, or null.</param>
    /// <returns>The path, or null when there are too many.</returns>
    public static string? Free(string root, string wanted, ICollection<string>? taken = null) => NewProjectFile.FreeName(wanted, path =>
    {
        if (taken is not null && taken.Contains(path, StringComparer.OrdinalIgnoreCase)) return true;
        try
        {
            string full = Resolve(root, path);
            return File.Exists(full) || Directory.Exists(full);
        }
        catch (AmpleException)
        {
            return true;
        }
    });

    private static string Resolve(string root, string path)
    {
        if (ProjectPath.IsPrivate(path)) throw new AmpleException("AMP5202", "That is the private folder of the project.");
        return ProjectPath.Resolve(new PhysicalFileSystem(), root, path);
    }
}
