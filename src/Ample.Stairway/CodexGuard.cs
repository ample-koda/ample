using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Stairway;

/// <summary>
/// What a Codex conversation of the Studio is started with (finding 79). The person's own Codex setup can hold computer use, a browser, connected apps and tool servers of
/// their own (ssh, a test browser); a task about a song gets none of them: the features are off and every tool server named in Codex's own configuration is disabled.
/// Only AMPLE's server is added afterwards.
/// </summary>
public static partial class CodexGuard
{
    private static readonly string[] Off =
    [
        "project_doc_max_bytes=0", "features.memories=false", "features.apps=false", "features.plugins=false", "features.computer_use=false",
        "features.browser_use=false", "features.browser_use_external=false", "features.browser_use_full_cdp_access=false", "features.in_app_browser=false",
        "web_search=\"live\"",
    ];

    /// <summary>The <c>-c</c> arguments for a Codex home (null: the one of the person).</summary>
    /// <param name="codexHome">The Codex home the conversation uses, or null.</param>
    /// <returns>The arguments.</returns>
    public static string[] Arguments(string? codexHome)
    {
        string home = codexHome
            ?? (Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } set
                ? set
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
        return [.. Off.Concat(Servers(Path.Combine(home, "config.toml")).Where(n => n != "ample").Select(n => $"mcp_servers.{n}.enabled=false"))
            .SelectMany(value => new[] { "-c", value })];
    }

    // only the names in the section headers are taken from the file; nothing else of it is kept
    private static IReadOnlyList<string> Servers(string config)
    {
        try
        {
            if (!File.Exists(config)) return [];
            return [.. File.ReadLines(config).Select(line => Header().Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AssistantException("Codex's configuration could not be read, so its own tool servers cannot be switched off: the task is not started.");
        }
    }

    [GeneratedRegex(@"^\s*\[mcp_servers\.([A-Za-z0-9_-]+)[\].]", RegexOptions.CultureInvariant)]
    private static partial Regex Header();
}
