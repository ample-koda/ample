using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>What the state file of a project says.</summary>
/// <param name="Provider">The name of the system, or <see cref="SourceControlChoices.OffWord"/> (also when the file is not there or cannot be used).</param>
/// <param name="Problem">Why the file cannot be used, or null.</param>
/// <param name="CanReplace">Whether turning source control on may write a new file in its place.</param>
public sealed record SourceControlFileState(string Provider, string? Problem = null, bool CanReplace = true);

/// <summary>
/// Whether source control is on for a project: <c>.ample/source-control.json</c>, next to the history, so it goes along when the folder is moved or copied (as
/// <c>.git</c> does). The file can come from someone else, so it is data nobody trusts: a format number and the name of a system, never a path, a program or a
/// command. Anything else in it is not looked at, and a file that is too big, broken or behind a link means off, with a sentence that says so.
/// </summary>
public static class SourceControlFile
{
    /// <summary>The name of the file inside the private folder.</summary>
    public const string FileName = ProjectLayout.SourceControlFile;

    /// <summary>The format this AMPLE writes, and the newest it reads.</summary>
    public const int Format = 1;

    /// <summary>The largest file that is read, in bytes.</summary>
    public const int MaxBytes = 4096;

    private const int MaxName = 32;
    private const string Off = "Source control is off: ";

    /// <summary>Reads the state; writes nothing and follows no link.</summary>
    /// <param name="project">The project folder.</param>
    /// <returns>The state.</returns>
    public static SourceControlFileState Read(string project)
    {
        string path = PathOf(project);
        try
        {
            if (LinkIn(project) is { } link) return Unusable(link, canReplace: false);
            FileInfo file = new(path);
            if (!file.Exists) return Directory.Exists(path) ? Unusable("there is a folder in its place.", canReplace: false) : new SourceControlFileState(SourceControlChoices.OffWord);
            if (file.Length == 0) return Broken;
            using FileStream stream = Ample.Audio.IO.AtomicFile.OpenShared(path);
            byte[] bytes = new byte[MaxBytes + 1];   // never more than this is read
            int read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return read > MaxBytes ? Unusable("it has a size no such file has.") : Parse(bytes.AsSpan(0, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SourceControlFileState(SourceControlChoices.OffWord, $"{Off}{Shown} cannot be read. {ex.Message}", CanReplace: false);
        }
    }

    /// <summary>Keeps the state, through a new file under a random name that takes the place of the old one (<see cref="SafeFile"/>, <c>AtomicFile</c>).</summary>
    /// <param name="project">The project folder.</param>
    /// <param name="provider">The name of the system, or <see cref="SourceControlChoices.OffWord"/>.</param>
    /// <exception cref="IOException">The file cannot be written, or a link is in its place; nothing was changed.</exception>
    public static void Write(string project, string provider)
    {
        if (!IsName(provider)) throw new ArgumentException("This is not the name of a source control system.", nameof(provider));
        if (LinkIn(project) is { } link) throw new IOException($"{Shown} was not written: {link}");
        JsonObject state = new() { ["format"] = Format, ["provider"] = provider };
        SafeFile.Replace(PathOf(project), state.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n");
    }

    private static string Shown => $"{ProjectLayout.AmpleFolder}/{FileName}";

    private static string PathOf(string project) => Path.Combine(Path.GetFullPath(project), ProjectLayout.AmpleFolder, FileName);

    // a link would make this read or write a file of another place
    private static string? LinkIn(string project)
    {
        string path = PathOf(project);
        return IsLink(Path.GetDirectoryName(path)!) || IsLink(path) ? "there is a link in its place." : null;
    }

    private static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static SourceControlFileState Unusable(string why, bool canReplace = true) => new(
        SourceControlChoices.OffWord, $"{Off}{Shown} of this project cannot be used, {why}{(canReplace ? " Turn source control on again to choose a system." : string.Empty)}", canReplace);

    private static SourceControlFileState Parse(ReadOnlySpan<byte> bytes)
    {
        try
        {
            Utf8JsonReader reader = new(bytes, new JsonReaderOptions { MaxDepth = 4 });
            using JsonDocument text = JsonDocument.ParseValue(ref reader);
            JsonElement state = text.RootElement;
            if (reader.Read() || state.ValueKind != JsonValueKind.Object || state.EnumerateObject().GroupBy(p => p.Name).Any(p => p.Count() > 1)) return Broken;
            if (!state.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out int number) || number < 1) return Broken;
            if (number > Format) return Unusable("a newer AMPLE wrote it. Open the project with that AMPLE.", canReplace: false);
            return state.TryGetProperty("provider", out JsonElement provider) && provider.ValueKind == JsonValueKind.String && provider.GetString() is { } name && IsName(name)
                ? new SourceControlFileState(name)
                : Broken;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Broken;   // InvalidOperationException: a text that is no Unicode
        }
    }

    private static SourceControlFileState Broken => Unusable("it is broken.");

    // small letters, digits and dashes: it is shown to the person and compared with the names this program has, nothing else
    private static bool IsName(string text) => text.Length is > 0 and <= MaxName && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}
