using System.IO;

namespace Ample.Stairway;

/// <summary>A folder outside the copy that the person allowed the assistant to write in, for one project (R2).</summary>
public sealed class AssistantGrant
{
    /// <summary>The project it was given for (full path).</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>The folder (full path).</summary>
    public string Folder { get; set; } = string.Empty;
}

/// <summary>
/// The lasting permissions of the assistant (R2): opt-in only. Nothing is allowed until the person answers "Always for this project" to a question; the permission is kept in
/// the person's own Studio settings (never in the project, so a downloaded project brings none), it is read again at every question (taking it back works at once), and
/// the setting "never" refuses without asking. One rule, <see cref="MayBeGranted"/>, says which folders can be given at all.
/// </summary>
/// <param name="never">Whether the person chose "never" in the settings.</param>
/// <param name="list">The permissions as they are now.</param>
/// <param name="add">Keeps a new permission.</param>
public sealed class AssistantGrants(Func<bool> never, Func<IReadOnlyList<AssistantGrant>> list, Action<AssistantGrant> add)
{
    /// <summary>The most permissions that are kept.</summary>
    public const int MaxGrants = 100;

    /// <summary>Whether writing outside the copy is refused without a question.</summary>
    public bool Never => never();

    /// <summary>Whether a folder is allowed for a project: it, or a folder above it, was granted and may still be granted.</summary>
    public bool Allows(string project, string folder) =>
        !Never && MayBeGranted(folder) && list().Any(g => Same(g.Project, project) && MayBeGranted(g.Folder) && IsUnder(g.Folder, folder));

    /// <summary>Keeps a permission, when the folder may be granted.</summary>
    public void Grant(string project, string folder)
    {
        if (!Never && MayBeGranted(folder)) add(new AssistantGrant { Project = Full(project), Folder = Full(folder) });
    }

    /// <summary>
    /// Whether a folder can be given for a project at all: a full local path without "..", not a drive, not the profile itself, nothing of Windows, of installed programs or of
    /// the settings of programs (AppData, folders whose name starts with a dot), and not a link.
    /// </summary>
    public static bool MayBeGranted(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Length > 400 || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal)) return false;
        if (folder.Split('/', '\\').Any(part => part == ".." || (part.Length > 1 && part[0] == '.') || part.EndsWith('.') ||
            part.EndsWith(' ') || part.Contains('~', StringComparison.Ordinal))) return false;
        string full = Full(folder);
        if (full.IndexOf(':', 2) >= 0 || Path.GetPathRoot(full) is not { } drive || Same(full, drive)) return false;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0 && IsUnder(full, profile)) return false;   // the profile itself, or a folder above it
        Environment.SpecialFolder[] closed =
        [
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
        ];
        foreach (Environment.SpecialFolder special in closed)
        {
            string path = Environment.GetFolderPath(special);
            if (path.Length > 0 && (IsUnder(path, full) || IsUnder(full, path))) return false;
        }

        for (DirectoryInfo? at = new(full); at is not null; at = at.Parent)
        {
            if (at.Exists && (at.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        }

        return true;
    }

    /// <summary>Whether <paramref name="child"/> is <paramref name="parent"/> or lies inside it (both made full first).</summary>
    public static bool IsUnder(string parent, string child)
    {
        string above = Full(parent), below = Full(child);
        return Same(above, below) || below.StartsWith(Path.EndsInDirectorySeparator(above) ? above : above + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
}
