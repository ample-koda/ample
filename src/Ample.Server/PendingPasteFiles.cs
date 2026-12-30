using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server;

/// <summary>
/// The files of a paste from another project, until the song takes the pasted text. A paste only answers with the text; the files are written by the edit that brings exactly
/// that text into the song, so a paste that is never taken (the song changed meanwhile, an error, a closed tab) leaves nothing behind.
/// </summary>
internal sealed class PendingPasteFiles
{
    private const int Most = 8;
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly List<(string Text, IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockFileUse> Uses, DateTimeOffset At)> waiting = [];

    internal void Hold(string text, IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses, DateTimeOffset now)
    {
        string key = Key(text);
        lock (gate)
        {
            waiting.RemoveAll(w => w.Text == key || now - w.At > Kept);
            if (waiting.Count >= Most) waiting.RemoveAt(0);
            waiting.Add((key, copies, uses, now));
        }
    }

    /// <summary>The song is about to take this text: the files of its paste are written now, all of them or none.</summary>
    /// <exception cref="AmpleException">They cannot be; the edit is refused, and a second try finds the paste still waiting.</exception>
    internal void Write(string text, string root, CancellationToken token)
    {
        string key = Key(text);
        lock (gate)
        {
            int at = waiting.FindIndex(w => w.Text == key);
            if (at < 0) return;
            try { BlockFileScan.WriteAndCheck(waiting[at].Copies, waiting[at].Uses, root, token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new AmpleException("AMP5286", "Nothing was pasted: " + ex.Message); }

            waiting.RemoveAt(at);
        }
    }

    private static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SongLineEnds.Plain(text))));
}
