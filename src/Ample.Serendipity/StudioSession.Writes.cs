using System.Collections.Concurrent;
using System.IO;

namespace Ample.Serendipity;

/// <summary>The files of the project beside the song: the changes that are on their way to the disk, and the word that a file changed.</summary>
public sealed partial class StudioSession
{
    // the time of a write whose change was told, or that changed nothing
    private readonly ConcurrentDictionary<string, DateTime> knownWrites = new(StringComparer.OrdinalIgnoreCase);
    private SequenceWrites? sequences;
    private long filesRevision;

    /// <summary>Gets the changes of sequence files that are on their way to the disk.</summary>
    internal SequenceWrites Sequences => LazyInitializer.EnsureInitialized(ref sequences, () => new SequenceWrites(SaveFileAsync, ReadOrNull))!;

    /// <inheritdoc/>
    public long FilesRevision => Interlocked.Read(ref filesRevision);

    /// <summary>A file that songs read has other content now: what was made from the text of a song alone is made again at the next ask.</summary>
    internal void FilesTouched() => Interlocked.Increment(ref filesRevision);

    /// <summary>Whether the last write of a file was one of this session that needs no word any more.</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>True when it was told, or changed nothing.</returns>
    internal bool KnowsWrite(string relative)
    {
        string full = Path.GetFullPath(Path.Combine(ProjectRoot, relative));   // a path of the watcher, inside the project
        return knownWrites.TryGetValue(full, out DateTime at) && File.GetLastWriteTimeUtc(full) == at;
    }

    /// <summary>Keeps what could not be written as drafts, which are offered when the file is opened: the project closes, or the file goes to a tab.</summary>
    /// <param name="only">The one file that goes to a tab, or null for all of them.</param>
    /// <returns>What to tell the person, or null; and whether everything is written or kept.</returns>
    internal async Task<(string? Said, bool Kept)> LeaveFilesAsync(string? only = null)
    {
        if (only is null ? !Sequences.Any : Sequences.TextOf(only) is null) return (null, true);
        (string? said, IReadOnlyList<SequenceWrites.Refusal> refusals) = await Sequences.SettleAllAsync().ConfigureAwait(false);
        SequenceWrites.Refusal[] refused = [.. refusals.Where(r => only is null || string.Equals(r.Full, only, StringComparison.OrdinalIgnoreCase))];
        if (said is not { } problem) return (null, true);
        if (only is not null)
        {
            if (refused.Length == 0 && Sequences.TextOf(only) is null) return (null, true);   // it is another file that could not be written
            if (refused.Length > 0) problem = refused[^1].Why;
        }

        bool Draft(string full, string? before, string text) => Drafts.Save(RelativePath(full), before ?? string.Empty, text, DateTimeOffset.UtcNow);
        bool kept = true;
        IReadOnlyList<string> left = await Task.Run(() =>
        {
            foreach (SequenceWrites.Refusal each in refused) kept &= Draft(each.Full, each.Before, each.NewText);   // nobody holds these any more
            return Sequences.HandOver(Draft, only);
        }).ConfigureAwait(false);
        return kept && left.Count == 0 ? (problem + " A draft of it was kept.", true) : (problem + " A draft could not be kept either.", false);
    }

    // after a write of this session: a song tells its change by its own text, and a song that imports it hears it from the watcher
    private void Wrote(string full, bool changed)
    {
        bool song = string.Equals(Path.GetExtension(full), ".amplet", StringComparison.OrdinalIgnoreCase);
        if (!changed || !song) knownWrites[Path.GetFullPath(full)] = File.GetLastWriteTimeUtc(full);
        // only a file a song reads touches Pulse (what the watcher watches): a note or a settings file saved in a tab is no input of a build
        if (changed && !song && IsRead(full)) FilesTouched();
    }

    private bool IsRead(string full)
    {
        string relative = Path.GetRelativePath(ProjectRoot, full).Replace('\\', '/');
        return SampleWatcher.Watches(relative);
    }

    // null only when there is nothing: a folder in the place of the file is a file that cannot be read, not one that was removed
    private static string? ReadOrNull(string full) => File.Exists(full) || Directory.Exists(full) ? File.ReadAllText(full) : null;

    // the comparison only says whether something changed: a file that cannot be read now counts as another one
    private static bool HoldsNow(string full, string text)
    {
        try { return ReadOrNull(full) == text; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
