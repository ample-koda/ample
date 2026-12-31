using System.IO;
using System.Text.Json;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity.Remote;

/// <summary>
/// Where the native Studio finds a remote AMPLE for Fuse (W41): the person's own settings (a file next to the Studio settings), never a project. The file
/// holds the address and the user name only; the password or the session token is in the Windows Credential Manager (<see cref="CredentialStore"/>), and
/// a <c>password</c> or <c>token</c> written into the file is not read.
/// </summary>
public sealed class RemoteStudioSettings
{
    /// <summary>Gets or sets the address of the server's AMPLE (https, or http only to this machine).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the user to sign in as; empty to use a session token from the credential store instead.</summary>
    public string User { get; set; } = string.Empty;

    /// <summary>Gets or sets the total limit of the local cache of the server's takes, in bytes (finding 66; <c>cacheLimitGb</c> in the file).</summary>
    public long CacheLimitBytes { get; set; } = RemoteTakeCache.DefaultMaxTotalBytes;

    /// <summary>Gets the folder of the cache of this server and user: next to the Studio settings, named by a hash this machine makes (never by text of
    /// the server).</summary>
    public string CacheFolder
    {
        get
        {
            byte[] key = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Url.TrimEnd('/') + "\n" + User));
            return Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "remote-cache", Convert.ToHexStringLower(key)[..16]);
        }
    }

    /// <summary>Gets the file of the settings, next to the Studio's own settings.</summary>
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "remote-fuse.json");

    /// <summary>Gets the name under which the credential is kept.</summary>
    public string CredentialTarget => CredentialStore.Target(Url, User.Length > 0 ? User : "token");

    /// <summary>Reads the settings, or null when there are none (or the file cannot be read).</summary>
    /// <param name="path">The file.</param>
    /// <returns>The settings.</returns>
    public static RemoteStudioSettings? Load(string path)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
            string? Text(string name) => json.RootElement.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Text("url") is not { Length: > 0 } url) return null;
            RemoteStudioSettings read = new() { Url = url.Trim(), User = Text("user")?.Trim() ?? string.Empty };
            if (json.RootElement.TryGetProperty("cacheLimitGb", out JsonElement gb) && gb.ValueKind == JsonValueKind.Number && gb.TryGetDouble(out double g)
                && g >= 0.01 && g <= 100_000)
            {
                read.CacheLimitBytes = (long)(g * 1024 * 1024 * 1024);
            }

            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes the settings: the address, the user and the cache limit, never a password or a token (those go to the credential store).</summary>
    /// <param name="path">The file.</param>
    /// <returns>True when it was written.</returns>
    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            double gb = Math.Round(CacheLimitBytes / (1024.0 * 1024 * 1024), 3);
            // security-ok: the settings of this machine, not a file of a project
            File.WriteAllText(path, JsonSerializer.Serialize(new { url = Url, user = User, cacheLimitGb = gb }, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Makes the options of the client: the credential is read from the credential store when the client needs it, the connection is direct
    /// (the client refuses plain http to another machine), and a lost connection is tried again once, quickly, so the chain turns Stale soon.</summary>
    /// <param name="credential">Where the password or token comes from; null for the credential store.</param>
    /// <returns>The options.</returns>
    public RemoteOptions ToOptions(Func<string?>? credential = null)
    {
        Func<string?> read = credential ?? (() => CredentialStore.Read(CredentialTarget));
        return new RemoteOptions
        {
            Url = Url,
            Mode = RemoteMode.Direct,
            User = User,
            PasswordProvider = User.Length > 0 ? read : () => null,
            TokenProvider = User.Length > 0 ? null : read,
            Attempts = 2,
            Backoff = [TimeSpan.FromMilliseconds(250)],
        };
    }
}
