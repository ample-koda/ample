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

    internal static string FolderOf(string home) => Path.Combine(home, "block-copies");

    /// <summary>Keeps a copy and gives the line that stands for it, to put above the text; empty for a song too large to keep.</summary>
    internal static string Keep(string home, string folder, string project, string text, string song, IReadOnlyList<string> blocks, DateTimeOffset now)
    {
        if (song.Length > MostSong) return string.Empty;
        string id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), place = FolderOf(home);
        try
        {
            // it holds a song: the folder is its owner's alone, and so is the file before anything is written into it
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(place);
            else Directory.CreateDirectory(place, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string file = Path.Combine(place, id + ".json"), temp;
            using (FileStream stream = AtomicFile.CreateTemp(file, out temp))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                JsonSerializer.Serialize(stream, new BlockCopyRecord(Path.GetFullPath(folder), project, Hash(text), song, blocks, now));
            }

            AtomicFile.MoveOrDelete(temp, file, overwrite: true);
            foreach (FileInfo old in new DirectoryInfo(place).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Most)) old.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;   // the copy still pastes as text
        }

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
            using FileStream stream = File.OpenRead(Path.Combine(FolderOf(home), id + ".json"));
            BlockCopyRecord? record = JsonSerializer.Deserialize<BlockCopyRecord>(stream);
            return record is not null && now - record.At < Kept && record.Text == Hash(text) ? record : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SongLineEnds.Plain(text).TrimEnd())));

    [GeneratedRegex(@"\A# ample-copy ([0-9a-f]{32})\r?\n", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Line();

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Id();
}
