using System.Diagnostics;

namespace Ample.Cli;

/// <summary>
/// <c>ample doctor --assistant</c>: is Codex usable for Koda? Optional, never a failure (installer plan, decision 24).
/// It only reads local state: it starts <c>codex --version</c> and looks whether a Codex login file exists (it never reads it).
/// </summary>
internal static class AssistantCheck
{
    internal static (string Level, string Text, string Fix) Run(Func<string, string?>? versionOf = null, Func<bool>? hasLogin = null)
    {
        versionOf ??= Version;
        hasLogin ??= LoginExists;
        string? version = versionOf("codex") ?? (OperatingSystem.IsWindows() ? versionOf("codex.cmd") : null);
        if (version is null)
        {
            return ("note", "Codex is not installed: Koda works in docs-only mode (answers from the documentation, cannot ask follow-up questions).", "Optional. Install the Codex CLI (npm install -g @openai/codex) and sign in to get the full assistant.");
        }

        return hasLogin()
            ? ("ok", $"Codex {version} is installed and signed in: Koda works as the full assistant.", string.Empty)
            : ("note", $"Codex {version} is installed but not signed in: Koda works in docs-only mode.", "Optional. Run: codex login");
    }

    /// <summary>
    /// The optional browser of the assistant (installer plan, decision 26): is the koda-browser pack installed? Never a failure.
    /// <paramref name="home"/> is the AMPLE user folder; the pack lives in its koda-browser folder.
    /// </summary>
    internal static (string Level, string Text, string Fix) Browser(string home)
    {
        (string level, string text, string fix, _) = BrowserStatus(home, current: null);
        return (level, text, fix);
    }

    /// <summary>
    /// The same check with the version of this AMPLE: a pack that was installed by an older AMPLE (its .ample-version is lower, or missing) is installed but out of date, a note with
    /// <c>Update</c> set so that the Tune-up ticks the update for the person. With <paramref name="current"/> null nothing is compared.
    /// </summary>
    internal static (string Level, string Text, string Fix, bool Update) BrowserStatus(string home, string? current)
    {
        string folder = Path.Combine(home, "koda-browser");
        bool installed = Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        if (installed && current is not null)
        {
            string stamp = ReadStamp(folder);
            if (IsOlder(stamp, current))
            {
                string was = stamp.Length > 0 ? stamp : "an unknown version";
                return ("note", $"koda-browser is installed but comes from {was}; this AMPLE is {current}.", "Optional. Run: ample packs install koda-browser", true);
            }
        }

        (string level, string text, string fix) = BrowserOld(home);
        if (level == "ok" && current is not null && ReadStamp(folder) is { Length: > 0 } version)
        {
            text = $"version {version}: koda-browser is installed, Koda can use a web browser when a task needs one.";
        }

        return (level, text, fix, false);
    }

    /// <summary>The version a pack was installed with, or empty (an older install has none, an unreadable stamp counts the same).</summary>
    private static string ReadStamp(string folder)
    {
        try
        {
            string path = Path.Combine(folder, KodaBrowserInstall.VersionStampName);
            return File.Exists(path) && new FileInfo(path).Length < 100 ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Whether <paramref name="installed"/> is lower than <paramref name="current"/>: compared as numbers a.b.c (a pre-release or build suffix is ignored). An empty or unreadable
    /// installed version counts as lower (it cannot be shown to be current); an unreadable current version never asks for an update.
    /// </summary>
    internal static bool IsOlder(string installed, string current)
    {
        if (!TryNumbers(current, out System.Version? now)) return false;
        return !TryNumbers(installed, out System.Version? had) || had < now;
    }

    private static bool TryNumbers(string text, out System.Version? version)
    {
        string core = text.Split('+')[0].Split('-')[0].Trim();
        return System.Version.TryParse(core, out version);
    }

    private static (string Level, string Text, string Fix) BrowserOld(string home)
    {
        string folder = Path.Combine(home, "koda-browser");
        return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()
            ? ("ok", $"koda-browser is installed ({folder}): Koda can use a web browser when a task needs one.", string.Empty)
            : ("note", "koda-browser is not installed: Koda cannot use a web browser (everything else works).", "Optional. Run: ample packs install koda-browser");
    }
    private static string? Version(string program)
    {
        try
        {
            ProcessStartInfo start = new(Ample.Core.Abstractions.ProgramSearch.Full(program), "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process? p = Process.Start(start);
            if (p is null) return null;
            string text = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Split('\n')[0].Trim();
            if (!p.WaitForExit(8000)) { p.Kill(); return null; }
            return p.ExitCode == 0 && text.Length > 0 ? text : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static bool LoginExists()
    {
        string home = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } h ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        return File.Exists(Path.Combine(home, "auth.json"));
    }
}
