using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Engine.Doctor;

/// <summary>The path rules of the Doctor: what a project may point it at, and how a place on this machine is written for someone who must not see its folders.</summary>
public static class DoctorPaths
{
    /// <summary>Whether a folder or file that lies in the project by its text also lies there on the disk (no link leads out of
    /// the project). A place outside the project is the machine's own.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="path">The full path.</param>
    /// <returns>False for a path of the project that a link leads out of it.</returns>
    public static bool StaysPut(string projectRoot, string path)
    {
        string root = Path.GetFullPath(projectRoot);
        try
        {
            return !ProjectPath.IsInside(root, Path.GetFullPath(path)) || (ProjectPath.IsPhysicallyInside(root, path) && !ProjectPath.LeadsIntoPrivate(root, path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // a loop of links, or a folder that cannot be read
        }
    }

    /// <summary>Finds a file in the pack folders of the machine and of the project; a project folder that links out of the project counts as not there.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="relative">The path below a pack folder.</param>
    /// <returns>The full path, or null.</returns>
    public static string? FindPackFile(string projectRoot, string relative) =>
        AmpleHome.LookupPackFile(AmpleHome.DefaultPath(), null, projectRoot, relative).Searched.FirstOrDefault(f => File.Exists(f) && StaysPut(projectRoot, f));

    /// <summary>Writes a place without the folders of this machine: relative to the project, or below the pack folder it lies in.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="path">The full path.</param>
    /// <returns>For example <c>audio-packs/kit/a.sf2</c> or <c>pack folder 2 of this machine: kit/a.sf2</c>.</returns>
    public static string Shown(string projectRoot, string path)
    {
        string root = Path.GetFullPath(projectRoot);
        string full = Path.GetFullPath(path);
        if (ProjectPath.IsInside(root, full)) return "in the project: " + Slashes(Path.GetRelativePath(root, full));
        IReadOnlyList<string> folders = [.. AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, projectRoot).Where(f => !ProjectPath.IsInside(root, Path.GetFullPath(f)))];
        for (int i = 0; i < folders.Count; i++)
        {
            string folder = Path.GetFullPath(folders[i]);
            if (!ProjectPath.IsInside(folder, full)) continue;
            string below = Path.GetRelativePath(folder, full);
            string name = $"pack folder {i + 1} of this machine";
            return below == "." ? name : name + ": " + Slashes(below);
        }

        return "a file of this machine: " + Path.GetFileName(full);
    }

    /// <summary>Whether a path a song writes is a file of the project (links refused, never the private folder) or of a pack folder.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="written">The path as written.</param>
    /// <returns>True when the file is there; anything that leaves those places is not.</returns>
    public static bool Exists(string projectRoot, string written)
    {
        try
        {
            if (ProjectPath.IsPrivate(written, anyDepth: true)) return false;
            if (File.Exists(ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, written))) return true;
            // a file a block finds in the pack folders (a SoundFont, a pack sample) is there too
            return FindPackFile(projectRoot, written) is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or AmpleException)
        {
            return false;
        }
    }

    private static string Slashes(string path) => path.Replace('\\', '/');
}
