using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Playback.Host;

/// <summary>
/// The settings of the VLC plugin that the Tune-up page writes: <c>vlc-plugin.json</c> in the AMPLE data folder (<c>AMPLE_HOME</c>, else
/// <c>%LOCALAPPDATA%\ample</c>). VLC's own preferences of the plugin (amplet-mode, amplet-prebuffer) win when the person set them there; these
/// apply when they are left at -1. The host reads the file at every new connection, so a change counts from the next song on.
/// </summary>
/// <param name="Mode">The Pulse mode when VLC names none (quick unless the person chose another).</param>
/// <param name="PrebufferSeconds">The sound held back before it plays, at the start and after a seek (0 to 60).</param>
/// <param name="CacheBytes">The most bytes of the host's checkpoint cache.</param>
/// <param name="KeepAliveMinutes">How long the host stays after the last song closed, so the next one starts without a new host (0 to 120).</param>
public sealed record VlcPluginSettings(PlaybackMode Mode, int PrebufferSeconds, long CacheBytes, int KeepAliveMinutes)
{
    /// <summary>The file name in the AMPLE data folder.</summary>
    public const string FileName = "vlc-plugin.json";

    /// <summary>The largest file that is read (the Tune-up writes about 100 bytes).</summary>
    private const int MaxFileBytes = 64 * 1024;

    /// <summary>Gets the settings when there is no file or a value is missing or wrong.</summary>
    public static VlcPluginSettings Default { get; } = new(PlaybackMode.Quick, 0, HostCache.DefaultBytes, 5);

    /// <summary>Gets the keep-alive time.</summary>
    public TimeSpan KeepAlive => TimeSpan.FromMinutes(KeepAliveMinutes);

    /// <summary>The AMPLE data folder: <c>AMPLE_HOME</c> when it is a full path, else <c>ample</c> in the local application data folder; null when there is none.</summary>
    /// <returns>The folder.</returns>
    public static string? DataFolder()
    {
        string? home = Environment.GetEnvironmentVariable("AMPLE_HOME");
        if (home is { Length: > 0 } && Path.IsPathFullyQualified(home)) return home;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return local.Length == 0 ? null : Path.Combine(local, "ample");
    }

    /// <summary>Reads the settings file; a missing, unreadable or broken file gives <see cref="Default"/>, a wrong value its default.</summary>
    /// <param name="path">The file, or null for the one in <see cref="DataFolder"/>.</param>
    /// <returns>The settings.</returns>
    public static VlcPluginSettings Load(string? path = null)
    {
        path ??= DataFolder() is { } folder ? Path.Combine(folder, FileName) : null;
        if (path is null) return Default;
        try
        {
            FileInfo file = new(path);
            if (!file.Exists || file.Length > MaxFileBytes) return Default;
            return Parse(File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Default;
        }
    }

    /// <summary>Reads the settings text.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The settings; what is missing or wrong takes its default.</returns>
    public static VlcPluginSettings Parse(string json)
    {
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return Default;
        }

        if (root is null) return Default;
        PlaybackMode mode = Text(root, "mode") switch
        {
            "song" => PlaybackMode.FromSong,
            "exact" => PlaybackMode.Exact,
            "dynamic" => PlaybackMode.Dynamic,
            "quick" => PlaybackMode.Quick,
            _ => Default.Mode,
        };
        int prebuffer = Whole(root, "prebufferSeconds", 0, 60) ?? Default.PrebufferSeconds;
        long cache = Whole(root, "cacheMegabytes", 64, 1 << 20) is { } mb ? (long)mb << 20 : Default.CacheBytes;
        int keep = Whole(root, "keepAliveMinutes", 0, 120) ?? Default.KeepAliveMinutes;
        return new VlcPluginSettings(mode, prebuffer, cache, keep);
    }

    /// <summary>The settings as the file holds them.</summary>
    /// <returns>The JSON text.</returns>
    public string ToJson()
    {
        string mode = Mode switch { PlaybackMode.FromSong => "song", PlaybackMode.Exact => "exact", PlaybackMode.Dynamic => "dynamic", _ => "quick" };
        JsonObject root = new()
        {
            ["mode"] = mode,
            ["prebufferSeconds"] = PrebufferSeconds,
            ["cacheMegabytes"] = CacheBytes >> 20,
            ["keepAliveMinutes"] = KeepAliveMinutes,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string? Text(JsonObject root, string name) =>
        root[name] is JsonValue v && v.TryGetValue(out string? s) ? s.Trim().ToLowerInvariant() : null;

    private static int? Whole(JsonObject root, string name, int min, int max)
    {
        if (root[name] is not JsonValue v) return null;
        if (v.TryGetValue(out int i)) return i >= min && i <= max ? i : null;
        return v.TryGetValue(out double d) && d >= min && d <= max && d == Math.Floor(d) ? (int)d : null;
    }
}
