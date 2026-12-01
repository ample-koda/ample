using System.Text.Json;

namespace Ample.Storage.Projects;

/// <summary>
/// Where the Audiveris that <c>ample packs install audiveris</c> put is: <c>&lt;AMPLE home&gt;/audiveris/installed.json</c> names the program. Used by the score import (optical music recognition),
/// by <c>ample doctor</c> and by the installer's checks, so they all find the same one. The environment variable AMPLE_AUDIVERIS still wins over this.
/// </summary>
public static class AudiverisLocator
{
    /// <summary>The AMPLE user folder as the program finds it: AMPLE_HOME, else <c>ample</c> in the local application data.</summary>
    public static string DefaultHome() => Environment.GetEnvironmentVariable("AMPLE_HOME") is { Length: > 0 } value
        ? Path.GetFullPath(value)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample");

    /// <summary>
    /// The version that <c>ample packs install audiveris</c> wrote into installed.json when it unpacked Audiveris, or null (no marker, or a version that is not a short plain
    /// number such as 5.3.1 or 5.10.0-rc1).
    /// </summary>
    public static string? InstalledVersion(string? home = null)
    {
        try
        {
            string marker = Path.Combine(home ?? DefaultHome(), "audiveris", "installed.json");
            if (!File.Exists(marker) || new FileInfo(marker).Length > 64 * 1024) return null;
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(marker));
            if (!json.RootElement.TryGetProperty("version", out JsonElement element) || element.ValueKind != JsonValueKind.String) return null;
            string text = element.GetString() ?? string.Empty;
            bool plain = text.Length is > 0 and <= 30 && char.IsAsciiDigit(text[0]) && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+');
            return plain ? text : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The Audiveris program of the pack in this AMPLE folder, or null when it is not installed (or its file is gone).</summary>
    public static string? FindExe(string? home = null)
    {
        try
        {
            string folder = Path.Combine(home ?? DefaultHome(), "audiveris");
            string marker = Path.Combine(folder, "installed.json");
            if (!File.Exists(marker))
            {
                return null;
            }

            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(marker));
            if (json.RootElement.TryGetProperty("exe", out JsonElement exe) && exe.ValueKind == JsonValueKind.String && exe.GetString() is { Length: > 0 } relative)
            {
                string full = Path.GetFullPath(Path.Combine(folder, relative));
                return Ample.Audio.IO.ProjectPath.IsInside(Path.GetFullPath(folder), full) && File.Exists(full) ? full : null;   // whole folder names, not the start of the text
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            // a damaged marker counts as not installed
        }

        return null;
    }
}
