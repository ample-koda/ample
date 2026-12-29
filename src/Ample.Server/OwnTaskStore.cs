using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// Knows which saved assistant tasks this AMPLE wrote itself (findings 233 and 234). The records lie in the project (<c>.ample/ai/assistant-sessions</c>) and travel with it, so a record
/// says nothing about where it was made. For every record AMPLE writes, it keeps the SHA-256 of that text in this user's own folder
/// (<c>ai-own-tasks/&lt;project&gt;/&lt;conversation&gt;/&lt;task&gt;.sha256</c>), under the same key as <see cref="ProjectAccessStore"/>: the project id and the full path. A record of a
/// project from elsewhere, a changed record and an older one that was put back do not match, and only a record that matches may touch a file.
/// </summary>
internal static partial class OwnTaskStore
{
    // the text that is being replaced and the one that replaces it, and one more when AMPLE stopped between the two
    private const int Kept = 3;

    /// <summary>Whether a text can be the id of a conversation or a task: one plain name, so it can be part of a path.</summary>
    /// <param name="id">The text.</param>
    /// <returns>True for 1 to 64 letters, digits and hyphens.</returns>
    internal static bool IsId(string? id) => id is not null && IdShape().IsMatch(id);

    /// <summary>
    /// Writes down that the next text of a record is ours, before the record is replaced: whichever of the two is on the disk after a crash is known, so an Accept that was
    /// interrupted is always recovered.
    /// </summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="session">The conversation.</param>
    /// <param name="task">The task.</param>
    /// <param name="record">The bytes the record will have.</param>
    internal static void Expect(string projectRoot, string session, string task, byte[] record)
    {
        string file = FileOf(projectRoot, session, task);
        Write(file, [.. Read(file).TakeLast(Kept - 1), HashOf(record)]);
    }

    /// <summary>The record is written: an earlier text of it no longer counts, also when somebody puts it back.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="session">The conversation.</param>
    /// <param name="task">The task.</param>
    /// <param name="record">The bytes the record has.</param>
    internal static void Settle(string projectRoot, string session, string task, byte[] record) => Write(FileOf(projectRoot, session, task), [HashOf(record)]);

    /// <summary>Whether this AMPLE wrote a record exactly as it is now, for the project in this folder.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="session">The conversation.</param>
    /// <param name="task">The task.</param>
    /// <param name="record">The bytes of the record.</param>
    /// <returns>True when it did; false also when that cannot be read.</returns>
    internal static bool IsOwn(string projectRoot, string session, string task, byte[] record) =>
        IsId(session) && IsId(task) && Read(FileOf(projectRoot, session, task)).Contains(HashOf(record), StringComparer.Ordinal);

    /// <summary>Forgets the tasks of a conversation that is deleted.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="session">The conversation.</param>
    internal static void Forget(string projectRoot, string session)
    {
        if (!IsId(session)) return;
        try
        {
            string folder = Path.Combine(FolderOf(projectRoot), session);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a hash that stays behind belongs to no record any more
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdShape();

    private static string FolderOf(string projectRoot) => Path.Combine(AmpleHome.DefaultPath(), "ai-own-tasks", ProjectAccessStore.KeyOf(projectRoot));

    private static string FileOf(string projectRoot, string session, string task) => IsId(session) && IsId(task)
        ? Path.Combine(FolderOf(projectRoot), session, task + ".sha256")
        : throw new AmpleException("AMP5458", "This is not the id of an assistant task.");

    private static string HashOf(byte[] record) => Convert.ToHexStringLower(SHA256.HashData(record));

    private static string[] Read(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllLines(file) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void Write(string file, string[] hashes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.ReplaceText(file, string.Join('\n', hashes) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the task goes on; after a restart it can be read, and does not touch a file
            Console.Error.WriteLine($"AMPLE: {file} could not be written ({ex.Message}), so this assistant task can only be read after a restart.");
        }
    }
}
