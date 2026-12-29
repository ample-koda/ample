using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Storage.BlackBox;

/// <summary>
/// Where a command may write, move or delete. The path of a command can come from the history or the black box of a project that somebody else sent, and those hide it from
/// a person who looks through the folder: it never names <c>.git</c> or the private folder (security finding 220). A backup or an archive is put back by its own code.
/// </summary>
internal static class CommandPath
{
    // the files of the private folder that are changed through the black box, so that Redux can put them back
    private static readonly string[] Own = [ProjectLayout.AmpleFolder + "/" + ProjectLayout.ProjectFile, ProjectLayout.AmpleFolder + "/plugin-settings.json"];

    /// <summary>Resolves the path of a command inside the project.</summary>
    /// <param name="context">The project.</param>
    /// <param name="relative">The path as it was given or stored.</param>
    /// <param name="ownFiles">Whether the two files of the private folder that are changed through the black box count as places of a command (not for the history).</param>
    /// <returns>The full path.</returns>
    /// <exception cref="AmpleException">AMP5201 or AMP5203 when it leads out of the project; AMP5202 for the folder of git or the private folder, in any spelling or through a link.</exception>
    public static string Resolve(CommandContext context, string relative, bool ownFiles = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(relative);
        bool own = ownFiles && Own.Contains(relative, StringComparer.Ordinal);
        if (!own && ProjectPath.IsPrivate(relative, anyDepth: true)) throw Refused(relative, "the private folder of a project (.ample)");
        string full = ProjectPath.Resolve(context.Fs, context.ProjectRoot, relative);
        if (SteeringFiles.IsGit(relative) || (context.Fs is PhysicalFileSystem && LeadsIntoGit(context.ProjectRoot, full))) throw Refused(relative, "the folder of git (.git)");
        return full;
    }

    private static bool LeadsIntoGit(string root, string full)
    {
        string rootReal = ProjectPath.Physical(root), real = ProjectPath.Physical(full);
        return ProjectPath.IsInside(rootReal, real) && SteeringFiles.IsGit(Path.GetRelativePath(rootReal, real));
    }

    private static AmpleException Refused(string relative, string what) =>
        new("AMP5202", $"'{(relative.Length > 80 ? relative[..80] + "..." : relative)}' lies in {what}; a command does not write there. Nothing was changed.");
}
