namespace Ample.Playback.Host;

/// <summary>
/// The folder the host keeps the checkpoints of the exact sound in between opens. The host chooses it (command line or the user's cache folder), never a song or a project
/// file, and it is capped in bytes: the engine's store removes the oldest files first when the cap is reached.
/// </summary>
public static class HostCache
{
    /// <summary>The cap when nothing else is said (4 GiB).</summary>
    public const long DefaultBytes = 4L << 30;

    /// <summary>Gets the default folder: <c>ample/vlc-host-cache</c> under the user's local application data folder, or null when the machine has none.</summary>
    public static string? DefaultFolder()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return local.Length == 0 ? null : Path.Combine(local, "ample", "vlc-host-cache");
    }

    /// <summary>
    /// Works out the cache the host runs with. A refusal is told once through <paramref name="warn"/> and the host then runs without a cache; it never fails to start.
    /// </summary>
    /// <param name="folder">The <c>--cache</c> value, or null for the default folder.</param>
    /// <param name="bytes">The <c>--cache-bytes</c> value, or null for <see cref="DefaultBytes"/>.</param>
    /// <param name="warn">Told why there is no cache.</param>
    /// <returns>The folder (null: no cache) and the cap.</returns>
    public static (string? Folder, long Bytes) Resolve(string? folder, long? bytes, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(warn);
        long cap = bytes ?? DefaultBytes;
        if (cap <= 0)
        {
            warn("the cache is off: --cache-bytes must be above 0");
            return (null, DefaultBytes);
        }

        string? wanted = folder ?? DefaultFolder();
        if (wanted is null)
        {
            warn("the cache is off: the machine has no local application data folder");
            return (null, cap);
        }

        string? full = Prepare(wanted, out string? reason);
        if (full is null) warn("the cache is off: " + reason);
        return (full, cap);
    }

    /// <summary>
    /// Checks and makes the folder. A relative path, a path with a NUL, or a folder that is a link is refused, so the cache can never be pointed at another place by a link.
    /// </summary>
    /// <param name="folder">The folder asked for.</param>
    /// <param name="reason">Why it is refused, or null.</param>
    /// <returns>The full path, or null when it is refused.</returns>
    public static string? Prepare(string folder, out string? reason)
    {
        reason = null;
        if (string.IsNullOrWhiteSpace(folder) || folder.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(folder))
        {
            reason = "the cache folder must be a full path";
            return null;
        }

        string full = Path.GetFullPath(folder);
        try
        {
            Directory.CreateDirectory(full);
            if (new DirectoryInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                reason = "the cache folder is a link";
                return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reason = "the cache folder cannot be made: " + e.Message;
            return null;
        }

        return full;
    }
}
