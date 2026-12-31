using System.Windows;
using System.Windows.Controls;
using Ample.Language;
using Ample.Serendipity.Playback;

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

    /// <summary>The M and S marks of the Playlist changed: by hand (true), or because the song was read again (false).</summary>
    public event Action<bool>? LineMarksChanged;

    /// <summary>The inputs of the buses that are silent with the marks of the Playlist; empty when every line is heard.</summary>
    /// <returns>Per bus the silent inputs, one bit each.</returns>
    public IReadOnlyDictionary<string, SilentSet> SilentInputs()
    {
        if (HeardAlone is { } alone) return SilentBeside(alone);
        IReadOnlySet<string> tracks = MutedByTracks().Lines;
        if (Parsed is not { } doc || (!playlist.PreviewOn && tracks.Count == 0)) return new Dictionary<string, SilentSet>();
        IReadOnlySet<string> muted = tracks.Count == 0 ? playlist.MutedLines : new HashSet<string>([.. playlist.MutedLines, .. tracks], StringComparer.Ordinal);
        return Playback.SilentLines.PortsOf(doc, playlist.Layout, muted, playlist.SoloedLines);
    }

    /// <summary>Changes the lines that play in the preview (Hear) to the marks as they are now.</summary>
    public void PreviewLinesAgain() => HearPlaylistPreview(playlist.MutedLines, playlist.SoloedLines);

    /// <summary>Gets what the marks say: "2 muted, 1 solo", or that every line is heard.</summary>
    public string LineMarksText
    {
        get
        {
            int mutes = playlist.MutedLines.Count, solos = playlist.SoloedLines.Count;
            string[] said = [mutes > 0 ? $"{mutes} muted" : string.Empty, solos > 0 ? $"{solos} solo" : string.Empty];
            if (tracksMode && tracksView is { Muted.Count: > 0 and var tracks })
            {
                int partly = MutedByTracks().Partly;
                string left = partly == 0 ? string.Empty
                    : $", {partly} sound{(partly == 1 ? " goes" : "s go")} on because of a clip on a track that is heard";
                return $"{tracks} track{(tracks == 1 ? string.Empty : "s")} muted{left}";
            }

            return mutes + solos == 0 ? "Every line is heard" : string.Join(", ", said.Where(s => s.Length > 0));
        }
    }

    /// <summary>
    /// Asks the window to play the lines live with this mute and solo (line id and the block that feeds the mixer): true when it does (a fitting build exists),
    /// false to build the preview instead (L1.6, W60).
    /// </summary>
    public Func<IReadOnlyList<(string Line, string Block)>, IReadOnlySet<string>, IReadOnlySet<string>, bool>? LiveLinesRequested { get; set; }

    /// <summary>Gets the block the Playlist's Hear button stands for (the end of the mix): the window shows it as playing while the live lines play.</summary>
    public string? PlaylistMixBlock => playlist.Layout.MixBlock;

    /// <summary>Moves the playhead of the Playlist while its preview plays (the other views show the song, which does not play), or takes it away.</summary>
    /// <param name="seconds">The time of the preview, or null.</param>
    public void ShowPreviewPosition(double? seconds)
    {
        double? bar = seconds is { } at ? SongPlaces.BarsAt(Parsed?.Project, at) : null;
        playlist.SetPlayBar(bar);
        tracksView?.SetPlayBar(bar);
    }

    /// <summary>Gets the Playlist view (for a test and a picture).</summary>
    internal PlaylistView Playlist => playlist;

    private void WirePlaylist()
    {
        playlist.LevelOf = mixer.LevelOfLane;
        playlist.TextRevision = () => Revision;
        playlist.SongNow = () => Model;
        playlist.Said += Say;
        playlist.PartChanged += MoveClip;
        playlist.PartRemoveRequested += RemoveClip;
        playlist.TimingRequested += AskClipTiming;
        playlist.ClipSplitRequested += (block, part, bar) =>
            ApplyEdit((doc, t) => TimelineClipEdits.Split(doc, t, block, part, bar, SplitContext(doc, t)), $"Split clip {part + 1} of {block} at bar {bar}.");
        playlist.ClipCopyRequested += (block, part) =>
        {
            if (StudioBehaviour.Of("clip.place") != "repeat" && !PlaysFile(block))
            {
                ApplyEdit((doc, t) => TimelineClipEdits.CopyAfter(doc, t, block, part), $"Copied clip {part + 1} of {block} to the bars after it.");
                return;
            }

            // a copy sounds as the clip it is a copy of; "Go on in the notes" in the menu writes a plain second part
            if (playlist.Layout.Lines.SelectMany(l => l.Clips).FirstOrDefault(c => c.Block == block && c.Index == part) is { Implicit: false } clip) Repeat(block, part, clip.At + clip.Length,
                clip.Length);
        };
        WireNewClips();
        playlist.ClipPlayRequested += block => BlockPlayRequested?.Invoke(block, null);
        playlist.SectionsEdited += edit => EditSong((t, _) => edit(t), "Changed the sections of the song.");
        playlist.LineNameChanged += (block, name) => EditSong(
            (t, _) => ViewEdits.LineName(t, block, name),
            name is null ? $"The line of {block} has its own name again." : $"Renamed the line of {block} to \"{name}\".");
        playlist.LineStyled += NameAndTintLine;
        playlist.SeekRequested += bar => SeekRequested?.Invoke(bar);
        playlist.LoopChanged += range =>
        {
            timeline.SetLoop(range);   // one loop for the song in every view
            tracksView?.SetLoop(range);
            roll.SetLoop(range);
            floatRoll?.SetLoop(range);
            FollowTempoLanes();
            LoopChanged?.Invoke(range);
        };
        playlist.BlockOpened += OpenBlock;   // its editor or its line in the source, as the person works (block.open)
        playlist.SelectionChanged += name => { if (name is not null) board.SelectBlock(name); };
        playlist.PreviewRequested += HearPlaylistPreview;
        playlist.MarksChanged += byHand => LineMarksChanged?.Invoke(byHand);
        // the chain of a line (PV05): an effect in, out, up or down, a block on or off; each is one change of the text
        playlist.ChainInsertRequested += (after, type) => EditSong(
            (t, context) => LineEdits.AddEffect(t, context, after, type), $"Put {Grammar.A(type)} after {after}.");
        playlist.ChainRemoveRequested += block => EditSong(
            (t, context) => LineEdits.RemoveEffect(t, context, block), $"Took {block} out of its chain.");
        playlist.ChainMoveRequested += (lineId, block, up) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            EditSong((t, context) => LineEdits.MoveEffect(t, context, line.Chain, block, up ? -1 : 1), up ? $"Moved {block} towards the source." : $"Moved {block} towards the bus.");
        };
        playlist.BlockSwitchRequested += SwitchBlock;
        // lines and clips (PV10): each is one change of the text; a group is view data of the Studio (kept outside the song)
        playlist.LineAddRequested += type =>
        {
            SongEditResult? made = EditSong(
                (t, context) => LineEdits.Add(t, context, type, playlist.Layout.Terminals.FirstOrDefault(), playlist.Layout.SongBars), $"Made a new line with {Grammar.A(type)}.");
            if (made?.Summary is { } note) StatusChanged?.Invoke(note);
        };
        playlist.LineCopyRequested += lineId =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is { } line) CopyBlocks(PlaylistChoices.OwnBlocks(line));
        };
        playlist.BlocksPasteRequested += StartPaste;
        playlist.LineRemoveRequested += lineId =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
            SongEditResult? made = EditSong(
                (t, context) => LineEdits.Remove(t, context, PlaylistChoices.OwnBlocks(line), PlaylistChoices.Cable(line)), $"Removed the line {line.Name}.");
            if (made?.Summary is { } kept) StatusChanged?.Invoke($"Removed the line {line.Name}. {kept}");
        };
        playlist.LineMoveRequested += (lineId, up) => ApplyEdit(
            (_, t) => PlaylistLineEdits.MoveLine(t, playlist.Layout.Lines, lineId, up), up ? "Moved the line up." : "Moved the line down.");
        playlist.ClipMoveToLineRequested += move => EditClips(
            (t, context) => ClipEdits.ToLine(t, context, move, playlist.Layout.SongBars),
            move.Bus is { } bus ? $"Moved clip {move.Part + 1} of {move.Block} to {bus}, with its own sound." : $"Moved clip {move.Part + 1} of {move.Block} to {move.To}.");
        playlist.ClipAddRequested += (block, at, length) => EditClips(
            (t, context) => ClipEdits.Add(t, context, block, at, length, playlist.Layout.SongBars), $"Made a clip of {block} at bar {at} for {length} bar(s).");
        playlist.SongText = () => editor.Text;
        playlist.ClipPasteRequested += (block, at, copied, part, cut) => EditClips(
            (t, context) => ClipEdits.Paste(t, context, block, at, copied, part, StudioBehaviour.Of("clip.place") == "repeat" || PlaysFile(block), cut),
            $"Pasted the clip of {block} at bar {at}.");
        playlist.LineGroupRequested += GroupLine;
        // routing (PV06): a line into another bus, and the sidechain key of a step, each one change of the text
        playlist.RerouteRequested += (lineId, bus) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { TakeBlock: { } from } line) return;
            EditSong((t, context) => LineEdits.Route(t, context, from, PlaylistChoices.Cable(line), bus), $"{line.Name} now plays into {bus}.");
        };
        playlist.SendRequested += (lineId, target) =>
        {
            if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { TakeBlock: { } from } line) return;
            EditSong((t, context) => LineEdits.Send(t, context, from, PlaylistChoices.Cable(line), target), $"{line.Name} sends to {target} too.");
        };
        playlist.ReadSequence = ReadSequenceText;
        playlist.ReadTracker = TrackerPlayed;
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

    /// <summary>Gives a sound another strip of its mixer; what stood there comes to the old one.</summary>
    /// <param name="mixer">The mixer.</param>
    /// <param name="from">Its input, 0 for audio1.</param>
    /// <param name="to">The input it goes to.</param>
    /// <param name="name">What the person sees it as.</param>
    internal void MoveStrip(string mixer, int from, int to, string name) =>
        EditSong((t, context) => RouteEdits.Input(t, context, mixer, from, to), $"{name} is on strip {to + 1} of {mixer}.");

    /// <summary>The routing of a block, for the menu of its strip.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The items.</returns>
    internal IReadOnlyList<System.Windows.Controls.MenuItem> RoutingOf(string block) => playlist.RoutingOf(block);

    // the blocks of a line into a group of the board, a new one, or out of every group: written into the view block of the song, one step of Undo
    private void GroupLine(string lineId, string? groupId, string? title)
    {
        if (playlist.Layout.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line) return;
        string done = groupId is null && title is null ? $"{line.Name} is in no group now." : $"{line.Name} is in the group now.";
        EditGroups(t => ViewEdits.Regroup(t, [.. line.Blocks], groupId, title), done);
        ShowGroupColours();
        if (Parsed is not { } doc) return;
        playlist.Show(doc, doc.Spec ?? session.Spec, LoadGroups());
        ShowTracks(doc);
    }

    private TabItem? playlistTab;

    /// <summary>Shows or hides the Playlist tab (the setting "Playlist tab"); a hidden tab is never shown, so its view works nothing out.</summary>
    /// <param name="shown">True to show it.</param>
    public void ShowPlaylistTab(bool shown)
    {
        playlistTabWanted = shown;
        if (playlistTab is null || HasLanes) return;   // the lanes view holds the playlist: its tab comes back with the other layout
        if (!shown && views.SelectedItem == playlistTab) views.SelectedIndex = 0;   // the view that showed goes: the Blocks show instead
        playlistTab.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gets whether the Playlist tab is shown.</summary>
    public bool PlaylistTabShown => HasLanes || playlistTab?.Visibility == Visibility.Visible;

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
            case "sequence":
                OpenSequence(block);
                break;
            case "file" when PlaylistEditors.FileOf(node) is { } file:
                OpenProjectFile(file);
                break;
            case "embed" when PlaylistEditors.FileOf(node) is { } sequenceFile:
                EmbedSequence(block, sequenceFile);
                break;
            case "tracker":
                OpenTracker(block);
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
        EditSong(
            (text, c) => c.Parse(text).Blocks.FirstOrDefault(b => b.Name == block) is { } node && PlaylistEditors.FileOf(node) == file
                ? EmbeddedSequence.Embed(text, c.Parse, block, sequence)
                : SongEditResult.Refuse($"{block} no longer reads {file}."),
            $"{block}: the sequence is kept in the song now ({file} is still there)");
    }

    /// <summary>
    /// Writes the sequence kept in a sequencer block to a new file of the project and lets the block read that file (plan NT10). The file is never an existing one:
    /// a taken name gets <c>-2</c>, <c>-3</c> ...; the path is resolved inside the project (a link that leads out is refused); the song changes in one step that can be undone.
    /// </summary>
    /// <param name="block">The sequencer block.</param>
    /// <returns>The project path of the new file, or null when nothing was done.</returns>
    public string? ExtractSequence(string block)
    {
        if (Refused("Extract the sequence")) return null;
        string text = editor.Text;
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        if (model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || EmbeddedSequence.Read(text, node.Line) is not { } sequence)
        {
            StatusChanged?.Invoke($"{block} keeps no sequence in the song.");
            return null;
        }

        string? path = SequenceExtract.WriteNewFile(session.ProjectRoot, SequenceExtract.DefaultPath(block), sequence, out string? error);
        if (path is null) { StatusChanged?.Invoke("The sequence was not extracted: " + error); return null; }
        EditSong(
            (current, c) => EmbeddedSequence.Extract(current, c.Parse, block, path),
            $"{block}: the sequence is in {path} now and the block reads that file");
        return path;
    }

    // the file of a sequencer for its channel rows: resolved inside the project, and not one that is too big to be a sequence
    // a change of the clips of a sequence kept in the song, as one edit (one Undo); a sequence in a file is edited in the sequencer
    private void EditKeptSequence(string block, Func<string, SongEditContext, SongEditResult> edit) => EditSong(edit, $"{block}: the clips of the sequence");

    private string? ReadSequenceText(string relative)
    {
        if (session.ReadOnly) return session.RevisionText(relative);   // the sequence as it was in that state
        (string? full, _) = PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, relative);
        if (full is null) return null;
        if (session.Sequences.TextOf(full) is { } newest) return newest;   // not on the disk yet, whatever song changed it
        if (OpenText?.Invoke(full) is { } open) return open;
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
        EditSong((t, context) => ClipEdits.Place(t, context, block, chosen.At, chosen.Length), $"{block} now plays from bar {chosen.At} for {chosen.Length} bar(s).");
    }

    // the mute and solo preview: what to play is worked out from the text as it is now; the song is never changed
    private void HearPlaylistPreview(IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        string text = editor.Text;
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        PlaylistLayout layout = playlist.Layout;
        List<(string Line, string Block)> live = [.. layout.Lines.Where(l => l.Terminal is not null).Select(l => (l.Id, l.Terminal!))];
        if (live.Count == layout.Lines.Count && LiveLinesRequested?.Invoke(live, muted, solo) == true) return;   // heard at once from the last build
        (PlaylistPlay? play, string? error) = PlaylistPreview.Plan(model, session.Spec, text, layout, muted, solo);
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
                case "pick" when id is null && int.TryParse(parts[^1], out int until):
                    foreach (TrackClip clip in (tracksView?.Clips ?? []).Where(c => c.Track <= until).ToList()) tracksView!.TogglePick(clip);   // the clips of the first tracks
                    break;
                case "routing": playlist.ShowRouting(true); break;
                case "mute" when id is not null: playlist.ToggleMute(id); break;
                case "solo" when id is not null: playlist.ToggleSolo(id); break;
                case "chain" when id is not null: playlist.ToggleChain(id); break;
                case "select" when id is not null && playlist.Layout.Lines.First(l => l.Id == id).Clips.FirstOrDefault() is { } clip: playlist.SelectBlock(clip.Block); break;
            }
        }
    }
}
