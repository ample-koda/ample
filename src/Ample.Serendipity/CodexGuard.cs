using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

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
        return [.. Off.Concat(Servers(Path.Combine(home, "config.toml")).Where(n => n != "ample").Select(n => $"mcp_servers.{Key(n)}.enabled=false"))
            .SelectMany(value => new[] { "-c", value })];
    }

    // only the names in the section headers are taken from the file; nothing else of it is kept
    private static IReadOnlyList<string> Servers(string config)
    {
        try
        {
            if (!File.Exists(config)) return [];
            List<string> names = [];
            foreach (string line in File.ReadLines(config))
            {
                string text = line.TrimStart();
                if (!NamesServersChecked(text)) continue;   // only a line that begins with the key (or the table) of the servers; a comment or a word inside a value is not one
                Match header = SafeRegex.Match(Header(), text);
                if (header.Success) names.Add(header.Groups[1].Success ? header.Groups[1].Value : header.Groups[2].Success ? header.Groups[2].Value : header.Groups[3].Value);
                else
                {
                    throw new AssistantException(
                        "Codex's configuration names tool servers in a form the Studio does not read (" + text.Split('=')[0].Trim()
                        + "), so they cannot all be switched off: the task is not started.");
                }
            }

            return [.. names.Distinct(StringComparer.Ordinal)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AssistantException("Codex's configuration could not be read, so its own tool servers cannot be switched off: the task is not started.");
        }
    }

    // a line that cannot be checked in time is not skipped: it could name servers that then stay switched on, so the task is not started
    private static bool NamesServersChecked(string text)
    {
        try { return NamesServers().IsMatch(text); }
        catch (RegexMatchTimeoutException)
        {
            throw new AssistantException("Codex's configuration has a line that could not be checked in time, so its tool servers cannot all be switched off: the task is not started.");
        }
    }

    // the name of a server is a bare key, or a key in double quotes
    private static string Key(string name) => SafeRegex.IsMatch(Bare(), name)
        ? name
        : "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Bare();

    // a table header or a key at the start of a line: [mcp_servers..., [[mcp_servers..., [ "mcp_servers"..., mcp_servers = ..., mcp_servers.x = ...
    [GeneratedRegex(@"^\[*\s*[""']?mcp_servers", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NamesServers();

    [GeneratedRegex(@"^\[mcp_servers\.(?:""([^""\r\n]+)""|'([^'\r\n]+)'|([A-Za-z0-9_-]+))(?:\]|\.)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
