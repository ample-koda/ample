using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Security;

namespace Ample.Storage.BlackBox;

/// <summary>
/// Reads AMPLE Redux without opening the journal for writing: no repair of a torn line, no folder made, no lock. An encrypted project is not read.
/// </summary>
public static class JournalPeek
{
    /// <summary>The newest records whose kind or payload holds a text, newest first.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="text">The words to look for; empty: every record.</param>
    /// <param name="max">The most records.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The records.</returns>
    public static async ValueTask<IReadOnlyList<JournalRecord>> NewestAsync(
        IFileSystem fs, string projectRoot, string text, int max, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string folder = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "blackbox");
        List<JournalRecord> found = [];
        if (ProjectEncryption.IsEnabled(projectRoot) || !fs.DirectoryExists(folder)) return found;
        foreach (string segment in fs.GetFiles(folder).Where(f => f.EndsWith(".seg", StringComparison.Ordinal)).OrderDescending(StringComparer.Ordinal))
        {
            SegmentRead read = await Journal.ReadSegmentAsync(fs, segment, null, cancellationToken).ConfigureAwait(false);
            found.AddRange(Enumerable.Reverse(read.Records)
                .Where(r => r.Kind.Contains(text, StringComparison.OrdinalIgnoreCase) || r.PayloadJson.Contains(text, StringComparison.OrdinalIgnoreCase)));
            if (found.Count >= max) break;
        }

        return [.. found.Take(max)];
    }
}
