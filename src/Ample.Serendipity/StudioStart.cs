using System.IO;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>A tracker file the Studio was started with: a double click on a .ampletracker, or "Open with" on a module (install/msi/Package.wxs).</summary>
/// <param name="File">The file, a full path.</param>
/// <param name="Project">The project it is in, or null for a file outside every project.</param>
public sealed record StudioStart(string File, string? Project)
{
    /// <summary>Gets whether the file is a text, which has its samples next to it, and no module.</summary>
    public bool IsText => File.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the command line of the program names, or null for a plain start. An option, a second word and every other kind of file are no start file.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The file and its project.</returns>
    public static StudioStart? Of(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count != 1 || args[0].StartsWith('-') || FileKinds.KindOf(args[0])?.Id != "tracker") return null;
        string full;
        try
        {
            full = Path.GetFullPath(args[0]);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }

        if (!System.IO.File.Exists(full)) return null;
        for (DirectoryInfo? at = new FileInfo(full).Directory; at is not null; at = at.Parent)
        {
            if (!System.IO.File.Exists(Path.Combine(at.FullName, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))) continue;
            // what lies in the private folder is no file of the project
            return ProjectPath.IsPrivate(Path.GetRelativePath(at.FullName, full).Replace('\\', '/')) ? null : new StudioStart(full, at.FullName);
        }

        return new StudioStart(full, null);
    }
}
