using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The groups of the board, as the web has them (web/app/canvas.js, graph.js): they live in the song's view block, so they go along with the song and every change is
/// a step of Undo. At the song level a group is one card (its blocks are not drawn); a double-click, Enter or the open button goes inside, the breadcrumb, Alt+Up,
/// Backspace or Esc go back. Ctrl+G groups the chosen blocks, Ctrl+Shift+G or Delete on a card ungroups (Backspace never does), F2 renames.
/// </summary>
public sealed partial class SongDocument
{
    private BlockGraph? lastShown;
    private string songTitle = string.Empty;
    private GroupStore? groupStore;
    private IReadOnlyList<ViewGroup>? legacyGroups;   // the Studio's own groups from before (read once); shown while the song has no view groups
    private (string Text, IReadOnlyList<BoardGroup> Groups)? viewGroups;   // the groups of the last text that was read
    private string? openGroup;
    private BlockGraph? shownBoard;   // what the board shows now (group cards and the links of the song behind their links)
    private bool olderGroupsAside;   // the Studio's older file of this song was moved aside (or there was none to move)

    /// <summary>Gets the groups of the board of this song (the song's view groups; the Studio's older groups while the song has none).</summary>
    public IReadOnlyList<BoardGroup> Groups => LoadGroups();

    /// <summary>Gets the group that is open on the board, or null at the song level.</summary>
    public string? OpenedGroup => openGroup;

    private static bool IsGroupPart(string name) => name.StartsWith("group:", StringComparison.Ordinal);

    // a group card at the song level, or the inputs or outputs card inside a group: never a block of the song
    private bool IsBoardCard(string name) => IsGroupPart(name) || IsCard(name);

    private bool IsCard(string name) => openGroup is null && LoadGroups().Any(g => g.Id == name);

    // the name a status line gives a block or a card
    private string Shown(string name) => LoadGroups().FirstOrDefault(g => g.Id == name)?.Shown ?? name switch
    {
        BlockGroups.InCard => "the inputs",
        BlockGroups.OutCard => "the outputs",
        _ => name,
    };

    private (string Text, ViewData Data)? songView;

    /// <summary>Gets the view block of the text in the editor, read once for a text.</summary>
    internal ViewData SongView
    {
        get
        {
            string text = editor.Text;
            if (songView is not { } kept || !string.Equals(kept.Text, text, StringComparison.Ordinal)) songView = kept = (text, ViewLines.Parse(text));
            return kept.Data;
        }
    }

    // the groups of the text in the editor: its view groups, else the Studio's older groups of this song. The older groups are read once, and only when the song
    // had no view groups then: a song that holds view groups never shows them, also after its last view group is ungrouped.
    private IReadOnlyList<BoardGroup> LoadGroups()
    {
        string text = editor.Text;
        if (viewGroups is not { } kept || !string.Equals(kept.Text, text, StringComparison.Ordinal))
        {
            kept = (text, BlockGroups.FromView(SongView));
            viewGroups = kept;
        }

        if (legacyGroups is null)
        {
            groupStore ??= new GroupStore(StoreFolder());
            legacyGroups = kept.Groups.Count > 0 ? [] : groupStore.Load(session.RelativePath(Path));
        }

        return kept.Groups.Count > 0 ? kept.Groups : [.. legacyGroups.Select(BlockGroups.FromView)];
    }

    private (IReadOnlyList<BoardGroup> Groups, IReadOnlyDictionary<string, System.Windows.Media.Color> Tints, GroupColours Colours)? coloured;
    private (Ample.Language.AmpleDocument? Of, IReadOnlyDictionary<string, System.Windows.Media.Color> Tints) tinted = (null, new Dictionary<string, System.Windows.Media.Color>());

