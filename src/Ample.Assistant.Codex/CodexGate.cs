using System.Security.Cryptography;
using System.Text;

namespace Ample.Assistant.Codex;

/// <summary>
/// One Codex account is used by one task at a time, unless the person chose sessions at the same time: its login has a refresh token that works once, and OpenAI says not to share one
/// login file between jobs that run at once (one of them can lose the sign-in; no song is touched by that). The gate is a lock
/// file per account (the user's own Codex home, or the Codex home of a project), so it holds across the projects, the servers and the Studios of this machine. Tasks wait in line instead of
/// being refused.
/// </summary>
public static class CodexGate
{
    private const int RefusalsBeforeGivingUp = 20;

    /// <summary>
    /// The name of the account behind a Codex home; every host uses the same one, or the lock would not hold between them. It names the folder itself: another way to write
    /// the path, a link to it, or null for the home that Codex takes by itself give the same name.
    /// </summary>
    /// <param name="codexHome">The Codex home, or null for the one of the user.</param>
    /// <returns>The key for <see cref="AcquireAsync"/>.</returns>
    public static string KeyOf(string? codexHome)
    {
        string usual = Folder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
        string home = !string.IsNullOrEmpty(codexHome) ? Folder(codexHome)
            : Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } set ? Folder(set) : usual;
        return string.Equals(home, usual, StringComparison.OrdinalIgnoreCase) ? "server-account" : home;   // the name older versions of AMPLE lock
    }

    // the full path with every link on the way followed; a part that is not there (yet) stays as it is written
    private static string Folder(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string at = Path.GetPathRoot(full) ?? string.Empty;
        foreach (string part in full[at.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, part);
            try { at = Directory.ResolveLinkTarget(at, returnFinalTarget: true)?.FullName ?? at; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* not there, or not ours to look at */ }
        }

        return Path.TrimEndingDirectorySeparator(at);
    }

    /// <summary>Waits until the account is free and holds it until the result is disposed.</summary>
    /// <param name="ampleHome">The folder of AMPLE on this machine; the locks are in <c>codex-locks</c> below it.</param>
    /// <param name="key">The account (<see cref="KeyOf"/>).</param>
    /// <param name="ct">Ends the wait.</param>
    /// <param name="waiting">Called once when somebody else has the account, or null.</param>
    /// <param name="together">Whether the person chose separate sessions at the same time: nothing is waited for and nobody waits for this task.</param>
    /// <returns>The lock; disposing it lets the next task in.</returns>
    public static async Task<IDisposable> AcquireAsync(string ampleHome, string key, CancellationToken ct, Action? waiting = null, bool together = false)
    {
        if (together)
        {
            ct.ThrowIfCancellationRequested();
            return new MemoryStream();   // something to dispose, no lock
        }

        string folder = Path.Combine(ampleHome, "codex-locks");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())))[..24] + ".lock");
        for (int refused = 0; ;)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // the file stays (it is empty): removed at the close, two waiting tasks could each lock a file of that name, the old one and a new one
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (IOException)
            {
                waiting?.Invoke();   // somebody else has the account
                waiting = null;
            }
            catch (UnauthorizedAccessException) when (++refused < RefusalsBeforeGivingUp)
            {
                // Windows says this for a file that an older AMPLE is just removing; a folder that really is closed to us is an error after a while
            }

            await Task.Delay(500, ct).ConfigureAwait(false);
        }
    }
}
