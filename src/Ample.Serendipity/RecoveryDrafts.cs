using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>A recovery draft: the text of a changed file as it was at the last pause, and the hash of the saved text it was based on.</summary>
/// <param name="Path">The project-relative path of the file.</param>
/// <param name="BaseHash">The SHA-256 of the saved text the changes were made on.</param>
/// <param name="Text">The text of the draft.</param>
/// <param name="At">When it was written (UTC).</param>
public sealed record RecoveryDraft(string Path, string BaseHash, string Text, DateTimeOffset At);

/// <summary>
/// The recovery drafts of one project (plan/native-studio-redux.md, R-03): while a file has changes its text is written here after every pause, so a crash, a power cut or a
/// closed window never loses more than the last two seconds. The drafts live outside the project (in the Studio's own folder of the person, one folder per project), so writing
/// them never needs the project slot and never changes a project file outside a command. A draft is offered when the file is opened again; it is never restored or deleted without a choice.
/// </summary>
/// <param name="folder">The folder of the drafts of this project.</param>
public sealed class RecoveryDrafts(string folder)
{
    /// <summary>The longest text that is kept as a draft (a bigger one is not written: the Redux journal still has its steps).</summary>
    public const int MaxChars = 20_000_000;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Gets the folder of the drafts.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets the folder of the drafts of a project: under the Studio's folder, named by a hash of the full path of the project (no text of the project becomes a path).</summary>
    /// <param name="studioFolder">The Studio's own folder (where its settings are).</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderFor(string studioFolder, string projectRoot) =>
        System.IO.Path.Combine(studioFolder, "recovery", KeyOf(projectRoot));

    /// <summary>The name the Studio's own folder uses for a project: a hash of its full path, so no text of the project becomes a path.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The name.</returns>
    public static string KeyOf(string projectRoot) => ReduxPatch.Hash(System.IO.Path.GetFullPath(projectRoot).ToUpperInvariant())[..24];

    private string FileOf(string relativePath) => System.IO.Path.Combine(Folder, ReduxPatch.Hash(relativePath)[..32] + ".json");

    /// <summary>Writes (or replaces) the draft of a file, through a temporary file so a crash never leaves half a draft.</summary>
    /// <param name="relativePath">The project-relative path.</param>
    /// <param name="savedText">The saved text the changes were made on.</param>
    /// <param name="text">The text now.</param>
    /// <param name="at">When.</param>
    /// <returns>True when it was written; false when it is too big or the folder cannot be written.</returns>
    public bool Save(string relativePath, string savedText, string text, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(savedText);
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxChars) return false;
        string file = FileOf(relativePath);
        try
        {
            Directory.CreateDirectory(Folder);
            SafeFile.Replace(file, JsonSerializer.Serialize(new RecoveryDraft(relativePath, ReduxPatch.Hash(savedText), text, at)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Reads the draft of a file, or null. A draft that does not read, or that names another file, is not offered (a damaged one is kept aside as <c>.bad</c>).</summary>
    /// <param name="relativePath">The project-relative path.</param>
    /// <returns>The draft, or null.</returns>
    public RecoveryDraft? Load(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string file = FileOf(relativePath);
        if (!File.Exists(file)) return null;
        try
        {
            RecoveryDraft? draft = JsonSerializer.Deserialize<RecoveryDraft>(File.ReadAllText(file), Json);
            if (draft is null || draft.Text is null || !string.Equals(draft.Path, relativePath, StringComparison.Ordinal)) return null;
            return draft;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { File.Move(file, file + ".bad", overwrite: true); }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException) { /* it stays where it is */ }
            return null;
        }
    }

    /// <summary>Reads every draft of the project (a draft that does not read is left out), by path.</summary>
    /// <returns>The drafts.</returns>
    public IReadOnlyList<RecoveryDraft> All()
    {
        List<RecoveryDraft> found = [];
        try
        {
            foreach (string file in Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json") : [])
            {
                try
                {
                    RecoveryDraft? draft = JsonSerializer.Deserialize<RecoveryDraft>(File.ReadAllText(file), Json);
                    // the file name is the hash of the path: a draft under another name was not written by the Studio for this file
                    if (draft is { Path: not null, Text: not null, BaseHash: not null } && string.Equals(FileOf(draft.Path), file, StringComparison.OrdinalIgnoreCase)) found.Add(draft);
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // it is offered (or kept aside as .bad) when its file is opened, as always
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return [.. found.OrderBy(d => d.Path, StringComparer.Ordinal)];
    }

    /// <summary>Removes the draft of a file (after a save, a choice to discard it, or when it equals the file).</summary>
    /// <param name="relativePath">The project-relative path.</param>
    public void Delete(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        try { File.Delete(FileOf(relativePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a draft that cannot be removed now is offered again; nothing is lost */ }
    }
}
