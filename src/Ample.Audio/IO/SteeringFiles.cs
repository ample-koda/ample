namespace Ample.Audio.IO;

/// <summary>
/// The files and folders that make another program act when somebody opens the project folder with it later: git (its settings and hooks), an assistant (its instructions, hooks
/// and programs to start) and an editor (its tasks). AMPLE runs none of them. A file that comes from outside (a package, a pasted block, a history or an archive that was received)
/// never gets such a name (security findings 72, 220 and 204). One rule, used by every place that decides on it.
/// </summary>
public static class SteeringFiles
{
    // the names at any depth: an assistant and an editor read them in the folder they are opened in, which may be a folder inside the project
    private static readonly HashSet<string> Assistants = new(StringComparer.OrdinalIgnoreCase) { ".claude", ".mcp.json", "CLAUDE.md", "CLAUDE.local.md", ".codex" };

    private static readonly HashSet<string> Others = new(StringComparer.OrdinalIgnoreCase)
    {
        "AGENTS.md", "AGENTS.override.md", ".agents", "GEMINI.md", ".gemini", ".cursor", ".cursorrules", ".windsurf", ".windsurfrules", ".github",   // assistants
        ".vscode", ".idea", ".vs", ".zed", ".devcontainer", ".devcontainer.json",   // editors
        ".gitmodules", ".gitattributes", ".husky", ".envrc",   // git, and a shell that runs a file of the folder
    };

    /// <summary>
    /// Whether one name gives an assistant instructions, hooks or programs to start (finding 72): the assistant of AMPLE never copies it, writes it or takes it over.
    /// </summary>
    /// <param name="name">The name of a file or folder.</param>
    /// <returns>True when it does.</returns>
    public static bool SteersAnAssistant(string name) => name is not null && Assistants.Contains(ProjectPath.AsOpened(name));

    /// <summary>
    /// Whether a path lies in the folder of git (<c>.git</c>, at any depth, also the file of that name in a submodule), in every spelling that opens it: other case, dots
    /// and spaces at the end, a stream name, the short name (<c>GIT~1</c>), and characters that a file system leaves out.
    /// </summary>
    /// <param name="relative">The path relative to the project.</param>
    /// <returns>True when a part of it is the folder of git.</returns>
    public static bool IsGit(string relative) => ProjectPath.Segments(relative).Exists(IsGitName);

    /// <summary>Whether a file from outside at this path would steer git, an assistant or an editor.</summary>
    /// <param name="relative">The path relative to the project.</param>
    /// <returns>True when a part of the path has such a name.</returns>
    public static bool Steers(string relative) =>
        ProjectPath.Segments(relative).Exists(part => IsGitName(part) || SteersAnAssistant(part) || Others.Contains(ProjectPath.AsOpened(part)));

    private static bool IsGitName(string part)
    {
        string name = ProjectPath.AsOpened(part);
        return name.Equals(".git", StringComparison.OrdinalIgnoreCase)
            || (name.StartsWith("GIT~", StringComparison.OrdinalIgnoreCase) && name.Length > 4 && name.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0);
    }
}
