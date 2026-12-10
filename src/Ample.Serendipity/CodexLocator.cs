using System.IO;
namespace Ample.Serendipity;

/// <summary>Finds the Codex that this machine has, in a way that never needs a shell: the executable, or <c>node</c> plus the <c>codex.js</c> of the npm install.</summary>
internal static class CodexLocator
{
    private static readonly Dictionary<string, (string File, string[] Prefix)?> Cache = new(StringComparer.Ordinal);

    /// <summary>The file to start and the arguments that come before the ones of Codex, or null when Codex cannot be found.</summary>
    public static (string File, string[] Prefix)? Find(string? configured)
    {
        string key = configured ?? string.Empty;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out (string File, string[] Prefix)? known) && (known is null || File.Exists(known.Value.Prefix.Length > 0 ? known.Value.Prefix[0] : known.Value.File)))
            {
                return known;
            }

            (string File, string[] Prefix)? found = Search(configured ?? Environment.GetEnvironmentVariable("AMPLE_CODEX"), Environment.GetEnvironmentVariable("PATH"));
            Cache[key] = found;
            return found;
        }
    }

    /// <summary>Finds Codex from a configured file or from a search path. Only full paths count: a relative entry would be read against the folder the Studio was started from.</summary>
    /// <param name="configured">The file the person named (a full path to an exe or a js file), or null.</param>
    /// <param name="searchPath">The text of the PATH variable.</param>
    /// <returns>The file to start and the arguments before the ones of Codex, or null.</returns>
    internal static (string File, string[] Prefix)? Search(string? configured, string? searchPath)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            // a named program is a full path to a program (not a script that a shell would run, and not a name that is searched for)
            bool exe = configured.EndsWith(".exe", StringComparison.OrdinalIgnoreCase), js = configured.EndsWith(".js", StringComparison.OrdinalIgnoreCase);
            if (!Path.IsPathFullyQualified(configured) || !(exe || js) || !File.Exists(configured))
            {
                return null;
            }

            if (!js)
            {
                return (configured, []);
            }

            return Node(Path.GetDirectoryName(configured), searchPath) is { } runner ? (runner, [configured]) : null;
        }

        foreach (string dir in (searchPath ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Path.IsPathFullyQualified(dir))
            {
                continue;   // "." or "bin" would be the folder the Studio was started from, which can be a project's folder
            }

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    string exe = Path.Combine(dir, "codex.exe");
                    if (File.Exists(exe))
                    {
                        return (exe, []);
                    }

                    if (File.Exists(Path.Combine(dir, "codex.cmd")) && PackageScript(dir) is { } script && Node(dir, searchPath) is { } runner)
                    {
                        return (runner, [script]);   // no node with a full path: this entry is no use, the next one may be
                    }
                }
                else
                {
                    string exe = Path.Combine(dir, "codex");
                    if (File.Exists(exe))
                    {
                        if (PackageScript(Path.GetDirectoryName(exe)!) is { } script && exe.Contains("node", StringComparison.OrdinalIgnoreCase))
                        {
                            if (Node(dir, searchPath) is { } runner) return (runner, [script]);
                            continue;
                        }

                        return (exe, []);
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                // a path entry that cannot be read is skipped
            }
        }

        return null;
    }

    private static string? PackageScript(string dir)
    {
        string[] candidates =
        [
            Path.Combine(dir, "node_modules", "@openai", "codex", "bin", "codex.js"),
            Path.Combine(dir, "..", "lib", "node_modules", "@openai", "codex", "bin", "codex.js"),
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    /// <summary>
    /// The node that goes with an npm install: the one next to the shim when there is one, else the first one on the search path that has a full path. Null when there is none: a bare
    /// name would be searched for by the system, also in the current folder.
    /// </summary>
    private static string? Node(string? dir, string? searchPath)
    {
        string name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        if (dir is not null && Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, name)))
        {
            return Path.Combine(dir, name);
        }

        foreach (string entry in (searchPath ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Path.IsPathFullyQualified(entry) && File.Exists(Path.Combine(entry, name)))
            {
                return Path.Combine(entry, name);
            }
        }

        return null;
    }
}