    /// <summary>Gets the colours of the groups of the song (AMPLE Metal; none in another theme), with the tints of its blocks; the same object until one of them changes.</summary>
    internal GroupColours GroupColours
    {
        get
        {
            if (!StudioMaterials.On) return GroupColours.None;
            IReadOnlyList<BoardGroup> now = LoadGroups();
            if (Parsed is { } song && !ReferenceEquals(song, tinted.Of)) tinted = (song, BlockTints.Of(song));
            if (coloured is not { } kept || !SameGroups(kept.Groups, now) || !SameTints(kept.Tints, tinted.Tints)) coloured = kept = (now, tinted.Tints, GroupColours.For(now, tinted.Tints));
            return kept.Colours;
        }
    }

    private static bool SameTints(IReadOnlyDictionary<string, System.Windows.Media.Color> a, IReadOnlyDictionary<string, System.Windows.Media.Color> b) =>
        ReferenceEquals(a, b) || (a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out System.Windows.Media.Color other) && other == p.Value));

    private static bool SameGroups(IReadOnlyList<BoardGroup> a, IReadOnlyList<BoardGroup> b) =>
        ReferenceEquals(a, b) || (a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id && p.First.Members.SequenceEqual(p.Second.Members)));

    // every view of the song gets the colours of the groups, before it shows the song
    private void ShowGroupColours()
    {
        if (!StudioMaterials.On) return;
        board.Groups = playlist.Groups = mixer.Groups = timeline.Groups = GroupColours;
    }

    /// <summary>Gets the folder of the Studio's older groups per project folder, for a test (no entry: the folder next to the settings).</summary>
    internal static System.Collections.Concurrent.ConcurrentDictionary<string, string> StoreFoldersForTests { get; } = new(StringComparer.OrdinalIgnoreCase);

    private string StoreFolder() => StoreFoldersForTests.TryGetValue(session.ProjectRoot, out string? folder)
        ? folder
        : GroupStore.FolderFor(System.IO.Path.GetDirectoryName(StudioSettings.DefaultPath)!, session.ProjectRoot);

    // an edit of the groups in the view block of the song (ViewEdits): one change, one step of Undo. A song without view groups takes the Studio's older ones over in the same
    // change. The Studio's older file stays until the song is saved with the groups in it (Undo or closing without saving keeps the older groups); only an ungroup of the
    // last group moves it aside at once, so that the older groups do not come back.
    private void EditGroups(Func<string, SongEditResult> edit, string done)
    {
        if (EditSong((text, _) => OnGroups(text, edit), done) is { } made && ViewLines.Parse(made.Text).Groups.Count == 0) MoveOlderGroupsAside();
        ShowGrouped();
    }

    private SongEditResult OnGroups(string text, Func<string, SongEditResult> edit)
    {
        LoadGroups();   // reads the older groups when that was not done yet
        return ViewEdits.WithOlderGroups(text, legacyGroups ?? [], edit);
    }

    // the song with the Studio's older groups in its view block, for an edit that deletes or renames a block of one of them: the edit is then made on that text, so the group
    // follows it in the same step of Undo (null: there are no older groups, or the edit touches none of them)
    private string? OlderGroupsFor(AmpleDocument model, string text, string next)
    {
        LoadGroups();
        if (legacyGroups is not { Count: > 0 } older || ViewLines.Parse(text).Groups.Count > 0 || ViewLines.Parse(next).Groups.Count > 0) return null;
        HashSet<string> gone = new(model.Blocks.Select(b => b.Name), StringComparer.Ordinal);
        gone.ExceptWith(session.Parse(next).Blocks.Select(b => b.Name));
        if (!older.Any(g => g.Members.Exists(gone.Contains))) return null;
        return ViewEdits.Adopt(text, older).Text;
    }

    // after a save (also the one of a build): once the saved song holds view groups, the Studio's older file of the song is moved aside (kept as .json.migrated)
    private void GroupsSaved(string text)
    {
        if (BlockGroups.FromView(ViewLines.Parse(text)).Count > 0) MoveOlderGroupsAside();
    }

    private void MoveOlderGroupsAside()
    {
        if (olderGroupsAside) return;
        groupStore ??= new GroupStore(StoreFolder());
        if (!groupStore.MarkMigrated(session.RelativePath(Path))) return;   // the file could not be moved: the older groups stay (asked again at the next save)
        legacyGroups = [];
        olderGroupsAside = true;
    }

    // the cards that were moved, as the view block keeps them (the inputs and outputs cards keep their place in the open group)
    private IReadOnlyList<MovedCard> MovedCards(IEnumerable<(string Name, double X, double Y)> cards) => [.. cards
        .Where(c => openGroup is not null || !IsGroupPart(c.Name))
        .Select(c => c.Name switch
        {
            BlockGroups.InCard => new MovedCard(openGroup!, "in", c.X, c.Y),
            BlockGroups.OutCard => new MovedCard(openGroup!, "out", c.X, c.Y),
            _ => new MovedCard(c.Name, null, c.X, c.Y),
        })];

    // the board: the inside of the open group (with the song and the group in the breadcrumb) or the song level with a card for each group
    private void ShowGrouped()
    {
        if (lastShown is not { } shown) return;
        ShowGroupColours();
        IReadOnlyList<BoardGroup> pruned = BlockGroups.Prune(LoadGroups(), shown.Nodes.Select(n => n.Name));
        // pruned for the view only: a song that is half typed has no blocks for a moment, and its groups must not be lost (only a deletion takes a block out of its group)
        if (openGroup is not null && pruned.FirstOrDefault(g => g.Id == openGroup) is { } open)
        {
            shownBoard = BlockGroups.Shown(shown, pruned, open.Id);
            Quietly(() => board.Show(shownBoard));
            KeepChoice();
            board.SetCrumbs([songTitle, open.Shown]);
            FitIfFormatted();
            return;
        }

        openGroup = null;
        shownBoard = BlockGroups.Shown(shown, pruned, null);
        if (StudioMaterials.On) shownBoard = BoardColumns.Place(shownBoard, pruned);
        Quietly(() => board.Show(shownBoard));
        KeepChoice();
        board.SetCrumbs([songTitle]);
        FitIfFormatted();
    }

    // after Auto format the board fits the new layout into the view, once
    private void FitIfFormatted()
    {
        if (!fitAfterFormat) return;
        fitAfterFormat = false;
        Dispatcher.BeginInvoke(() => board.Fit(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Goes into a group (its blocks, an inputs card and an outputs card; the breadcrumb goes back) or back to the song level (null).</summary>
    /// <param name="id">The group, or null.</param>
    public void OpenGroup(string? id)
    {
        string? was = openGroup;
        openGroup = id;
        ShowGrouped();
        board.FitToRead();
        if (id is null && was is not null) board.SelectBlock(was);   // back at the song level the group that was open is chosen
        if (id is not null && openGroup == id) StatusChanged?.Invoke($"Inside {Shown(id)}. {(KeyMap.Now("board-group-up") is { } keys ? keys + ", " : string.Empty)}Esc or the breadcrumb goes back.");
        GroupShown?.Invoke();
    }

    // the key of the board that goes up a level: true when it did
    private bool GroupUp()
    {
        if (openGroup is null) return false;
        OpenGroup(null);
        return true;
    }

    // the group items of the menu of a block: group the selection, open or ungroup the group of a block inside it
    private IEnumerable<(string Header, string Gesture, Action Run)> GroupItems(GraphNode node)
    {
        IReadOnlyList<BoardGroup> now = LoadGroups();
        IReadOnlyList<string> chosen = board.SelectedBlocks;
        if (openGroup is null && chosen.Count >= 2 && (lastShown?.Nodes ?? []).Count(n => chosen.Contains(n.Name) && BlockGroups.Of(now, n.Name) is null) >= 2)
        {
            yield return ($"Group {chosen.Count} blocks", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-group"), () => GroupSelection(chosen));
        }

        if (openGroup is not null && BlockGroups.Of(now, node.Name) is { } g)
        {
            yield return ($"Back to {songTitle}", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-group-up"), () => OpenGroup(null));
            yield return ($"Ungroup {g.Shown}", string.Empty, () => Ungroup(g.Id));
        }
    }

    // the menu of a group card
    private IEnumerable<(string Header, string Gesture, Action Run)> GroupCardItems(GraphNode card)
    {
        if (card.Type != BlockGraph.GroupCardType || LoadGroups().FirstOrDefault(g => g.Id == card.Name) is not { } g) yield break;
        yield return ("Open", "Double-click", () => OpenGroup(g.Id));
        yield return ("Rename", "F2", () => board.RequestRename(g.Id));
        yield return (g.Expanded ? "Hide contents" : "Show contents", string.Empty, () => ExpandGroup(g.Id, !g.Expanded));
        yield return (g.PortsCollapsed ? "Show all ports" : "Collapse ports", string.Empty, () => CollapsePorts(g.Id, !g.PortsCollapsed));
        yield return ("Auto format…", string.Empty, () => ArrangeGroup(g.Id));
        yield return ("Ungroup", KeyMap.KeysOf(KeyMap.OwnKeys(), "board-ungroup"), () => Ungroup(g.Id));
    }

    /// <summary>Shows or hides the picture of the inside on the card of a group (a step of Undo, as every change of the view block).</summary>
    /// <param name="id">The group.</param>
    /// <param name="expanded">True to show it.</param>
    public void ExpandGroup(string id, bool expanded) =>
        EditGroups(t => ViewEdits.Expand(t, id, expanded), expanded ? $"Showing the contents of {Shown(id)}." : $"Hid the contents of {Shown(id)}.");

    /// <summary>Collapses the ports of a group card to one input point and one output point, or shows them all (a step of Undo, written into the view block).</summary>
    /// <param name="id">The group.</param>
    /// <param name="collapsed">True to collapse them.</param>
    public void CollapsePorts(string id, bool collapsed) =>
        EditGroups(t => ViewEdits.CollapsePorts(t, id, collapsed), collapsed ? $"Collapsed the ports of {Shown(id)}." : $"Showing every port of {Shown(id)}.");

    /// <summary>Gets what the board shows now, made from the last check at once when the board was not filled yet (for a test).</summary>
    internal BlockGraph? ShownBoard
    {
        get
        {
            if (shownBoard is null && Parsed is { } doc)
            {
                lastShown = BlockGraph.From(doc, doc.Spec ?? session.Spec);
                ShowGrouped();
            }

            return shownBoard;
        }
    }

    /// <summary>Removes a link the board shows, as Delete on a chosen link does (for a test).</summary>
    /// <param name="link">The link as the board shows it.</param>
    internal void RemoveShownLink(GraphLink link) => Disconnect(link);

    /// <summary>Makes a link as a drag between two ports does (for a test).</summary>
    /// <param name="link">The link.</param>
    internal void AddShownLink(GraphLink link) => Connect(link);

    /// <summary>Removes a group; its blocks stay where they are.</summary>
    /// <param name="id">The group.</param>
    public void Ungroup(string id)
    {
        string title = Shown(id);
        if (openGroup == id) openGroup = null;
        EditGroups(t => ViewEdits.Ungroup(t, id), $"Ungrouped {title}.");
        Quietly(() => board.SelectBlock(null));   // the group goes, the chosen block stays
    }

    // the name field of a group card: the same field as the name of a block, over its title
    private void AskGroupTitle(GraphNode card, Rect header)
    {
        if (LoadGroups().FirstOrDefault(g => g.Id == card.Name) is not { } group) return;
        TextBox box = new() { Text = group.Shown, MinWidth = Math.Max(120, header.Width - 16), Padding = new Thickness(4, 2, 4, 2), FontSize = 13 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Group title");
        TextBlock hint = new() { Text = "Enter renames, Esc cancels", FontSize = 11, Margin = new Thickness(2, 2, 2, 0), Opacity = 0.75 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        StackPanel content = new();
        content.Children.Add(box);
        content.Children.Add(hint);
        Border frame = new() { Child = content, Padding = new Thickness(4), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        System.Windows.Controls.Primitives.Popup popup = new()
        {
            Child = frame,
            PlacementTarget = board,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            HorizontalOffset = header.X + 4,
            VerticalOffset = header.Y,
            StaysOpen = false,
            AllowsTransparency = true,
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { popup.IsOpen = false; board.Focus(); e.Handled = true; return; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (box.Text.Trim() == group.Shown) { popup.IsOpen = false; board.Focus(); return; }
            string? refused = ApplyGroupTitle(group.Id, box.Text);
            if (refused is not null)
            {
                hint.Text = refused;   // the field stays open with the reason
                hint.Foreground = new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71));
                return;
            }

            popup.IsOpen = false;
            board.SelectBlock(group.Id);
            board.Focus();
        };
        popup.IsOpen = true;
        box.Focus();
        box.SelectAll();
    }

    /// <summary>Gives a group another title; null when it was renamed, else the reason.</summary>
    /// <param name="id">The group.</param>
    /// <param name="title">The title.</param>
    /// <returns>Null, or why not.</returns>
    public string? ApplyGroupTitle(string id, string title)
    {
        SongEditResult made = OnGroups(editor.Text, t => ViewEdits.RenameGroup(t, id, title));
        if (!made.Ok) return made.Error;
        EditGroups(_ => made, $"Renamed the group to {ViewLines.Parse(made.Text).Groups[id].Title}.");
        if (openGroup == id) ShowGrouped();
        return null;
    }

    /// <summary>Groups the first two blocks of the song and gives the group a title (a picture run of the groups).</summary>
    /// <param name="title">The title.</param>
    public void RenameGroupForPicture(string title)
    {
        if (LoadGroups().FirstOrDefault() is { } first) ApplyGroupTitle(first.Id, title);
    }

    /// <summary>Groups the first two blocks of the song (a picture run of the groups).</summary>
    public void GroupForPicture()
    {
        if (Parsed is not { } model || model.Blocks.Count < 2) return;
        GroupSelection([model.Blocks[0].Name, model.Blocks[1].Name]);
    }

    private void GroupSelection(IReadOnlyList<string> chosen)
    {
        if (openGroup is not null)
        {
            StatusChanged?.Invoke("Groups are made at the song level.");
            return;
        }

        HashSet<string> wanted = new(chosen, StringComparer.Ordinal);
        List<PlacedBlock> blocks = [.. (lastShown?.Nodes ?? []).Where(n => wanted.Contains(n.Name)).Select(n => new PlacedBlock(n.Name, n.X, n.Y))];
        SongEditResult made = OnGroups(editor.Text, t => ViewEdits.Group(t, blocks));
        if (!made.Ok)
        {
            StatusChanged?.Invoke(made.Error!);
            return;
        }

        string id = made.Selection!.Names[0];
        ViewGroup group = ViewLines.Parse(made.Text).Groups[id];
        string said = $"Made {group.Title} of {group.Members.Count} blocks.";
        EditGroups(_ => made, said);
        board.SelectBlock(id);   // says that the keys play on, over the line that the group is made: both are one line then
        if (ChosenBlock is { } keys) StatusChanged?.Invoke($"{said} The keys still play {keys}.");
    }

    // a group command of the board's keys (board-group, board-ungroup, board-group-up): true when it was one
    private bool RunGroupCommand(string id)
    {
        switch (id)
        {
            case "board-group":
                GroupSelection(board.SelectedBlocks);
                return true;
            case "board-ungroup":
                List<string> cards = [.. board.SelectedBlocks.Where(IsCard)];
                if (cards.Count == 0 && openGroup is not null) cards.Add(openGroup);
                if (cards.Count == 0) { StatusChanged?.Invoke("Choose a group first."); return true; }
                foreach (string card in cards) Ungroup(card);
                return true;
            case "board-group-up":
                GroupUp();
                return true;
            default:
                return false;
        }
    }

    // a key of the board on a group: Enter opens the chosen card, Backspace or Esc go back up when nothing is chosen, Delete ungroups a chosen card
    private bool GroupKey(Key key, ModifierKeys mods)
    {
        if (mods != ModifierKeys.None) return false;
        IReadOnlyList<string> chosen = board.SelectedBlocks;
        if (key == Key.Enter && chosen.Count == 1 && IsCard(chosen[0]))
        {
            OpenGroup(chosen[0]);
            return true;
        }

        if (key is Key.Back or Key.Escape && chosen.Count == 0 && board.SelectedLink is null) return GroupUp();
        // Backspace never ungroups: it is the key that goes up, and going up chooses the card of the group that was open
        if (key == Key.Back && chosen.Any(c => IsCard(c) || IsGroupPart(c))) return true;
        if (key == Key.Delete && chosen.Count > 0 && chosen.All(c => IsCard(c) || IsGroupPart(c)))
        {
            foreach (string card in chosen.Where(IsCard)) Ungroup(card);
            return true;
        }

        return false;
    }

    // a link drawn to or from a group card or the inputs and outputs cards: the lines of a group follow the links of its blocks
    private bool RefusesGroupLink(GraphLink link)
    {
        if (!IsGroupPart(link.From) && !IsGroupPart(link.To) && !IsCard(link.From) && !IsCard(link.To)) return false;
        StatusChanged?.Invoke("The lines of a group follow the links of its blocks: connect the blocks themselves.");
        return true;
    }
}

/// <summary>A measurement of the board with and without groups (AMPLE_STUDIO_SHOT_BOARDPERF); the song is not changed.</summary>
public sealed partial class SongDocument
{
    /// <summary>
    /// Measures the board in four states: every block (no groups, as the Studio drew a song before), the groups as closed cards, as cards that show their contents,
    /// and inside the biggest group.
    /// </summary>
    /// <returns>One line per state.</returns>
    public IReadOnlyList<string> MeasureBoardForPicture()
    {
        if (lastShown is not { } shown) return ["no board"];
        IReadOnlyList<BoardGroup> groups = BlockGroups.Prune(LoadGroups(), shown.Nodes.Select(n => n.Name));
        BoardGroup? biggest = groups.OrderByDescending(g => g.Members.Count).FirstOrDefault();
        List<string> lines = [$"{shown.Nodes.Count} blocks, {shown.Links.Count} links, {groups.Count} groups"];
        lines.Add("every block: " + board.MeasureForPicture(() => shown));
        lines.Add("closed cards: " + board.MeasureForPicture(() => BlockGroups.Shown(shown, [.. groups.Select(g => g with { Expanded = false })], null)));
        lines.Add("cards with contents: " + board.MeasureForPicture(() => BlockGroups.Shown(shown, [.. groups.Select(g => g with { Expanded = true })], null)));
        if (biggest is not null) lines.Add($"inside {biggest.Shown} ({biggest.Members.Count} blocks): " + board.MeasureForPicture(() => BlockGroups.Shown(shown, groups, biggest.Id)));
        ShowGrouped();
        board.Fit();
        return lines;
    }

    /// <summary>Opens a group for a picture: its id, or "biggest".</summary>
    /// <param name="id">The group.</param>
    public void OpenGroupForPicture(string id)
    {
        IReadOnlyList<BoardGroup> groups = LoadGroups();
        OpenGroup(id == "biggest" ? groups.OrderByDescending(g => g.Members.Count).FirstOrDefault()?.Id : id);
    }

    /// <summary>Shows the contents on every card for a picture (written into the song, as the menu does).</summary>
    public void ExpandAllForPicture() => EditGroups(
        text => LoadGroups().Aggregate(SongEditResult.Of(text), (made, g) => ViewEdits.Expand(made.Text!, g.Id, true)),
        "Showing the contents of every group.");
}

/// <summary>Pictures of a group card (AMPLE_STUDIO_SHOT_CARD); the song is changed only in the editor (never saved).</summary>
public sealed partial class SongDocument
{
    /// <summary>Draws the card of a group, by its title, at each zoom into its own PNG, optionally with its ports collapsed or the test text.</summary>
    /// <param name="title">The title of the group.</param>
    /// <param name="file">The first part of the PNG names.</param>
    /// <param name="zooms">The zooms.</param>
    /// <param name="collapsed">True to collapse its ports first.</param>
    /// <param name="testText">True to draw the test text in the first ports.</param>
    public void CardPictureForShot(string title, string file, IReadOnlyList<double> zooms, bool collapsed, bool testText)
    {
        if (LoadGroups().FirstOrDefault(g => g.Shown == title) is not { } g) return;
        if (collapsed) CollapsePorts(g.Id, true);
        foreach (double z in zooms) board.CardPicture(g.Id, z, FormattableString.Invariant($"{file}.{z:0.##}.png"), testText);
    }

    /// <summary>Times mouse moves over the board as it is shown now (with the hover test of links before and after the change of #2507).</summary>
    /// <param name="moves">How many moves.</param>
    /// <returns>Two lines.</returns>
    public IReadOnlyList<string> MeasureHoverForPicture(int moves)
    {
        board.MeasureHover(moves);   // a first round warms the caches of curves and texts
        List<string> lines = [];
        for (int round = 0; round < 2; round++)
        {
            (double now, double before, double curves) = board.MeasureHover(moves);
            lines.Add(FormattableString.Invariant($"{moves} moves, {shownBoard?.Links.Count ?? 0} links: now {now:0.000} ms per move ({curves:0.0} curves), before {before:0.000} ms"));
        }

        return lines;
    }

    /// <summary>Brings the card of a group, by its title, into view and chooses it (a picture of the lights).</summary>
    /// <param name="title">The title.</param>
    public void ShowCardForShot(string title)
    {
        if (LoadGroups().FirstOrDefault(g => g.Shown == title) is { } g) board.ShowBlock(g.Id);
    }
}

/// <summary>A measurement of the play lights with and without the group cards (AMPLE_STUDIO_SHOT_LIGHTSPERF); nothing plays.</summary>
public sealed partial class SongDocument
{
    private bool groupLights = true;   // false only while the measurement draws the lights as they were before group cards glowed

    /// <summary>Lights the board as at a bar and times 120 draws of the lights, without and then with the group cards lit.</summary>
    /// <param name="bar">The bar.</param>
    /// <returns>Two lines.</returns>
    public IReadOnlyList<string> MeasureLightsForPicture(double bar)
    {
        double tempo = Parsed?.Project?.Tempo ?? 120, beats = Parsed?.Project?.BeatsPerBar ?? 4;
        List<string> lines = [];
        foreach (bool cards in new[] { false, true, false, true })
        {
            groupLights = cards;
            lightsKey = string.Empty;
            SetLights(bar, SongPlaces.SecondsAt(Parsed?.Project, bar), tempo, beats);
            (double average, double longest) = lights.MeasureFrames(120);
            lines.Add(FormattableString.Invariant($"{(cards ? "with group cards" : "blocks only")}: {lights.LitBlocks.Count} lit, draw avg {average:0.000} ms, max {longest:0.000} ms"));
        }

        groupLights = true;
        return lines;
    }
}
