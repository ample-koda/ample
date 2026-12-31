using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Server;

/// <summary>What was copied on the board, as the server that made the copy saw it.</summary>
/// <param name="Folder">The folder of its project.</param>
/// <param name="Project">The id of its project.</param>
/// <param name="Text">The hash of the text that went to the clipboard.</param>
/// <param name="Song">The song as it was then.</param>
/// <param name="Blocks">The chosen blocks.</param>
/// <param name="At">When.</param>
internal sealed record BlockCopyRecord(string Folder, string Project, string Text, string Song, IReadOnlyList<string> Blocks, DateTimeOffset At);

/// <summary>
/// The proof of a copy (plan/block-clipboard/PLAN.md). A paste in another project reads the files of the project of the copy, and what decides that may never be the text on the
/// clipboard: any program can put a text there. So the server of the copy keeps the copy itself in AMPLE's own folder, which the servers of this computer share, and the text only
/// carries the id of it. An id that is not known, is old, or stands over another text counts for nothing.
/// </summary>
internal static partial class BlockCopyRecords
{
    /// <summary>How many copies are kept.</summary>
    internal const int Most = 8;

    private const int MostSong = 1_000_000;
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>Removes a file; a seam for a file that cannot be removed (in use by another program).</summary>
    // per flow: a test that sets it does not change what another test, running beside it, removes with
    private static readonly AsyncLocal<Action<string>?> RemoveSeam = new();

    internal static Action<string> Remove
    {
        get => RemoveSeam.Value ?? File.Delete;
        set => RemoveSeam.Value = value;
    }

    internal static string FolderOf(string home) => Path.Combine(home, "block-copies");

    /// <summary>
    /// The upkeep: a record holds a whole song, so none stays longer than it can be pasted (one day), nor more than <see cref="Most"/>; a half-written file that
    /// is older than that goes too.
    /// Only files with the name of a record or of its temporary file are touched, and nothing when the folder is a link. Run at the
    /// start of a server, at every copy and when an old record is asked for. Never an error: what cannot be removed now
    /// goes at a later upkeep. A file is judged by its own time, so one that another AMPLE wrote a moment ago stays.
    /// </summary>
    internal static void Tidy(string home, DateTimeOffset now)
    {
        try
        {
            DirectoryInfo place = new(FolderOf(home));
            if (!place.Exists || IsLink(place)) return;   // a link leads to somebody else's folder: nothing there is ours to remove
            DateTime oldest = (now - Kept).UtcDateTime;
            List<FileInfo> records = [];
            foreach (FileInfo file in place.GetFiles())
            {
                // only what this class writes: a record, or the temporary file of one. Any other file in the folder is not ours
                Match own = Own().Match(file.Name);
                if (!own.Success || IsLink(file)) continue;
                if (file.LastWriteTimeUtc <= oldest) TryRemove(file.FullName);
                else if (!own.Groups[1].Success) records.Add(file);
            }

            foreach (FileInfo old in records.OrderByDescending(f => f.LastWriteTimeUtc).Skip(Most)) TryRemove(old.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // the folder cannot be read now
        }
    }

    private static bool IsLink(FileSystemInfo entry) => entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static void TryRemove(string file)
    {
        try
        {
            Remove(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // in use or not ours: a later upkeep takes it
        }
    }

    /// <summary>Keeps a copy and gives the line that stands for it, to put above the text; empty for a song too large to keep.</summary>
    internal static string Keep(string home, string folder, string project, string text, string song, IReadOnlyList<string> blocks, DateTimeOffset now)
    {
        if (song.Length > MostSong) return string.Empty;
        string id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), place = FolderOf(home);
        string? temp = null;
        try
        {
            // it holds a song: the folder is its owner's alone, also one that was there already, and so is the file before anything is written into it
            const UnixFileMode Alone = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(place);
            else Directory.CreateDirectory(place, Alone);
            if (IsLink(new DirectoryInfo(place))) return string.Empty;   // not our folder: no song goes through a link, and its mode is not ours to set
            if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(place) != Alone) File.SetUnixFileMode(place, Alone);

            string file = Path.Combine(place, id + ".json");
            using (FileStream stream = AtomicFile.CreateTemp(file, out temp))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                JsonSerializer.Serialize(stream, new BlockCopyRecord(Path.GetFullPath(folder), project, Hash(text), song, blocks, now));
            }

            File.SetLastWriteTimeUtc(temp, now.UtcDateTime);   // the time of the copy, by the clock that decides how long it is good
            AtomicFile.MoveOrDelete(temp, file, overwrite: true);
            temp = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (temp is not null) TryRemove(temp);   // no half song stays behind
            return string.Empty;   // the copy still pastes as text
        }

        Tidy(home, now);   // after the copy is kept, and never its error
        return $"# ample-copy {id}\n";
    }

    /// <summary>Takes the line of a copy off a text.</summary>
    /// <returns>The id, or null when the text has no such line, and the text without it.</returns>
    internal static (string? Id, string Text) Split(string text) =>
        Line().Match(text) is { Success: true } m ? (m.Groups[1].Value, text[m.Length..]) : (null, text);

    /// <summary>The copy that an id stands for over this text, or null.</summary>
    internal static BlockCopyRecord? Find(string home, string id, string text, DateTimeOffset now)
    {
        if (!Id().IsMatch(id)) return null;
        try
        {
            if (IsLink(new DirectoryInfo(FolderOf(home)))) return null;
            string file = Path.Combine(FolderOf(home), id + ".json");
            BlockCopyRecord? record;
            using (FileStream stream = File.OpenRead(file)) record = JsonSerializer.Deserialize<BlockCopyRecord>(stream);
            if (record is not null && now - record.At >= Kept)
            {
                TryRemove(file);   // too old to paste: its song is not kept any longer
                return null;
            }

            return record is not null && record.Text == Hash(text) ? record : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SongLineEnds.Plain(text).TrimEnd())));

    [GeneratedRegex(@"\A# ample-copy ([0-9a-f]{32})\r?\n", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Line();

    // a record, or (group 1) the temporary file that AtomicFile makes for one
    [GeneratedRegex(@"\A[0-9a-f]{32}\.json(\.[0-9a-f]{8,12}\.ample-tmp)?\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Own();

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Id();
}
