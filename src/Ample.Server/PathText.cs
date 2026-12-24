using System.Text.RegularExpressions;
using Ample.Audio.IO;

namespace Ample.Server;

/// <summary>
/// Takes the folders of this machine out of a text that goes to the page (an error, a finding of the Doctor): the page may be on another computer, and where the
/// project, AMPLE and the user's folders lie is nobody's business there. The folders the server knows get a name; any other whole path becomes <c>[path]</c>.
/// </summary>
internal static partial class PathText
{
    /// <summary>Takes the whole paths out of a text.</summary>
    /// <param name="s">The project.</param>
    /// <param name="text">The text.</param>
    /// <returns>The text without a whole path of this machine.</returns>
    internal static string Clean(ProjectSession s, string text) => AnyPath().Replace(Named(s, text), "[path]");

    /// <summary>Takes only the folders this server knows out of a text: for a text about the song, in which a path the person wrote has to stay readable.</summary>
    /// <param name="s">The project.</param>
    /// <param name="text">The text.</param>
    /// <returns>The text.</returns>
    internal static string Named(ProjectSession s, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // the longest first: a project inside the home folder is the project, not a place in the home folder
        foreach ((string folder, string name) in Folders(s).Where(f => f.Folder.Length > 3).OrderByDescending(f => f.Folder.Length))
        {
            StringComparison how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            text = text.Replace(folder, name, how).Replace(folder.Replace('\\', '/'), name, how);
        }

        return text;
    }

    private static IEnumerable<(string Folder, string Name)> Folders(ProjectSession s)
    {
        yield return (Trimmed(s.Root), "the project");
        yield return (Trimmed(ProjectPath.Physical(s.Root)), "the project");
        yield return (Trimmed(s.AmpleRoot), "the AMPLE folder");
        yield return (Trimmed(AppContext.BaseDirectory), "the AMPLE program");
        yield return (Trimmed(AmpleHome.DefaultPath()), "the AMPLE library");
        yield return (Trimmed(Path.GetTempPath()), "the temporary folder");
        yield return (Trimmed(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "the user folder");
    }

    private static string Trimmed(string folder) => folder.Length == 0 ? folder : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    // C:\x or C:/x, \\server\share, and /a/b with at least two names (so a note value such as 1/8 and a single /word stay)
    [GeneratedRegex(@"\b[A-Za-z]:[\\/][^\s'""<>|,;)]*|\\\\[^\s'""<>|,;)]+|(?<![\w.:/\\])/(?:[^\s/'""<>|,;:)]+/)+[^\s'""<>|,;:)]*", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AnyPath();
}
