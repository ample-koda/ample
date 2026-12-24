using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Serendipity.Tracker;

namespace Ample.Serendipity;

/// <summary>The tracker blocks of a song: their editor, and the moves of a module between the song and a file.</summary>
public sealed partial class SongDocument
{
    /// <summary>Raised when the tracker editor of a block asks for the whole song.</summary>
    public event Action? TrackerPlayRequested;

    /// <summary>Opens the tracker of a block: a file that is text opens as its own tab, everything else in a window of the block.</summary>
    /// <param name="block">The block.</param>
    public void OpenTracker(string block)
    {
        if (TrackerNode(block) is not { } node) return;
        string file = TrackerHosts.FileOf(node);
        if (file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase))
        {
            OpenProjectFile(file);
            return;
        }

        if (file.Length == 0 && EmbeddedText.Find(editor.Text, node.Line, "source") is null)
        {
            Say($"{block} has no module yet: choose a file in Properties, or write source {{ }} in the song.");
            return;
        }

        OpenEditor("tracker\n" + block, () => new TrackerBlockWindow(this, block, () => TrackerPlayRequested?.Invoke()));
    }

    /// <summary>Opens the tracker of the block that is chosen on the board, or of the first tracker of the song.</summary>
    /// <returns>Whether the song has one.</returns>
    public bool OpenChosenTracker()
    {
        BlockNode? node = SelectedNode is { Type: "tracker" } chosen ? chosen : Parsed?.Blocks.FirstOrDefault(b => b.Type == "tracker");
        if (node is null)
        {
            Say("There is no tracker block in this song.");
            return false;
        }

        OpenTracker(node.Name);
        return true;
    }

    /// <summary>Gets the tracker windows of the blocks that are open.</summary>
    internal IEnumerable<TrackerView> OpenTrackers => editorWindows.Values.OfType<TrackerBlockWindow>().Select(w => w.View);

    /// <summary>The open tracker window of a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The tracker, or null when it is not open as a window.</returns>
    internal TrackerView? TrackerOf(string block) => editorWindows.TryGetValue("tracker\n" + block, out Window? open) ? (open as TrackerBlockWindow)?.View : null;

    /// <summary>Puts a new text in from the tracker editor, as one step of Undo.</summary>
    /// <param name="before">The text that the change was made for.</param>
    /// <param name="after">The new text.</param>
    /// <param name="done">What was done.</param>
    /// <returns>False when the song has another text by now.</returns>
    internal bool WriteTracker(string before, string after, string done)
    {
        if (closed || !string.Equals(editor.Text, before, StringComparison.Ordinal)) return false;
        ApplyEdit((_, _) => (after, null), done);
        return string.Equals(editor.Text, after, StringComparison.Ordinal);
    }

    /// <summary>Makes a text of the module that a block plays: a file with its samples next to it, or a part of the song. The module file stays as it is.</summary>
    /// <param name="block">The block.</param>
    /// <param name="inline">Whether the text goes into the song.</param>
    /// <returns>A task that ends when it is done.</returns>
    public async Task MakeTrackerEditableAsync(string block, bool inline)
    {
        TrackerSongAction? made = await MoveTrackerAsync((moves, text) => moves.Editable(text, block, inline, CancellationToken.None), inline
            ? _ => $"{block} can be edited now: its music is in the song"
            : files => $"{block} plays {files[^1].Path} now, which can be edited");
        if (inline || made is null) return;
        CloseEditor("tracker\n" + block);
        OpenProjectFile(made.Files[^1].Path);   // the text comes last, behind its samples
    }

    /// <summary>Writes the music that a block keeps in the song to a new file and lets the block play that file.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The path of the file, or null when nothing was done.</returns>
    public string? ExtractTracker(string block)
    {
        string text = editor.Text;
        TrackerSongAction made = Moves().Extract(text, block);
        return PutTracker(text, made, files => $"{block}: the music is in {files[0].Path} now and the block plays that file") ? made.Files[0].Path : null;
    }

    /// <summary>Takes the music of the file that a block plays into the song. The file stays.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A task that ends when it is done.</returns>
    public Task EmbedTrackerAsync(string block) =>
        MoveTrackerAsync((moves, text) => moves.Embed(text, block, CancellationToken.None), _ => $"{block}: the music is kept in the song now (the file is still there)");

    private TrackerMusicMoves Moves()
    {
        string root = ProjectRoot;
        return new TrackerMusicMoves(TrackerHosts.Files(root), session.Parse, session.Spec, wanted => TrackerNewFiles.Free(root, wanted));
    }

    // works a move out off this thread and puts it in when the song is still the same
    private async Task<TrackerSongAction?> MoveTrackerAsync(Func<TrackerMusicMoves, string, TrackerSongAction> move, Func<IReadOnlyList<(string Path, byte[] Bytes)>, string> done)
    {
        string text = editor.Text;
        TrackerMusicMoves moves = Moves();
        TrackerSongAction made = await Task.Run(() => move(moves, text));
        return PutTracker(text, made, done) ? made : null;
    }

    private bool PutTracker(string text, TrackerSongAction made, Func<IReadOnlyList<(string Path, byte[] Bytes)>, string> done)
    {
        string root = ProjectRoot;
        if (made.Song is not { } next || made.Problem is not null)
        {
            Say(made.Problem ?? "Nothing could be made.");
            return false;
        }

        if (TrackerNewFiles.Write(root, made.Files) is { } problem)
        {
            Say(problem);
            return false;
        }

        if (WriteTracker(text, next, string.Join(" ", made.Lost.Prepend(done(made.Files))))) return true;
        TrackerNewFiles.Forget(root, made.Files);
        Say("The song was changed meanwhile, so nothing was made. Do it again.");
        return false;
    }

    // the menu of the card
    private IEnumerable<(string Header, string Gesture, Action Run)> TrackerItems(GraphNode node)
    {
        if (TrackerNode(node.Name) is not { } block)
        {
            if (node.Type is "midi-clip" or "sequencer") yield return ("Send to a tracker pattern…", string.Empty, () => TrackerNotesRequested?.Invoke(node.Name));
            yield break;
        }

        string name = node.Name, file = TrackerHosts.FileOf(block);
        bool text = file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);
        yield return ("Open the tracker…", string.Empty, () => OpenTracker(name));
        if (file.Length > 0 && !text) yield return ("Make it editable", string.Empty, () => _ = SayWhenItFails(MakeTrackerEditableAsync(name, inline: false)));
        if (file.Length > 0) yield return ("Keep the music in the song", string.Empty, () => _ = SayWhenItFails(EmbedTrackerAsync(name)));
        else yield return ("Extract the music to a file", string.Empty, () => ExtractTracker(name));
        yield return ("Take the tempo of the module", string.Empty, () => _ = SayWhenItFails(TakeTrackerTempoAsync(name)));
        yield return ("Send its notes to another tracker…", string.Empty, () => TrackerNotesRequested?.Invoke(name));
        yield return ("Export the module…", string.Empty, () => TrackerExportRequested?.Invoke(name));
    }

    /// <summary>Raised when the notes of a clip or a sequencer are to go to a pattern of a tracker.</summary>
    public event Action<string>? TrackerNotesRequested;

    /// <summary>Raised when the module of a block is to be exported.</summary>
    public event Action<string>? TrackerExportRequested;

    /// <summary>Gives the song the tempo and the meter of the module of a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A task that ends when it is done.</returns>
    public Task TakeTrackerTempoAsync(string block) =>
        MoveTrackerAsync((moves, text) => moves.Tempo(text, block, CancellationToken.None), _ => "The song has the tempo of the module.");

    // the block as the build reads it, from the text as it is now
    private BlockNode? TrackerNode(string block) =>
        AmpleVersions.ForBuild(session.Parse(editor.Text)).Blocks.FirstOrDefault(b => b.Name == block && b.Type == "tracker");

    // work that nobody waits for still says what went wrong
    private async Task SayWhenItFails(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Say(ex.Message);
        }
    }

    // what the blocks play, for the rows of the arrangement: worked out off this thread once for every text of the song
    private readonly Dictionary<string, (long Revision, TrackerArrangement? Played)> trackerPlayed = new(StringComparer.Ordinal);

    private TrackerArrangement? TrackerPlayed(string block)
    {
        long revision = ParsedRevision;
        bool known = trackerPlayed.TryGetValue(block, out (long Revision, TrackerArrangement? Played) last);
        if (!known || last.Revision != revision)
        {
            trackerPlayed[block] = (revision, last.Played);   // asked once; the rows of before stay until the new ones are there
            // fire-and-forget-ok: SayWhenItFails shows the failure in the song's own line
            _ = SayWhenItFails(ReadTrackerPlayedAsync(block, revision));
        }

        return last.Played;
    }

    private async Task ReadTrackerPlayedAsync(string block, long revision)
    {
        string root = ProjectRoot;
        if (TrackerNode(block) is not { } node) return;
        TrackerArrangement? played = await Task.Run(() => TrackerArrangement.Of(TrackerHosts.Files(root), node, CancellationToken.None));
        // a newer text has its own question
        if (closed || !trackerPlayed.TryGetValue(block, out (long Revision, TrackerArrangement? Played) now) || now.Revision != revision) return;
        trackerPlayed[block] = (revision, played);
        playlist.TrackerRead();
    }

    /// <summary>Raised when a module that is put on the board asks what to do with it.</summary>
    public event Action<string>? TrackerImportRequested;

    private void CloseEditor(string key)
    {
        if (editorWindows.TryGetValue(key, out Window? open)) open.Close();
    }
}
