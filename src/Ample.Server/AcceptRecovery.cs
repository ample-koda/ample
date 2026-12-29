using System.Security.Cryptography;
using System.Text;

namespace Ample.Server;

/// <summary>One file that an Accept writes.</summary>
/// <param name="Path">The path in the project.</param>
/// <param name="Before">The text it had, or null when there was no file.</param>
/// <param name="After">The SHA-256 that Accept leaves; null when it removes the file, empty when that is not known (a record of an older version).</param>
/// <param name="Included">True for a sound or picture that comes along, false for a text.</param>
internal sealed record AcceptWrite(string Path, string? Before, string? After, bool Included);

/// <summary>One move that an Accept makes, saved before it is made.</summary>
/// <param name="Id">The proposed move.</param>
/// <param name="From">Where the file or folder is.</param>
/// <param name="To">Where it goes.</param>
/// <param name="IsDir">Whether it is a folder.</param>
/// <param name="Texts">The songs and modules whose references follow, by their path before the move.</param>
internal sealed record AcceptMove(string Id, string From, string To, bool IsDir, AcceptWrite[] Texts);

/// <summary>What is needed to undo an accepted proposal safely. Pure where possible, so it is tested without a server.</summary>
internal static class AcceptRecovery
{
    /// <summary>The SHA-256 of a file as it is now, or null when the file does not exist.</summary>
    internal static string? HashOfFile(string full) => File.Exists(full) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(full))) : null;

    /// <summary>The SHA-256 of a text as AMPLE writes it.</summary>
    internal static string HashOfText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>What has to happen with a file when an Accept is taken back. Only what Accept wrote goes: what somebody else wrote or removed stays so.</summary>
    /// <param name="write">What Accept wrote there.</param>
    /// <param name="current">The hash of the file now (null when it does not exist).</param>
    /// <returns>What to do.</returns>
    internal static TakeBack Fate(AcceptWrite write, string? current)
    {
        string? before = write.Before is null ? null : HashOfText(write.Before);
        if (current == before) return TakeBack.Nothing;
        if (current is not null && current != write.After) return TakeBack.Keep;
        // Accept replaces a file in one step, so it never leaves the place of a text empty: somebody removed it. Not known of a record of an older version (an empty hash)
        if (current is null && !string.IsNullOrEmpty(write.After)) return TakeBack.Keep;
        return write.Before is null ? TakeBack.Remove : TakeBack.Restore;
    }

    /// <summary>
    /// The files that are not the way Accept left them: the recorded hash (null: the file was not there) differs from the current one.
    /// Undoing the proposal would overwrite the work that was done in them after Accept.
    /// </summary>
    /// <param name="recorded">Project path to the hash that Accept left (null when it left no file).</param>
    /// <param name="current">The hash of a path now (null when the file does not exist).</param>
    /// <returns>The changed paths in order.</returns>
    internal static IReadOnlyList<string> ChangedSince(IReadOnlyDictionary<string, string?> recorded, Func<string, string?> current) =>
        [.. recorded.Where(pair => !string.Equals(pair.Value, current(pair.Key), StringComparison.Ordinal)).Select(pair => pair.Key).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Whether an applied proposal has lost what it needs to be undone: it changed files other than the song, but nothing was kept
    /// to restore them (a proposal accepted before this data was saved, and the server restarted since).
    /// </summary>
    internal static bool RecoveryMissing(bool applied, int undoCount, int includedCount, int otherChanges) =>
        applied && otherChanges > 0 && undoCount == 0 && includedCount == 0;
}

/// <summary>What happens with a file when an Accept is taken back.</summary>
internal enum TakeBack
{
    /// <summary>It is as it was.</summary>
    Nothing,

    /// <summary>It gets the text it had.</summary>
    Restore,

    /// <summary>It was new, and goes.</summary>
    Remove,

    /// <summary>Somebody else wrote or removed it: it stays so, and the person is told.</summary>
    Keep,
}
