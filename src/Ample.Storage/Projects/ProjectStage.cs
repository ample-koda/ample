using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Storage.Projects;

/// <summary>Why a project could not be put in a folder of its own.</summary>
/// <param name="message">What to tell.</param>
public sealed class StageException(string message) : Exception(message);

/// <summary>
/// A project with other texts, in a folder of its own: the folders without a changed text are links to those of the project, so its samples are read in place and never
/// copied or written. A build of it (a proposal of the assistant, an older checkpoint) leaves the files of the project alone.
/// </summary>
public static class ProjectStage
{
    private static readonly PhysicalFileSystem Fs = new();

    /// <summary>Puts a project in a folder.</summary>
    /// <param name="source">The project folder.</param>
    /// <param name="stage">The folder, which is there and empty.</param>
    /// <param name="proposed">The texts that are other than in the project, by project path. They can come from outside: a path that leads out of the folder is refused.</param>
    /// <param name="removed">The files that are left out.</param>
    /// <param name="exports">Whether <c>out</c> and <c>exports</c> come along.</param>
    /// <exception cref="StageException">A folder could not be linked and is too big to copy.</exception>
    /// <exception cref="AmpleException">AMP5201, AMP5202 or AMP5203: a path of <paramref name="proposed"/> leads out of the folder or into .ample.</exception>
    public static void Make(string source, string stage, IReadOnlyDictionary<string, string> proposed, IReadOnlySet<string>? removed = null, bool exports = false)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        foreach (string rel in proposed.Keys)
        {
            if (ProjectPath.IsPrivate(rel)) throw new AmpleException("AMP5202", $"'{rel}' is in the private folder of the project (.ample).");
            _ = ProjectPath.Resolve(Fs, stage, rel);   // before anything is made
        }

        Budget budget = new();
        // the folders of the stage are links into the project: the engine may follow them into it, and only for this stage (finding 64)
        EngineFiles.AllowLinks(stage, source);
        HashSet<string> dirs = new(StringComparer.OrdinalIgnoreCase) { string.Empty };

        // the folder of a file that is changed or left out is a real folder of the stage (never a link to the project)
        foreach (string rel in proposed.Keys.Concat(removed ?? new HashSet<string>()))
        {
            for (string d = FolderOf(rel); d.Length > 0; d = FolderOf(d)) dirs.Add(d);
        }

        Walk(string.Empty);
        foreach ((string rel, string text) in proposed)
        {
            string target = ProjectPath.Resolve(Fs, stage, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // security-ok: a new text in the temporary folder; a private path is refused above
            File.WriteAllText(target, text, new UTF8Encoding(false));
        }

        void Walk(string relDir)
        {
            string full = relDir.Length == 0 ? source : Path.Combine(source, relDir.Replace('/', Path.DirectorySeparatorChar));
            foreach (string entry in Directory.EnumerateFileSystemEntries(full))
            {
                string name = Path.GetFileName(entry);
                string rel = relDir.Length == 0 ? name : relDir + "/" + name;
                if (relDir.Length == 0 && (name is ProjectLayout.AmpleFolder or ".git" || (!exports && name is "out" or "exports"))) continue;
                if (LeadsOut(source, entry, rel)) continue;   // a copy of what a link leads to would take the refusal of the engine away (finding 277)

                string target = Path.Combine(stage, rel.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(entry))
                {
                    if (!dirs.Contains(rel))
                    {
                        LinkDirectory(target, entry, budget);
                        continue;
                    }

                    Directory.CreateDirectory(target);
                    Walk(rel);
                }
                else if (!proposed.ContainsKey(rel) && removed?.Contains(rel) != true) File.Copy(entry, target, true);
            }
        }
    }

    /// <summary>Deletes the folder: the links go first, never what they lead to.</summary>
    /// <param name="stage">The folder.</param>
    public static void Delete(string stage)
    {
        EngineFiles.ForgetLinks(stage);
        LinkWalk.DeleteTree(stage);
    }

    private static string FolderOf(string rel) => Path.GetDirectoryName(rel)?.Replace('\\', '/') ?? string.Empty;

    /// <summary>Whether a file or folder of a project is a link to something outside it, or in its private folder. A build in the project refuses it, so it is never copied.</summary>
    /// <param name="source">The project folder.</param>
    /// <param name="entry">The full path.</param>
    /// <param name="rel">The project path.</param>
    /// <returns>True for such a link.</returns>
    public static bool LeadsOut(string source, string entry, string rel)
    {
        if (Fs.GetLinkTarget(entry) is null) return false;
        try
        {
            _ = ProjectPath.Resolve(Fs, source, rel);
            return ProjectPath.LeadsIntoPrivate(source, entry);
        }
        catch (AmpleException)
        {
            return true;
        }
    }

    // How much may be copied when a folder cannot be linked.
    private sealed class Budget
    {
        public long Left { get; set; } = 500L * 1024 * 1024;
    }

    // An NTFS junction (no rights needed), else a symbolic link, else a real copy when the folder is small enough.
    private static void LinkDirectory(string link, string target, Budget budget)
    {
        if (Junction.TryCreate(link, target)) return;
        try
        {
            Directory.CreateSymbolicLink(link, target);
            if (Directory.Exists(link)) return;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            // try the next way
        }

        long size = LinkWalk.Files(target).Sum(x => new FileInfo(x).Length);
        if (size > budget.Left)
        {
            throw new StageException($"The folder {Path.GetFileName(target)} could not be linked and is too big to copy ({size / 1_000_000} MB).");
        }

        budget.Left -= size;
        Directory.CreateDirectory(link);
        foreach (string dir in LinkWalk.Folders(target)) Directory.CreateDirectory(Path.Combine(link, Path.GetRelativePath(target, dir)));
        foreach (string file in LinkWalk.Files(target)) File.Copy(file, Path.Combine(link, Path.GetRelativePath(target, file)), true);
    }
}
