using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>
/// The backup folder the person chose for a project, kept in the Studio's own folder on this computer. A project remembers its last backup in a file inside the
/// project, which whoever made the project could have written, so that note never names a folder to write to; this one does.
/// </summary>
/// <param name="studioFolder">The Studio's own folder (where its settings are).</param>
/// <param name="projectRoot">The project folder.</param>
public sealed class BackupFolders(string studioFolder, string projectRoot)
{
    private sealed record Kept(string Folder);

    private string FilePath => Path.Combine(studioFolder, "backup-folders", RecoveryDrafts.KeyOf(projectRoot) + ".json");

    /// <summary>Gets the folder, or null when none was chosen here (or it cannot hold the backups of this project).</summary>
    /// <returns>The folder.</returns>
    public string? Read()
    {
        try
        {
            string? folder = File.Exists(FilePath) ? JsonSerializer.Deserialize<Kept>(File.ReadAllText(FilePath))?.Folder : null;
            return BackupRules.TargetError(projectRoot, folder) is null ? folder : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;   // unknown is the safe answer: no automatic backup, and the person chooses the folder again
        }
    }

    /// <summary>Remembers the folder the person chose.</summary>
    /// <param name="folder">The folder.</param>
    public void Write(string folder)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.Replace(FilePath, JsonSerializer.Serialize(new Kept(Path.GetFullPath(folder))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is asked again next time; the backup itself does not depend on this
        }
    }
}
