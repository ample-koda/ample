using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server;

/// <summary>
/// The files of a paste from another project, until the song takes the pasted text. A paste only answers with the text; the files are written by the edit that brings exactly
/// that text into the document the paste was made for, so a paste that is never taken (the song changed meanwhile, an error, a closed tab) leaves nothing behind.
/// The paste has an id, which its answer carries and the edit gives back: an edit that names a paste which no longer waits, or which was made for another document, another
/// version or another text, is refused, and so is an edit that brings the text of a waiting paste without its id. A text never comes into a song without its files in silence.
/// </summary>
internal sealed class PendingPasteFiles
{
    private const int Most = 8;
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly List<Waiting> waiting = [];

    /// <summary>Keeps the files of a paste until its text is taken.</summary>
    /// <param name="made">What the paste was made for: the document, the version it was worked out on (both null when the caller did not say) and the text it gives.</param>
    /// <param name="copies">The files that come along.</param>
    /// <param name="uses">The files of the project that the text uses as they are.</param>
    /// <param name="now">The time.</param>
    /// <returns>The id of the paste, for its answer.</returns>
    internal string Hold(PasteMadeFor made, IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses, DateTimeOffset now)
    {
        string id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        lock (gate)
        {
            waiting.RemoveAll(w => now - w.At > Kept);
            if (waiting.Count >= Most) waiting.RemoveAt(0);
            waiting.Add(new(id, made.Document, made.Version, Key(made.Text), copies, uses, now));
        }

        return id;
    }

    /// <summary>A document is about to take this text: when it is the text of a paste, its files are written now, all of them or none.</summary>
    /// <param name="paste">The id of the paste the edit names, or null for an edit that is no paste.</param>
    /// <param name="made">The document that takes the text, the version it has and the text.</param>
    /// <param name="root">The project.</param>
    /// <param name="now">The time.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>What was done, for <see cref="PutBack"/> when the text does not come into the document after all; null for an edit that is no paste.</returns>
    /// <exception cref="AmpleException">The paste does not wait (any more), it was made for something else, or its files cannot be written. The edit is refused; after
    /// a file that could not be written a second try finds the paste still waiting.</exception>
    internal TakenPaste? Write(string? paste, PasteMadeFor made, string root, DateTimeOffset now, CancellationToken token)
    {
        string key = Key(made.Text);
        lock (gate)
        {
            waiting.RemoveAll(w => now - w.At > Kept);
            if (paste is null)
            {
                if (waiting.Exists(w => w.Text == key)) throw Refused("this text is a paste that brings files along, and it came without the id of that paste. Paste again.");
                return null;
            }

            int at = waiting.FindIndex(w => w.Id == paste);
            if (at < 0) throw Refused("the paste no longer waits here (it waited too long, or many pastes came after it), so its files are not known. Paste again.");
            Waiting w = waiting[at];
            if (w.Text != key) throw Refused("the text is not the text that the paste gave. Paste again.");
            if (w.Document is not null && !string.Equals(w.Document, made.Document, StringComparison.Ordinal)) throw Refused("the paste was made for another document. Paste again.");
            if (w.Version is { } version && version != made.Version) throw Refused("the document changed after the paste was worked out. Paste again.");
            IReadOnlyList<string> files;
            try { files = BlockFileScan.WriteAndCheck(w.Copies, w.Uses, root, token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw Refused(ex.Message); }

            waiting.RemoveAt(at);
            return new(w, files);
        }
    }

    /// <summary>The text did not come into the document after its files were written: the files go again and the paste waits as before, so a second try works.</summary>
    /// <param name="taken">What <see cref="Write"/> gave; null does nothing.</param>
    internal void PutBack(TakenPaste? taken)
    {
        if (taken is null) return;
        lock (gate)
        {
            // under the gate, as Write: no other paste checks a file it uses while that file is taken away
            BlockFileScan.TakeBack(taken.Files);
            if (!waiting.Exists(w => w.Id == taken.Paste.Id)) waiting.Add(taken.Paste);
        }
    }

    private static AmpleException Refused(string why) => new("AMP5286", "Nothing was pasted: " + why);

    private static string Key(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SongLineEnds.Plain(text))));

    /// <summary>A paste whose files were written.</summary>
    /// <param name="Paste">The paste as it waited.</param>
    /// <param name="Files">The files that were made.</param>
    internal sealed record TakenPaste(Waiting Paste, IReadOnlyList<string> Files);

    internal sealed record Waiting(
        string Id, string? Document, int? Version, string Text, IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockFileUse> Uses, DateTimeOffset At);
}

/// <summary>What a paste was made for, or what an edit brings: a document, a version of it and a text.</summary>
/// <param name="Document">The document: "song:" or "module:" and its path. Null when a paste did not say.</param>
/// <param name="Version">The version of the document. Null when a paste did not say.</param>
/// <param name="Text">The whole new text.</param>
internal readonly record struct PasteMadeFor(string? Document, int? Version, string Text)
{
    /// <summary>The name of a document as the pastes know it.</summary>
    /// <param name="module">Whether it is a module.</param>
    /// <param name="path">Its path.</param>
    /// <returns>The name.</returns>
    internal static string Name(bool module, string path) => (module ? "module:" : "song:") + path;
}
