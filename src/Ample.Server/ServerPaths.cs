using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// One rule for a folder that a request names with an absolute path (the target of a backup, the folder of a new project, a folder to link into the library):
/// it must be a real absolute path, must not climb with <c>..</c>, must not be or lie in a private <c>.ample</c> folder, and must not be the root of a drive or
/// a system folder of the operating system (security finding 61).
/// </summary>
internal static class ServerPaths
{
    /// <summary>Returns the full path of a folder a request names, or throws AMP5285 when it is not one a person can choose.</summary>
    /// <param name="text">The path as sent.</param>
    /// <param name="what">What the folder is for, for the message ("backup target").</param>
    /// <exception cref="AmpleException">AMP5285 when the path is not allowed.</exception>
    internal static string Folder(string text, string what)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Any(c => c < ' '))
        {
            throw new AmpleException("AMP5285", $"The {what} is empty or has characters that are not allowed.");
        }

        if (!Path.IsPathRooted(text) || text.Replace('\\', '/').Split('/').Any(part => part == ".."))
        {
            throw new AmpleException("AMP5285", $"The {what} must be a full path without '..'.");
        }

        string full = Path.GetFullPath(text);
        string[] parts = full.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (ProjectPath.IsPrivate(string.Join('/', parts), anyDepth: true))
        {
            throw new AmpleException("AMP5285", $"The {what} is in a private .ample folder.");
        }

        if (SystemFolders.Refusal(full) is { } why)
        {
            throw new AmpleException("AMP5285", $"The {what} {why}.");
        }

        return full;
    }

    /// <summary>The folder in an optional field of a request body, checked as <see cref="Folder"/> does; null when the field is absent or empty.</summary>
    /// <param name="body">The body of the request.</param>
    /// <param name="field">The name of the field.</param>
    /// <param name="what">What the folder is for, for the message.</param>
    /// <exception cref="AmpleException">AMP5285 when the path is not allowed.</exception>
    internal static string? OptionalFolder(JsonElement body, string field, string what) =>
        body.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? Folder(text, what)
            : null;

    /// <summary>Returns the full path of a file a request names (an export archive), or throws AMP5285: its folder follows the rules of
    /// <see cref="Folder"/> and its name is a plain file name (security finding 124).</summary>
    /// <param name="text">The path as sent.</param>
    /// <param name="what">What the file is for, for the message ("export file").</param>
    /// <exception cref="AmpleException">AMP5285 when the path is not allowed.</exception>
    internal static string File(string text, string what)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Any(c => c < ' '))
        {
            throw new AmpleException("AMP5285", $"The {what} is empty or has characters that are not allowed.");
        }

        string trimmed = text.TrimEnd('/', '\\');
        string name = trimmed[(trimmed.Replace('\\', '/').LastIndexOf('/') + 1)..];
        if (trimmed.Length != text.Length || name.Length == 0 || name is "." or ".." || ProjectPath.IsPrivate(name)
            || Path.IsPathRooted(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new AmpleException("AMP5285", $"The {what} must name a file.");
        }

        string folder = Folder(trimmed[..^name.Length], what);
        return Path.Combine(folder, name);
    }
}
