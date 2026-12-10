using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The Playlist view of a song (plan/native-studio-gaps.md L1): every edit it asks for is the same edit of the text as the arrangement's (one change that Undo takes back), and its
/// mute and solo preview plays through the block player of the window (the build-and-play path) with a text that is never written to the song.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>
    /// Raised when the Playlist preview asks to play: the block and the text it is built from (the song's own text, or a copy with the silent lines switched off). The window
    /// plays it as a block on its own; the song text is not changed.
    /// </summary>
    public event Action<string, string>? PreviewPlayRequested;

    /// <summary>
    /// Asks the window to play the lines live with this mute and solo (line id and the block that feeds the mixer): true when it does (a fitting build exists),
    /// false to build the preview instead (L1.6, W60).
    /// </summary>
    public Func<IReadOnlyList<(string Line, string Block)>, IReadOnlySet<string>, IReadOnlySet<string>, bool>? LiveLinesRequested { get; set; }

    /// <summary>Gets the block the Playlist's Hear button stands for (the end of the mix): the window shows it as playing while the live lines play.</summary>
    public string? PlaylistMixBlock => playlist.Layout.MixBlock;

    /// <summary>Moves the playhead of the Playlist while its preview plays (the other views show the song, which does not play), or takes it away.</summary>
    /// <param name="seconds">The time of the preview, or null.</param>
    public void ShowPreviewPosition(double? seconds) => playlist.SetPlayBar(
        seconds is { } at ? PlaylistPreview.BarAt(at, Parsed?.Project?.Tempo ?? 120, Parsed?.Project?.BeatsPerBar ?? 4) : null);

    /// <summary>Gets the Playlist view (for a test and a picture).</summary>
    internal PlaylistView Playlist => playlist;

    private void WirePlaylist()
    {
        playlist.PartChanged += (block, part, at, length) =>
            ApplyEdit((doc, t) => TimelineEdits.WithPart(doc, t, block, part, at, length), $"{block} now plays from bar {at} for {length} bar(s).");
        playlist.PartRemoveRequested += (block, part) =>
            ApplyEdit((doc, t) => TimelineEdits.WithoutPart(doc, t, block, part), $"Removed clip {part + 1} of {block}.");
        playlist.TimingRequested += AskClipTiming;
        playlist.ClipSplitRequested += (block, part, bar) =>
            ApplyEdit((doc, t) => TimelineClipEdits.Split(doc, t, block, part, bar), $"Split clip {part + 1} of {block} at bar {bar}.");
        playlist.ClipCopyRequested += (block, part) =>
            ApplyEdit((doc, t) => TimelineClipEdits.CopyAfter(doc, t, block, part), $"Copied clip {part + 1} of {block} to the bars after it.");
        playlist.ClipPlayRequested += block => BlockPlayRequested?.Invoke(block, null);
        playlist.SectionsChanged += list => ApplyEdit((_, t) => SongSections.With(t, list), "Changed the sections of the song.");
        playlist.LineNameChanged += (block, name) => ApplyEdit(
            (_, t) => PlaylistViewLines.WithName(t, block, name),
            name is null ? $"The line of {block} has its own name again." : $"Renamed the line of {block} to \"{name}\".");
        playlist.SeekRequested += bar => SeekRequested?.Invoke(bar);
        playlist.LoopChanged += range =>
        {
            timeline.SetLoop(range);   // one loop for the song in every view
            roll.SetLoop(range);
            floatRoll?.SetLoop(range);
            LoopChanged?.Invoke(range);
        };
        playlist.BlockOpened += name =>
        {
            if (Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { } block) GoToLine(block.Line, 1);
            else if (Parsed?.Uses.FirstOrDefault(u => u.Instance == name) is { } use) GoToLine(use.Line, 1);
        };
        playlist.SelectionChanged += name => { if (name is not null) board.SelectBlock(name); };
        playlist.PreviewRequested += HearPlaylistPreview;
        // the chain of a line (PV05): an effect in, out, up or down, a block on or off; each is one change of the text
        playlist.ChainInsertRequested += (after, type) => ApplyEdit(
            (doc, t) => PlaylistChainEdits.Insert(t, doc.Spec ?? session.Spec, after, type), $"Put {Grammar.A(type)} after {after}.");
        playlist.ChainRemoveRequested += block => ApplyEdit(
            (doc, t) => PlaylistChainEdits.Remove(t, doc.Spec ?? session.Spec, block), $"Took {block} out of its chain.");
        playlist.ChainMoveRequested += (lineId, block, up) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            ApplyEdit((doc, t) => PlaylistChainEdits.Move(doc, t, line, block, up), up ? $"Moved {block} towards the source." : $"Moved {block} towards the bus.");
        };
        playlist.BlockSwitchRequested += SwitchBlock;
        // lines and clips (PV10): each is one change of the text; a group is view data of the Studio (kept outside the song)
        playlist.LineAddRequested += type => ApplyEdit(
            (doc, t) =>
            {
                (string? next, string? source, string? error) = PlaylistLineEdits.AddLine(t, doc.Spec ?? session.Spec, session.Parse, type, playlist.Layout.Terminals.FirstOrDefault());
                return (next, error);
            },
            $"Made a new line with {Grammar.A(type)}.");
        playlist.LineRemoveRequested += lineId =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            HashSet<string> shared = [.. playlist.Layout.Lines.SelectMany(l => l.NoteSides.SelectMany(n => n.Steps).Distinct()).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)];
            ApplyEdit((_, t) => PlaylistLineEdits.RemoveLine(t, session.Parse, line, shared), $"Removed the line {line.Name}.");
        };
        playlist.LineMoveRequested += (lineId, up) => ApplyEdit(
            (_, t) => PlaylistLineEdits.MoveLine(t, playlist.Layout.Lines, lineId, up), up ? "Moved the line up." : "Moved the line down.");
        playlist.ClipMoveToLineRequested += (block, part, toBlock) => ApplyEdit(
            (doc, t) => PlaylistLineEdits.MoveClip(doc, t, block, part, toBlock), $"Moved clip {part + 1} of {block} to {toBlock}.");
        playlist.ClipAddRequested += (block, at, length) => ApplyEdit(
            (doc, t) => PlaylistLineEdits.AddClip(doc, t, block, at, length), $"Made a clip of {block} at bar {at} for {length} bar(s).");
        playlist.LineGroupRequested += GroupLine;
        // routing (PV06): a line into another bus, and the sidechain key of a step, each one change of the text
        playlist.RerouteRequested += (lineId, bus) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            ApplyEdit((doc, t) => PlaylistRoutingEdits.Reroute(t, doc.Spec ?? session.Spec, session.Parse, line, bus), $"{line.Name} now plays into {bus}.");
        };
        playlist.SendRequested += (lineId, target) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            ApplyEdit((doc, t) => PlaylistRoutingEdits.AddSend(t, doc.Spec ?? session.Spec, session.Parse, line, target), $"{line.Name} sends to {target} too.");
        };
        playlist.ReadSequence = ReadSequenceText;
        playlist.SequenceEdited += EditKeptSequence;
        playlist.HasGameScore = () => GameStatesWindow.HasScore(session.ProjectRoot);
        playlist.StatesRequested += () => new GameStatesWindow(session.ProjectRoot, playlist.SetStateOverlay) { Owner = Window.GetWindow(playlist) }.Show();
        playlist.DetailChanged += (block, parameter, value) =>
        {
            if (value.Length == 0) RemoveParameter(block, parameter);
            else SetParameter(block, parameter, value);
        };
        playlist.SidechainRequested += SetSidechain;
        playlist.EditorRequested += OpenPlaylistEditor;
        playlist.PlaceRequested += PlaceBlock;
        board.SelectionChanged += block => playlist.SelectBlock(block);
    }

    // the blocks of a line into a group of the board, a new one, or out of every group; groups are view data (no Undo), as the board's own grouping
    private void GroupLine(string lineId, string? groupId, string? title)
    {
        if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
        SaveGroups(PlaylistLineEdits.Regroup(CurrentGroups(), line.Blocks, groupId, title));
        ShowGrouped();
        if (Parsed is { } doc) playlist.Show(doc, doc.Spec ?? session.Spec, CurrentGroups());
        StatusChanged?.Invoke(groupId is null && title is null ? $"{line.Name} is in no group now." : $"{line.Name} is in the group now (a view of the Studio: the song is not changed).");
    }

    private TabItem? playlistTab;

    /// <summary>Shows or hides the Playlist tab (the setting "Playlist tab"); a hidden tab is never shown, so its view works nothing out.</summary>
    /// <param name="shown">True to show it.</param>
    public void ShowPlaylistTab(bool shown)
    {
        if (playlistTab is null) return;
        if (!shown && views.SelectedItem == playlistTab) views.SelectedIndex = 0;   // the view that showed goes: the Blocks show instead
        playlistTab.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gets whether the Playlist tab is shown.</summary>
    public bool PlaylistTabShown => playlistTab?.Visibility == Visibility.Visible;

    // the editors of a block from the Playlist (PV11): the same ones the board opens
    private void OpenPlaylistEditor(string block, string kind)
    {
        if (kind == "module")
        {
            if (Parsed is { } song && PlaylistEditors.ModuleFile(song, block) is { } module) OpenProjectFile(module);
            return;
        }

        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        switch (kind)
        {
            case "notes":
                board.SelectBlock(block);   // the piano roll follows the chosen block
                ShowRoll();
                ViewIndex = 3;
                break;
            case "melody" when node.Parameters.FirstOrDefault(p => p.Name is "melody" or "chords") is { } line:
                OpenMelodyEditor(block, line.Name);
                break;
            case "parameters":
                ControlsWindowRequested?.Invoke(block);
                break;
            case "file" when PlaylistEditors.FileOf(node) is { } file:
                OpenProjectFile(file);
                break;
            case "embed" when PlaylistEditors.FileOf(node) is { } sequenceFile:
                EmbedSequence(block, sequenceFile);
                break;
            case "extract":
                ExtractSequence(block);
                break;
        }
    }

    /// <summary>
    /// Moves the sequence file of a sequencer block into the song (plan NT10; the web sequencer does the same text edit): one change that can be undone,
    /// the file itself is not touched. The text of the file is read through <c>ProjectPath.Resolve</c>.
    /// </summary>
    /// <param name="block">The sequencer block.</param>
    /// <param name="file">The file it reads, as the song writes it.</param>
    public void EmbedSequence(string block, string file)
    {
        string? sequence = ReadSequenceText(file);
        if (sequence is null) { StatusChanged?.Invoke($"{file} cannot be read, so it is not moved into the song."); return; }
        ApplyEdit((doc, text) => doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node && PlaylistEditors.FileOf(node) == file
            ? (EmbeddedSequence.Embed(text, node.Line, sequence), null)
            : (null, $"{block} no longer reads {file}."), $"{block}: the sequence is kept in the song now ({file} is still there)");
    }

    /// <summary>
    /// Writes the sequence kept in a sequencer block to a new file of the project and lets the block read that file (plan NT10). The file is never an existing one:
    /// a taken name gets <c>-2</c>, <c>-3</c> ...; the path is resolved inside the project (a link that leads out is refused); the song changes in one step that can be undone.
    /// </summary>
    /// <param name="block">The sequencer block.</param>
    /// <returns>The project path of the new file, or null when nothing was done.</returns>
    public string? ExtractSequence(string block)
    {
        string text = editor.Text;
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        if (model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || EmbeddedSequence.Read(text, node.Line) is not { } sequence)
        {
            StatusChanged?.Invoke($"{block} keeps no sequence in the song.");
            return null;
        }

        string? path = EmbeddedSequence.WriteNewFile(session.ProjectRoot, EmbeddedSequence.DefaultPath(block), sequence, out string? error);
        if (path is null) { StatusChanged?.Invoke("The sequence was not extracted: " + error); return null; }
        ApplyEdit((doc, current) => doc.Blocks.FirstOrDefault(b => b.Name == block) is { } n ? (EmbeddedSequence.Extract(current, n.Line, path), null) : (null, $"{block} is gone."),
            $"{block}: the sequence is in {path} now and the block reads that file");
        return path;
    }

    // the file of a sequencer for its channel rows: resolved inside the project, and not one that is too big to be a sequence
    // a change of the clips of a sequence kept in the song, as one edit (one Undo); a sequence in a file is edited in the sequencer
    private void EditKeptSequence(string block, Func<string, string?> change) =>
        ApplyEdit((doc, text) =>
        {
            if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"{block} is not in the song any more.");
            if (EmbeddedSequence.Read(text, node.Line) is not { } kept) return (null, $"{block} keeps no sequence in the song: edit its file in the sequencer.");
            return change(kept) is { } next ? (EmbeddedSequence.With(text, node.Line, next), null) : (null, $"{block}: that clip cannot be changed here.");
        }, $"{block}: the clips of the sequence");

    private string? ReadSequenceText(string relative)
    {
        (string? full, _) = PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, relative);
        if (full is null) return null;
        try
        {
            return new System.IO.FileInfo(full).Length > 2_000_000 ? null : System.IO.File.ReadAllText(full);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // a file a block names, opened in the Studio: resolved inside the project (never joined onto the folder), the private folder refused
    private void OpenProjectFile(string relative)
    {
        (string? full, string? error) = PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, relative);
        if (full is null) { StatusChanged?.Invoke(error ?? "The file cannot be opened."); return; }
        OpenRequested?.Invoke(full);
    }

    // a block that plays the whole song gets bars of its own (the exact timing dialog, starting from the whole song)
    private void PlaceBlock(string block)
    {
        int bars = Math.Max(1, playlist.Layout.SongBars);
        if (ArrangementDialogs.AskTiming(Window.GetWindow(this), block, 1, bars) is not { } chosen) return;
        ApplyEdit((doc, t) => PlaylistChainEdits.Place(doc, t, block, chosen.At, chosen.Length), $"{block} now plays from bar {chosen.At} for {chosen.Length} bar(s).");
    }

    // the mute and solo preview: what to play is worked out from the text as it is now; the song is never changed
    private void HearPlaylistPreview(IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        string text = editor.Text;
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        PlaylistLayout layout = playlist.Layout;
        List<(string Line, string Block)> live = [.. layout.Lines.Where(l => l.Terminal is not null).Select(l => (l.Id, l.Terminal!))];
        if (live.Count == layout.Lines.Count && LiveLinesRequested?.Invoke(live, muted, solo) == true) return;   // heard at once from the last build
        (PlaylistPlay? play, string? error) = PlaylistPreview.Plan(model, text, layout, muted, solo);
        if (play is null)
        {
            StatusChanged?.Invoke(error ?? "Nothing to hear.");
            return;
        }

        StatusChanged?.Invoke(play.Description);
        PreviewPlayRequested?.Invoke(play.Block, play.Text);
    }

    /// <summary>For a picture of the Playlist: "open" opens every chain, "routing" shows the gutter, "mute:N", "solo:N", "chain:N", "select:N" (joined by commas).</summary>
    /// <param name="what">What to show.</param>
    public void PlaylistForPicture(string what)
    {
        ArgumentNullException.ThrowIfNull(what);
        ViewIndex = 5;
        playlist.Derive();
        foreach (string step in what.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = step.Split(':');
            string? id = parts.Length == 2 && int.TryParse(parts[1], out int n) && n >= 1 && n <= playlist.Layout.Lines.Count ? playlist.Layout.Lines[n - 1].Id : null;
            switch (parts[0])
            {
                case "open": playlist.OpenAllChains(); break;
                case "routing": playlist.ShowRouting(true); break;
                case "mute" when id is not null: playlist.ToggleMute(id); break;
                case "solo" when id is not null: playlist.ToggleSolo(id); break;
                case "chain" when id is not null: playlist.ToggleChain(id); break;
                case "select" when id is not null && playlist.Layout.Lines.First(l => l.Id == id).Clips.FirstOrDefault() is { } clip: playlist.SelectBlock(clip.Block); break;
            }
        }
    }
}
