using System.Text.Json;
using Ample.Audio.IO;

namespace Ample.Server;

/// <summary>
/// How the server's machine shows its user folder to the web Studio: the choice "User folder in paths" of the Studio on that machine when there is one, else ~. Only for
/// what is shown: a request and a stored file keep the whole path.
/// </summary>
internal static class UserFolderView
{
    /// <summary>A path as it is shown.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The path, with the user folder short unless the machine shows it whole.</returns>
    internal static string Shown(string path)
    {
        string? name = Name(Settings());
        if (name is null) return path;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return FolderText.Rest(path, home, OperatingSystem.IsWindows()) is { } rest ? name + rest : path;
    }

    /// <summary>What stands for the user folder.</summary>
    /// <param name="settings">The text of the Studio's settings file, or null when there is none.</param>
    /// <returns>~ or the own text; null for the full path. A value that cannot be read is ~.</returns>
    internal static string? Name(string? settings)
    {
        if (settings is null) return "~";
        try
        {
            using JsonDocument all = JsonDocument.Parse(settings);
            if (Member(all.RootElement, "UserFolder") is not { } folder) return "~";
            string show = Text(folder, "Show");
            if (show == FolderText.ShowFull) return null;
            string own = Text(folder, "Text").Trim();
            return show == FolderText.ShowOwn && FolderText.NameProblem(own) is null ? own : "~";
        }
        catch (JsonException)
        {
            return "~";
        }
    }

    private static JsonElement? Member(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object
            ? of.EnumerateObject().Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault()
            : null;

    private static string Text(JsonElement of, string name) => Member(of, name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : string.Empty;

    // where the Studio keeps them (StudioSettings.DefaultPath), with the same hook for a test
    private static string? Settings()
    {
        string file = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample", "serendipity", "settings.json");
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
