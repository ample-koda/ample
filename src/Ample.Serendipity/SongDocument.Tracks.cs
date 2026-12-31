using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The free tracks and the list of patterns of the Playlist (AMPLE Metal). A change of a clip is the same change of the text as in the lines; the track of a clip goes into the view block in
/// the same step of Undo, and so does the track of a clip that another view moved.
/// </summary>
public sealed partial class SongDocument
{
    private readonly Dictionary<(string Block, string Pattern), NoteArt?> patternArts = [];
    private TracksView? tracksView;
    private PatternsPanel? patternsPanel;
    private Grid? tracksArea;
    private IReadOnlyList<PatternItem> patternItems = [];
    private IReadOnlyList<(string Source, double At, int Track)>? trackWish;
    private bool tracksMode, patternsShown, tracksRead;

    /// <summary>The Playlist shows its tracks or its lines now, or the list of patterns came or went.</summary>
    private event Action? TracksSwitched;

    /// <summary>Gets the tracks of the Playlist (for a test and a picture), or null in a theme without them.</summary>
    internal TracksView? Tracks => tracksView;

    /// <summary>Gets a value indicating whether the Playlist shows tracks instead of lines.</summary>
    internal bool TracksShown => tracksMode;

    /// <summary>Shows the tracks of the Playlist, or its lines.</summary>
    /// <param name="on">True for the tracks.</param>
    internal void ShowTracksMode(bool on)
    {
        if (tracksView is null) return;
        patternsAsked = false;
        if (on != tracksMode) patternsShown = on;   // the list comes with the tracks; its own button changes that
        bool heard = on != tracksMode && tracksView.Muted.Count > 0;
        tracksMode = on;
        ArrangeTracks();
        if (heard) LineMarksChanged?.Invoke(false);   // a mute that is not shown is not heard either
    }

    /// <summary>The lines that the muted tracks make silent; none while the Playlist shows its lines.</summary>
    /// <returns>The lines.</returns>
    internal TrackMutes MutedByTracks()
    {
        if (!tracksMode || tracksView is not { Muted.Count: > 0 } view || Parsed is null) return TrackMutes.None;
        playlist.Derive();   // the lines are read when they are shown, and now the tracks are
        return TrackMutes.Of(playlist.Layout.Lines, view.Clips, view.Muted);
    }

    // the lines and the tracks in one place, with the list of patterns to their left
    private const double PatternsWidth = 168, NarrowPlaylist = 620;
    private bool patternsNarrow, patternsAsked;

    /// <summary>Gets whether the list of patterns is in view: in a narrow Playlist the clips have the room, until a person asks for the list.</summary>
    internal bool PatternsSeen => patternsShown && (!patternsNarrow || patternsAsked);

    // the markers of the song as the text has them now, for the menus, the keys and a flag that is dragged
    private MarkerPlace Markers() => new(
        SongMarkers.Read(editor.Text.Split('\n')),
        lastPlayBar ?? 1,
        Math.Max(1, playlist.Layout.SongBars),
        session.ReadOnly,
        (edit, done) => EditSong((t, _) => edit(t), done) is not null,
        range =>
        {
            SetLoop(range);
            LoopChanged?.Invoke(range);
        },
        bar => SeekRequested?.Invoke(bar),
        (title, name) => ArrangementDialogs.AskName(Window.GetWindow(this), title, name, "The name shows under the bar numbers."));

    private Grid WithTracks(UIElement lines)
    {
        tracksView = new TracksView(new TracksHost(this)) { MarkersOf = Markers, KodaBars = KodaBars };
        tracksView.MutesChanged += () => LineMarksChanged?.Invoke(true);
        tracksView.ClipHeard += clip => BlockPlayRequested?.Invoke(clip.Block, null);
        patternsPanel = new PatternsPanel();
        tracksArea = new Grid();
        tracksArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        tracksArea.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tracksArea.ColumnDefinitions.Add(new ColumnDefinition());
        GridSplitter grip = Grip("Resize the patterns", GridResizeDirection.Columns);
        grip.Width = GripSize;
        Grid.SetColumn(grip, 1);
        Grid.SetColumn(lines, 2);
        Grid.SetColumn(tracksView, 2);
        tracksArea.Children.Add(patternsPanel);
        tracksArea.Children.Add(grip);
        tracksArea.Children.Add(lines);
        tracksArea.Children.Add(tracksView);
        TracksSwitched += () =>
        {
            tracksArea.ColumnDefinitions[0].Width = new GridLength(PatternsSeen ? PatternsWidth : 0);
            patternsPanel.Visibility = grip.Visibility = PatternsSeen ? Visibility.Visible : Visibility.Collapsed;
            lines.Visibility = tracksMode ? Visibility.Collapsed : Visibility.Visible;
            tracksView.Visibility = tracksMode ? Visibility.Visible : Visibility.Collapsed;
        };
        tracksArea.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < NarrowPlaylist;
            if (narrow == patternsNarrow) return;
            patternsNarrow = narrow;
            patternsAsked = false;
            if (patternsShown) Dispatcher.BeginInvoke(ArrangeTracks);   // not inside the layout that found it
        };
        tracksArea.IsVisibleChanged += (_, e) => { if (e.NewValue is true && Parsed is { } doc) ShowTracks(doc); };
        patternsPanel.ItemChosen += item =>
        {
            tracksView.Drawn = item;
            ShowInRack(item);
            board.SelectBlock(item.Source);
        };
        patternsPanel.Opened += OpenPattern;
        patternsPanel.StyleRequested += StylePattern;
        patternsPanel.NewRequested += NewPatternHere;
        patternsPanel.DeleteRequested += DeletePattern;
        patternsPanel.MenuRequested += item => ThingMenu.Open(PatternMenu(item), "pattern");
        ShowTracksMode(StudioBehaviour.Of("playlist.view") == "tracks");
        return tracksArea;
    }

    private void ArrangeTracks()
    {
        TracksSwitched?.Invoke();
        if (Parsed is { } doc) ShowTracks(doc);
    }

    // the switch between the lines and the tracks, and the button of the list
    private void AddTrackSwitch(DockPanel bar)
    {
        StackPanel group = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 5, 5) };
        System.Windows.Automation.AutomationProperties.SetName(group, "View of the Playlist");
        ToggleButton Switch(string text, string tip, Func<bool> on, Action run)
        {
            ToggleButton button = new() { Content = text, ToolTip = tip, MinHeight = 24, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 0, 2, 0), Focusable = false };
            button.SetResourceReference(StyleProperty, "BarIconToggle");
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            void Paint() => button.IsChecked = on();
            button.Click += (_, _) =>
            {
                run();
                Paint();   // a click on the one that is lit keeps it lit
            };
            TracksSwitched += Paint;
            Paint();
            group.Children.Add(button);
            return button;
        }

        Switch("Lines", "A line for each sound", () => !tracksMode, () => ShowTracksMode(false));
        Switch("Tracks", "Free tracks: every clip on the track you choose", () => tracksMode, () => ShowTracksMode(true));
        Switch("Patterns", "List of patterns", () => PatternsSeen, () =>
        {
            patternsShown = !PatternsSeen;
            patternsAsked = patternsShown;
            ArrangeTracks();
        });
        ToggleButton curves = Switch("Curves", "The curves of the parameters as clips", () => curvesShown, () => ShowCurves(!curvesShown));
        void OnlyTracks() => curves.Visibility = tracksMode ? Visibility.Visible : Visibility.Collapsed;
        TracksSwitched += OnlyTracks;
        OnlyTracks();
        DockPanel.SetDock(group, Dock.Left);
        bar.Children.Add(group);
    }

    private bool curvesShown = true;

    // the curves of the parameters as clips under the others; how it looks, so not in the song
    private void ShowCurves(bool on)
    {
        curvesShown = on;
        TracksSwitched?.Invoke();
        if (Parsed is { } doc) ShowTracks(doc);
    }

    private void ShowTracks(AmpleDocument doc)
    {
        if (tracksView is null || patternsPanel is null || tracksArea is null) return;
        if (!tracksRead)
        {
            tracksRead = true;
            if (SongView.Tracks.Count + SongView.Places.Count > 0)
            {
                ShowTracksMode(true);   // a song with tracks opens on them; this comes back here
                return;
            }
        }

        if ((!tracksMode && !PatternsSeen) || !tracksArea.IsVisible) return;
        if (!playlist.IsVisible) playlist.Derive();
        patternArts.Clear();
        string text = editor.Text;
        IReadOnlyList<TrackClip> clips = TrackModel.Of(doc, playlist.Layout, SongView, n => SequenceOf(text, n));
        IReadOnlyList<TrackClip> all = curvesShown ? [.. clips, .. CurveClips.Of(doc, doc.Spec ?? session.Spec, SongView, clips)] : clips;
        patternItems = PatternList.Of(doc, playlist.Layout, clips, n => SequenceOf(text, n));
        tracksView.Show(doc.Project, all, SongView.Tracks.ToDictionary(t => int.Parse(t.Key, CultureInfo.InvariantCulture), t => t.Value), SongSections.Read(doc.Lines));
        tracksView.ShowMarkers(SongMarkers.Read(doc.Lines));
        tracksView.SetLoop(Loop);
        patternsPanel.Show(patternItems, i => i.Colour is { } own && HexColour(own) is { } colour ? colour : DrumColour(i.Block, i.Source, i.Pattern));
        tracksView.Drawn = patternsPanel.Chosen;
        if (tracksView.Muted.Count > 0) LineMarksChanged?.Invoke(false);   // a clip can have come to a muted track, or gone from it
    }

    private string? SequenceOf(string text, BlockNode node) =>
        PlaylistEditors.FileOf(node) is { Length: > 0 } file ? ReadSequenceText(file) : EmbeddedSequence.Read(text, node.Line);

    private static Color? HexColour(string text) =>
        text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;

    private IReadOnlyList<TrackClip> TracksIn(AmpleDocument doc, string text) => TrackModel.Of(
        doc, PlaylistModel.Derive(doc, doc.Spec ?? session.Spec, LoadGroups(), PlaylistViewLines.Read(doc.Lines)), ViewLines.Parse(text), n => SequenceOf(text, n));

    // the text of an edit with the tracks of its clips. A song without tracks gets them with its first change of a track; an edit that moves no clip costs nothing here
    private string WithClipTracks(AmpleDocument model, string text, string next)
    {
        if (trackWish is null && (SongView.Places.Count == 0 || !TrackModel.MovesClips(text, next))) return next;
        AmpleDocument after = session.Parse(next);
        IReadOnlyList<TrackClip> clips = TrackModel.Keep(TracksIn(model, text), TracksIn(after, next), trackWish ?? []);
        HashSet<string> shown = [.. clips.Select(c => c.Block)];
        // a block that is on no line now (its cable is out) keeps its track, and so does a curve
        bool Known(string name) => after.Blocks.Any(b => b.Name == name || name.StartsWith(b.Name + ".", StringComparison.Ordinal));
        IEnumerable<ViewPlace> loose = ViewLines.Parse(next).Places.Where(p => !shown.Contains(p.Block) && Known(p.Block));
        SongEditResult made = ViewEdits.ClipTracks(next, [.. TrackModel.Places(clips), .. loose]);
        return made.Ok ? made.Text! : next;
    }

    private void OnTracks(IReadOnlyList<(string Source, double At, int Track)> wish, Action edit)
    {
        trackWish = wish;
        try
        {
            edit();
        }
        finally
        {
            trackWish = null;
        }
    }

    // a change of the clips of a sequencer; a clip that ends after the block makes the block longer, or it would not be heard
    private void EditSequencerClips(string block, Func<string, SongEditResult> edit, int? until, string done)
    {
        if (ModelNow().Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "sequencer" } node) return;
        SongEditResult Longer(string text, SongEditContext context)
        {
            AmpleDocument doc = context.Parse(text);
            if (until is not { } end || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Parts: [{ Auto: false } part] } || end <= part.Length) return SongEditResult.Of(text);
            (string? next, string? error) = TimelineEdits.WithPart(doc, text, block, 0, part.At, end);
            return next is null ? SongEditResult.Refuse(error ?? "The clip ends too late.") : SongEditResult.Of(next);
        }

        if (PlaylistEditors.FileOf(node) is { Length: > 0 })
        {
            if (EditSequence(block, edit, done)) EditSong(Longer, $"{block} is as long as its clips.");
            if (Parsed is { } doc) ShowTracks(doc);
            return;
        }

        EditSong(
            (text, context) =>
            {
                if (EmbeddedSequence.Read(text, context.Parse(text).Blocks.First(b => b.Name == block).Line) is not { } own) return SongEditResult.Refuse($"{block} has no sequence yet.");
                SongEditResult made = edit(own);
                if (!made.Ok) return made;
                SongEditResult written = EmbeddedSequence.Write(text, context.Parse, block, made.Text!);
                return written.Ok ? Longer(written.Text!, context) : written;
            },
            done);
    }

    // the pattern line of a drums block is a pattern too, although its row has the name of the block
    private void ShowInRack(PatternItem item)
    {
        bool drums = Parsed?.Blocks.FirstOrDefault(b => b.Name == item.Block)?.Type == "drums";
        if ((item.Pattern ?? (drums ? DrumPatternSet.Main : null)) is { } pattern) ShowRackPattern(item.Block, pattern);
    }

    private void OpenPattern(PatternItem item)
    {
        if (item.Kind == PatternKind.Sequence) OpenSequence(item.Block, item.Pattern);
        else if (item.Notes is { } clip) OpenPlaylistEditor(clip, "notes");
        else if (Parsed?.Blocks.FirstOrDefault(b => b.Name == item.Source)?.Type == "drums")
        {
            ShowInRack(item);
            OpenPatternsView(item.Source);
        }
        else OpenBlock(item.Source);
    }

    // the name and the colour of a pattern; a pattern of a drums block has the colour of its block
    private void StylePattern(PatternItem item)
    {
        if (session.ReadOnly) return;
        Window? owner = Window.GetWindow(this);
        const string Hint = "Letters, digits, - and _.";
        if (item.Kind == PatternKind.Drums)
        {
            if (ArrangementDialogs.AskName(owner, "Name of the pattern", item.Name, Hint) is not { Length: > 0 } drums || drums == item.Name) return;
            RenameDrums(item, drums);
            return;
        }

        bool inside = item.Kind == PatternKind.Sequence;
        string? colour = inside ? item.Colour : TintNow(item.Source);
        if (NameColourWindow.Ask(owner, item.Name, item.Name, Hint, inside ? NameColourWindow.ChannelColours : NameColourWindow.BlockColours, colour) is not { Name.Length: > 0 } made) return;
        if (!inside)
        {
            NameAndTint(item.Source, made.Name, made.Colour);
            return;
        }

        if (made.Name == item.Name && made.Colour == colour) return;
        EditSequencerClips(
            item.Block,
            s =>
            {
                SongEditResult coloured = made.Colour == colour ? SongEditResult.Of(s) : SequenceEdits.SetPattern(s, item.Name, color: made.Colour ?? string.Empty);
                return coloured.Ok && made.Name != item.Name ? SequenceEdits.RenamePattern(coloured.Text!, item.Name, made.Name) : coloured;
            },
            null,
            made.Name == item.Name ? $"{item.Name} has another colour." : $"Renamed the pattern {item.Name} to {made.Name}.");
    }

    private void RenameDrums(PatternItem item, string to) => ApplyEdit(
        (doc, text) =>
        {
            if (doc.Blocks.FirstOrDefault(b => b.Name == item.Block) is not { } node) return (null, $"{item.Block} is not in the song any more.");
            string? Word(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            if (DrumPatternSet.Rename(DrumPatternSet.ParsePatterns(Word("patterns")).Patterns, DrumPatternSet.ParseSong(Word("song")).Sections, item.Name, to) is not { } next)
            {
                return (null, $"A pattern cannot be called {to}: the name is taken, or it has other signs than letters, digits, - and _.");
            }

            List<(string, string)> values = [("patterns", DrumPatternSet.FormatPatterns(next.Patterns))];
            if (next.Sections.Count > 0) values.Add(("song", DrumPatternSet.FormatSong(next.Sections)));
            return Edits.WithParameters(doc, text, item.Block, values, session.Parse, session.Spec);
        },
        $"Renamed the pattern {item.Name} to {to}.");

    private void DeleteDrumPattern(string block, string name)
    {
        if (EditSong((t, c) => WithoutDrumPattern(t, c, block, name), $"Deleted the pattern {name} of {block}.") is not null) ShowRackPattern(block, DrumPatternSet.Main);
    }

    /// <summary>Asks for the name of a new pattern of a drums block and adds it.</summary>
    /// <param name="block">The block.</param>
    /// <returns>Its name, or null.</returns>
    internal string? AskDrumPattern(string block)
    {
        string free = DrumPatternSet.UniqueName("pattern", patternItems.Where(i => i.Block == block).Select(i => i.Name));
        if (ArrangementDialogs.AskName(Window.GetWindow(this), "New pattern", free, "Letters, digits, - and _.")?.Trim() is not { Length: > 0 } name) return null;
        if (DrumPatternSet.IsName(name)) return AddDrumPattern(block, name, null);
        Say("A name has letters, digits, - and _.");
        return null;
    }

    // a new pattern where the person works: of the chosen pattern's block, else of the block in the rack
    private void NewPatternHere()
    {
        if (session.ReadOnly) return;
        BlockNode? Of(string? name) => Parsed?.Blocks.FirstOrDefault(b => b.Name == name && b.Type is "drums" or "sequencer" && b.Name == name);
        if ((Of(patternsPanel?.Chosen?.Block) ?? Of(PatternInRack()?.Block)) is not { } node)
        {
            Say("No drums block and no sequencer in this song.");
            return;
        }

        if (node.Type == "drums")
        {
            AskDrumPattern(node.Name);
            return;
        }

        string free = DrumPatternSet.UniqueName("pattern", patternItems.Where(i => i.Block == node.Name).Select(i => i.Name));
        if (ArrangementDialogs.AskName(Window.GetWindow(this), "New pattern", free, "Letters, digits, - and _.") is not { Length: > 0 } made) return;
        EditSequencerClips(node.Name, s => SequenceEdits.AddPattern(s, made, 1), null, $"Added the pattern {made} of {node.Name}.");
    }

    private MenuColourItem PatternColour(PatternItem item) => item.Kind == PatternKind.Sequence
        ? new(NameColourWindow.Read(item.Colour), !string.IsNullOrEmpty(item.Colour), to => EditSequencerClips(
            item.Block, s => SequenceEdits.SetPattern(s, item.Name, color: to ?? string.Empty), null, $"{item.Name} has another colour."))
        { IsEnabled = !session.ReadOnly }
        : ColourItem(item.Source)!;

    private void DeletePattern(PatternItem item)
    {
        if (session.ReadOnly) return;
        if (item.Kind == PatternKind.Drums) DeleteDrumPattern(item.Block, item.Pattern!);
        else if (item.Kind == PatternKind.Sequence) EditSequencerClips(item.Block, s => SequenceEdits.DeletePattern(s, item.Name), null, $"Deleted the pattern {item.Name}.");
        else Say($"{item.Name} is a block: delete it in the rack or in Blocks.");
    }

    private ContextMenu PatternMenu(PatternItem item)
    {
        ContextMenu menu = new() { PlacementTarget = patternsPanel, Placement = PlacementMode.MousePoint };
        bool free = !session.ReadOnly;
        AddTo(menu, "Open (Enter)", () => OpenPattern(item));
        AddTo(menu, $"Play {item.Source} on its own", () => BlockPlayRequested?.Invoke(item.Source, null));
        AddAudioItem(menu, item.Source, free);
        AddTo(menu, "Rename... (F2)", () => StylePattern(item), free);
        if (item.Kind != PatternKind.Drums) menu.Items.Add(PatternColour(item));
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == item.Block)?.Type == "drums")
        {
            string own = item.Pattern ?? DrumPatternSet.Main;
            AddTo(menu, "New pattern...", () => AskDrumPattern(item.Block), free);
            AddTo(menu, "Duplicate", () => AddDrumPattern(item.Block, (own == DrumPatternSet.Main ? "main" : own) + "-copy", own), free);
            if (item.Pattern is null) return menu;
            menu.Items.Add(new Separator());
            AddTo(menu, item.Clips == 0 ? "Delete" : $"Delete, with its {item.Clips} clip{(item.Clips == 1 ? string.Empty : "s")}", () => DeleteDrumPattern(item.Block, own), free);
            return menu;
        }

        if (item.Kind != PatternKind.Sequence) return menu;
        AddTo(menu, "New pattern...", () =>
        {
            string name = DrumPatternSet.UniqueName("pattern", patternItems.Where(i => i.Block == item.Block).Select(i => i.Name));
            if (ArrangementDialogs.AskName(Window.GetWindow(this), "New pattern", name, "Letters, digits, - and _.") is not { Length: > 0 } made) return;
            EditSequencerClips(item.Block, s => SequenceEdits.AddPattern(s, made, item.Bars), null, $"Added the pattern {made} of {item.Block}.");
        }, free);
        AddTo(menu, "Duplicate", () => EditSequencerClips(item.Block, s => SequenceEdits.DuplicatePattern(s, item.Name), null, $"Copied the pattern {item.Name}."), free);
        menu.Items.Add(new Separator());
        AddStyleItems(menu, item.Block, free);
        menu.Items.Add(new Separator());
        AddTo(menu, item.Clips == 0 ? "Delete" : $"Delete, with its {item.Clips} clip{(item.Clips == 1 ? string.Empty : "s")}", () =>
            EditSequencerClips(item.Block, s => SequenceEdits.DeletePattern(s, item.Name), null, $"Deleted the pattern {item.Name}."), free);
        return menu;
    }

    /// <summary>The two ways to change the style of a sequencer, for a menu.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="block">The sequencer.</param>
    /// <param name="free">Whether the song can be changed.</param>
    private void AddStyleItems(ItemsControl menu, string block, bool free)
    {
        AddTo(menu, "Give each channel its own line", () => ChangeStyle((t, c) => SequenceSplit.Split(t, c, block), $"Split {block}."), free);
        AddTo(menu, "Join the sequencers of this mixer", () => ChangeStyle((t, c) => SequenceSplit.Gather(t, c, block), $"Joined sequencers in {block}."), free);
    }

    private void ChangeStyle(Func<string, SongEditContext, SongEditResult> edit, string done)
    {
        if (EditSong(edit, done)?.Summary is { } said) Say(said);
    }

    private static void AddTo(ItemsControl to, string header, Action run, bool enabled = true)
    {
        MenuItem item = new() { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => run();
        to.Items.Add(item);
    }

    /// <summary>Chooses a block and shows its row in the rack.</summary>
    /// <param name="block">The block.</param>
    internal void ShowBlockInRack(string block)
    {
        board.SelectBlock(block);
        ShowLane(LanePart.Rack);
    }

    // two tracks change places, with their clips and their names
    private void SwapTracks(int track, int with)
    {
        if (!Renumber(t => t == track ? with : t == with ? track : t, null, $"Track {track} is track {with} now.")) return;
        if (tracksView is not { } view || view.Muted.Contains(track) == view.Muted.Contains(with)) return;
        view.ToggleMute(track);
        view.ToggleMute(with);
    }

    // an empty track comes in at a place, or an empty one goes: everything under it moves
    private void ShiftTracks(int track, int by)
    {
        AmpleDocument doc = ModelNow();
        IReadOnlyList<TrackClip> clips = TracksIn(doc, editor.Text);
        if (by < 0 && (clips.Any(c => c.Track == track) || tracksView?.Clips.Any(c => c.Track == track) == true)) return;
        if (by > 0 && (clips.Any(c => c.Track >= ViewTracks.Last) || SongView.Tracks.ContainsKey(ViewTracks.Last.ToString(CultureInfo.InvariantCulture))))
        {
            Say($"There are {ViewTracks.Last} tracks at most.");
            return;
        }

        if (Renumber(t => t >= track ? t + by : t, by < 0 ? track : null, by > 0 ? $"Added an empty track {track}." : $"Removed the empty track {track}.")) tracksView?.ShiftMutes(track, by);
    }

    // gives tracks another number: the clips and the names go along, in one step of Undo; the name of a track that goes is dropped
    private bool Renumber(Func<int, int> moved, int? gone, string done)
    {
        AmpleDocument doc = ModelNow();
        IReadOnlyList<TrackClip> clips = TracksIn(doc, editor.Text);
        HashSet<string> shown = [.. clips.Select(c => c.Block)];
        List<ViewPlace> loose = [.. SongView.Places.Where(p => !shown.Contains(p.Block)).Select(p => p with { Track = moved(p.Track) })];   // the curves, and blocks on no line
        List<IGrouping<string, TrackClip>> sequences = [.. clips.Where(c => c.Pattern is not null && moved(c.Track) != c.Track).GroupBy(c => c.Block)];
        if (sequences.FirstOrDefault(g => PlaylistEditors.FileOf(doc.Blocks.First(b => b.Name == g.Key)) is { Length: > 0 }) is { } filed)
        {
            Say($"The clips of {filed.Key} are in a file. Move the sequence into the song first.");
            return false;
        }

        Dictionary<int, string> names = [];
        foreach ((string number, string name) in SongView.Tracks)
        {
            int old = int.Parse(number, CultureInfo.InvariantCulture);
            if (old != gone) names[moved(old)] = name;
        }

        SongEditResult? made = EditSong(
            (t, context) =>
            {
                SongEditResult last = ViewEdits.ClipTracks(t, [.. TrackModel.Places(clips.Select(c => c with { Track = moved(c.Track) })), .. loose]);
                if (last.Ok) last = ViewEdits.TrackNames(last.Text!, names);
                foreach (IGrouping<string, TrackClip> block in sequences)
                {
                    if (!last.Ok) return last;
                    if (EmbeddedSequence.Read(last.Text!, context.Parse(last.Text!).Blocks.First(b => b.Name == block.Key).Line) is not { } own) continue;
                    SongEditResult inside = SongEditResult.Of(own);
                    foreach (TrackClip clip in block)
                    {
                        inside = SequenceEdits.UpdateClip(inside.Text!, clip.Index, track: moved(clip.Track));
                        if (!inside.Ok) return inside;
                    }

                    last = EmbeddedSequence.Write(last.Text!, context.Parse, block.Key, inside.Text!);
                }

                return last;
            },
            done);
        return made is not null;
    }

    // the song without the clips on the muted tracks, as if they were deleted; the song itself is not changed
    private void HearTracks(IReadOnlySet<int> muted)
    {
        string text = editor.Text;
        AmpleDocument doc = ModelNow();
        IReadOnlyList<TrackClip> clips = TracksIn(doc, text);
        PlaylistLayout layout = PlaylistModel.Derive(doc, doc.Spec ?? session.Spec, LoadGroups(), PlaylistViewLines.Read(doc.Lines));
        if (layout.MixBlock is not { } mix)
        {
            Say("This song has no mixer, so its clips cannot be heard together.");
            return;
        }

        if (clips.All(c => muted.Contains(c.Track)))
        {
            Say("Every track with a clip is muted.");
            return;
        }

        (string? preview, string? error) = TrackPreview.Without(text, new SongEditContext(session.Spec, session.Parse, session.NoteOptions), clips, muted, SequenceOf);
        if (preview is null)
        {
            Say(error!);
            return;
        }

        Say($"Preview without {muted.Count} track{(muted.Count == 1 ? string.Empty : "s")} (the song is not changed).");
        PreviewPlayRequested?.Invoke(mix, preview);
    }

    // a change of the patterns of a drums block, with the track of the clip it is about
    private void EditDrumClips(
        string block,
        int room,
        IReadOnlyList<(string Source, double At, int Track)> wish,
        Func<IReadOnlyList<PatternSection>, IReadOnlyList<PatternSection>> change,
        string done) =>
        OnTracks(wish, () => EditSong((t, c) => DrumClips.Edit(t, c, block, room, change), done));

    // the patterns of one block in shades of its colour, so that one is told from the next
    private Color DrumColour(string block, string source, string? pattern)
    {
        Color own = playlist.ColourOfClip(block, source);
        int index = pattern is null or DrumPatternSet.Main ? 0 : 1 + patternItems.Where(i => i.Block == block && i.Kind == PatternKind.Drums).TakeWhile(i => i.Pattern != pattern).Count();
        return index == 0 ? own : StudioMaterials.Mix(own, index % 2 == 1 ? Colors.White : Colors.Black, 0.16 + (0.1 * ((index - 1) / 2 % 3)));
    }

    private NoteArt? ArtOfPattern(TrackClip clip)
    {
        if (clip.Drum is { } drum)
        {
            if (!patternArts.TryGetValue((clip.Block, drum), out NoteArt? had))
            {
                patternArts[(clip.Block, drum)] = had = Parsed?.Blocks.FirstOrDefault(b => b.Name == clip.Block) is { } drums ? NoteArt.OfDrums(drums, Parsed!.Project, drum) : null;
            }

            return had;
        }

        if (patternArts.TryGetValue((clip.Block, clip.Pattern!), out NoteArt? kept)) return kept;
        NoteArt? made = null;
        try
        {
            if (Parsed is { } doc && doc.Blocks.FirstOrDefault(b => b.Name == clip.Block) is { } node && SequenceOf(editor.Text, node) is { } text)
            {
                SequenceFile seq = SequenceFile.Parse(text);
                if (seq.Patterns.FirstOrDefault(p => p.Name == clip.Pattern) is { } pattern)
                {
                    double beats = SongPlaces.BeatsOf(doc.Project, node);
                    HashSet<string> hits = [.. seq.Channels.Where(c => c.Type is "drum" or "loop").Select(c => c.Name)];
                    ILookup<bool, string> rows = seq.RowsOf(pattern).Where(r => r.Value.Length > 0 && RowRollWindow.Playable(r.Value)).ToLookup(r => hits.Contains(r.Key), r => r.Value);
                    made = NoteArt.Over(NoteArt.OfNotes(string.Join(' ', rows[false]), pattern.Bars, beats), NoteArt.OfSteps(rows[true], pattern.Bars, beats));
                }
            }
        }
        catch (AmpleException)
        {
            made = null;   // the clip shows its name only; the rack says what is wrong
        }

        return patternArts[(clip.Block, clip.Pattern!)] = made;
    }

    private void EditCurveClip(TrackClip clip, CurvePart curve, int? track, Func<IReadOnlyList<AutoPoint>, IReadOnlyList<AutoPoint>?> change, string done) => EditSong(
        (text, context) =>
        {
            AmpleDocument doc = context.Parse(text);
            if (PlaylistDetailRows.For(doc, clip.Block, null, null, doc.Spec ?? context.Spec).FirstOrDefault(d => d.Kind == PlaylistDetailKind.Curve && d.Parameter == curve.Parameter)
                is not { } now || AutomationModel.Format(now.Points) != curve.Curve) return SongEditResult.Refuse("The curve is another one now.");
            if (change(now.Points) is not { } points) return SongEditResult.Refuse("There is another clip of this curve in the way.");
            SongEditResult made = points == now.Points ? SongEditResult.Of(text)
                : CurveEdits.Set(text, context, clip.Block, curve.Parameter, [.. points.Select(p => new CurvePoint(p.Bar, p.Value, p.Shape))]);
            return made.Ok && track is { } to ? ViewEdits.ClipTrack(made.Text!, to, CurveClips.Key(clip.Block, curve.Parameter), null) : made;
        },
        done);

    private sealed class TracksHost(SongDocument song) : ITracksHost
    {
        public bool Locked => song.session.ReadOnly;

        public PlaylistTool Tool => song.playlist.Tool;

        public double Step => song.playlist.DragStep;

        public void Take(PlaylistTool tool) => song.playlist.Tool = tool;

        // a change of the points of a curve, with the track of the curve, in one step of Undo
        private void EditCurve(TrackClip clip, CurvePart curve, int? track, Func<IReadOnlyList<AutoPoint>, IReadOnlyList<AutoPoint>?> change, string done) =>
            song.EditCurveClip(clip, curve, track, change, done);

        public bool MoveMany(IReadOnlyList<ClipGoes> clips, bool copy) => song.MoveClips(clips, copy);

        public Color ColourOf(TrackClip clip) => clip.Colour is { } own && HexColour(own) is { } colour ? colour : song.DrumColour(clip.Block, clip.Source, clip.Drum);

        public NoteArt? NotesOf(TrackClip clip) => clip.Pattern is null && clip.Drum is null ? song.NoteArtOf(clip.Block) : song.ArtOfPattern(clip);

        public long Revision => song.Revision;

        public void Move(TrackClip clip, double at, double span, int track)
        {
            bool still = TrackModel.Same(at, clip.At) && TrackModel.Same(span, clip.Span);
            string done = still ? $"{clip.Name} lies on track {track}." : $"{clip.Name} plays from bar {at:0.###}.";
            if (clip.Curve is { } curve)
            {
                double size = TrackModel.Same(span, clip.Span) ? 1 : span / clip.Span;
                EditCurve(clip, curve, track == clip.Track ? null : track, now => still ? now : CurveClips.Moved(now, curve.First, curve.Last, at - clip.At, size), done);
                return;
            }

            if (clip.Pattern is not null)
            {
                int first = (int)at - clip.Origin + 1, bars = (int)span;
                song.OnTracks([], () => song.EditSequencerClips(
                    clip.Block, s => SequenceEdits.UpdateClip(s, clip.Index, first, track, bars), still ? null : first + bars - 1, done));
                return;
            }

            if (clip.Drum is { } drum && !still)
            {
                song.EditDrumClips(clip.Block, clip.Room, [(clip.Source, at, track)],
                    now => DrumClips.Paint(DrumClips.Clear(now, clip.Index), drum, (int)at - clip.Origin + 1, (int)span), done);
                return;
            }

            song.OnTracks([(clip.Source, at, track)], () =>
            {
                if (still) song.EditSong((t, _) => SongEditResult.Of(t), done);
                else song.playlist.ChangeClip(clip.Block, clip.Index, at, span, TrackModel.Same(span, clip.Span) ? 0 : at - clip.At);
            });
        }

        public void Copy(TrackClip clip, double at, int track)
        {
            if (clip.Curve is { } curve)
            {
                EditCurve(clip, curve, null, now => CurveClips.Copied(now, curve.First, curve.Last, at - curve.Shift), $"{clip.Name} moves again at bar {at}.");
                return;
            }

            if (clip.Pattern is { } pattern)
            {
                int first = (int)at - clip.Origin + 1, bars = (int)clip.Span;
                song.OnTracks([], () => song.EditSequencerClips(
                    clip.Block, s => SequenceEdits.AddClip(s, pattern, first, track, bars), first + bars - 1, $"{pattern} plays again at bar {at}."));
                return;
            }

            if (clip.Drum is { } drum)
            {
                song.EditDrumClips(clip.Block, clip.Room, [(clip.Source, at, track)],
                    now => DrumClips.Paint(now, drum, (int)at - clip.Origin + 1, (int)clip.Span), $"{clip.Name} plays again at bar {at}.");
                return;
            }

            song.OnTracks([(clip.Source, at, track)], () => song.playlist.RepeatClip(clip.Block, clip.Index, at, clip.Span));
        }

        public void Place(PatternItem item, IReadOnlyList<int> places, int length, int track)
        {
            IReadOnlyList<(string, double, int)> wish = [.. places.Select(at => (item.Source, (double)at, track))];
            if (item.Kind == PatternKind.Drums || item.Split)
            {
                if (item.Room == 0 || places[0] < item.Origin)
                {
                    Say(item.Room == 0 ? $"{item.Block} is placed more than once, so its patterns are put in order in the Patterns view." : $"{item.Block} begins at bar {item.Origin}.");
                    return;
                }

                song.EditDrumClips(
                    item.Block,
                    item.Room,
                    wish,
                    now => places.Aggregate(now, (made, at) => DrumClips.Paint(made, item.Pattern ?? DrumPatternSet.Main, at - item.Origin + 1, length)),
                    places.Count == 1 ? $"{item.Name} plays at bar {places[0]}." : $"Made {places.Count} clips of {item.Name}.");
                return;
            }

            if (item.Kind == PatternKind.Block)
            {
                if (!item.Whole) song.OnTracks(wish, () => song.PlaceClips(item.Block, places, length));
                else if (places.Count > 1) Say($"{item.Block} plays the whole song. Draw its first clip alone.");
                else song.OnTracks(wish, () => song.EditSong((t, c) => ClipEdits.Place(t, c, item.Block, places[0], length), $"{item.Block} plays from bar {places[0]} for {length} bar(s)."));
                return;
            }

            if (song.ModelNow().Blocks.FirstOrDefault(b => b.Name == item.Block) is not { } node) return;
            int start = node.Parts.Count > 0 ? node.Parts[0].At : 1;
            if (node.Parts.Count > 1 || places[0] < start)
            {
                Say(node.Parts.Count > 1 ? $"{item.Block} is placed more than once, so its patterns are drawn in its own window." : $"{item.Block} begins at bar {start}.");
                return;
            }

            song.OnTracks([], () => song.EditSequencerClips(
                item.Block,
                s =>
                {
                    SongEditResult last = SongEditResult.Of(s);
                    foreach (int at in places)
                    {
                        last = SequenceEdits.AddClip(last.Text!, item.Name, at - start + 1, track, length);
                        if (!last.Ok) return last;
                    }

                    return last;
                },
                places[^1] - start + length,
                places.Count == 1 ? $"{item.Name} plays at bar {places[0]}." : $"Made {places.Count} clips of {item.Name}."));
        }

        public void Remove(IReadOnlyList<TrackClip> clips) => song.OnTracks([], () =>
        {
            foreach (IGrouping<string, TrackClip> group in clips.Where(c => c.Curve is not null).GroupBy(c => c.Key.Block))
            {
                TrackClip one = group.First();
                TrackClip[] gone = [.. group.OrderByDescending(c => c.Curve!.First)];   // the last one first: the numbers of the points before it stay
                EditCurve(
                    one,
                    one.Curve!,
                    null,
                    now => gone.Aggregate((IReadOnlyList<AutoPoint>?)now, (left, c) => left is null ? null : CurveClips.Without(left, c.Curve!.First, c.Curve.Last)),
                    $"Removed {gone.Length} clip{(gone.Length == 1 ? string.Empty : "s")} of {one.Name}.");
            }

            clips = [.. clips.Where(c => c.Curve is null)];
            foreach (IGrouping<string, TrackClip> block in clips.Where(c => c.Pattern is not null).GroupBy(c => c.Block))
            {
                int count = block.Count();
                string done = $"Removed {count} clip{(count == 1 ? string.Empty : "s")} of {block.Key}.";
                song.EditSequencerClips(block.Key, s => TrackPreview.WithoutClips(s, block.Select(c => c.Index)), null, done);
            }

            foreach (IGrouping<string, TrackClip> block in clips.Where(c => c.Drum is not null).GroupBy(c => c.Block))
            {
                int[] gone = [.. block.Select(c => c.Index).Distinct().OrderDescending()];
                string done = $"Removed {gone.Length} clip{(gone.Length == 1 ? string.Empty : "s")} of {block.Key}.";
                song.EditSong((t, c) => DrumClips.Edit(t, c, block.Key, block.First().Room, now => gone.Aggregate(now, DrumClips.Clear)), done);
            }

            List<(string, int)> own = [.. clips.Where(c => c.Pattern is null && c.Drum is null).Select(c => (c.Block, c.Index))];
            if (own.Count > 0) song.RemoveClips(own);
        });

        public void Cut(TrackClip clip, double at)
        {
            int bar = (int)at;   // a pattern is cut on a whole bar
            if (clip.Curve is not null)
            {
                Say("A curve cannot be cut. Open it to add points.");
                return;
            }

            if (clip.Drum is { } drum)
            {
                int left = bar - (int)clip.At;
                song.EditDrumClips(clip.Block, clip.Room, [(clip.Source, bar, clip.Track)],
                    now => [.. now.Take(clip.Index), new(drum, left), new(drum, (int)clip.Span - left), .. now.Skip(clip.Index + 1)], $"Cut {clip.Name} at bar {bar}.");
                return;
            }

            if (clip.Pattern is not { } pattern)
            {
                song.OnTracks([(clip.Source, at, clip.Track)], () => song.playlist.CutClip(clip.Block, clip.Index, at));
                return;
            }

            int first = bar - (int)clip.At, rest = (int)clip.Span - first, length = song.patternItems.FirstOrDefault(i => i.Block == clip.Block && i.Pattern == pattern)?.Bars ?? 1;
            if (first % length != 0)
            {
                Say($"{pattern} is {length} bars long and starts again in every clip: cut it after a multiple of {length} bars.");
                return;
            }

            song.OnTracks([], () => song.EditSequencerClips(
                clip.Block,
                s => SequenceEdits.UpdateClip(s, clip.Index, bars: first) is { Ok: true } made ? SequenceEdits.AddClip(made.Text!, pattern, bar - clip.Origin + 1, clip.Track, rest)
                    : SongEditResult.Refuse("The clip is not there any more."),
                null,
                $"Cut {pattern} at bar {bar}."));
        }

        public void Open(TrackClip clip)
        {
            if (clip.Curve is { } curve) song.EditAutomation(clip.Block, curve.Parameter);
            else if (ItemOf(clip) is { } item) song.OpenPattern(item);
        }

        public void Chose(TrackClip clip)
        {
            if (clip.Curve is not null)
            {
                song.board.SelectBlock(clip.Block);
                return;
            }

            song.patternsPanel?.Choose(clip.Source, clip.Listed);
            if (song.tracksView is { } view) view.Drawn = song.patternsPanel?.Chosen;
            if ((clip.Pattern ?? clip.Drum) is { } pattern) song.ShowRackPattern(clip.Block, pattern);
            song.board.SelectBlock(clip.Source);
        }

        private void CurveMenu(TrackClip clip, CurvePart curve)
        {
            ContextMenu menu = Menu();
            AddTo(menu, "Edit the curve... (Enter)", () => Open(clip), !Locked);
            AddTo(menu, "Duplicate", () => Copy(clip, (int)Math.Ceiling(clip.End - 1e-6), clip.Track), !Locked);
            menu.Items.Add(new Separator());
            AddTo(menu, "Show in the text", () => { if (song.Parsed?.Blocks.FirstOrDefault(b => b.Name == clip.Block) is { } node) song.GoToLine(node.Line, 1); });
            AddTo(menu, "Hide the curves", () => song.ShowCurves(false));
            menu.Items.Add(new Separator());
            AddTo(menu, "Delete", () => Remove([clip]), !Locked);
            ThingMenu.Open(menu, "track-clip");
        }

        public void ClipMenu(TrackClip clip)
        {
            if (song.tracksView is { Picked.Count: > 1 } view)
            {
                ManyMenu(view);
                return;
            }

            if (clip.Curve is { } curve)
            {
                CurveMenu(clip, curve);
                return;
            }

            ContextMenu menu = Menu();
            AddTo(menu, "Open (Enter)", () => Open(clip));
            if (ItemOf(clip) is { } item)
            {
                AddTo(menu, "Rename...", () => song.StylePattern(item), !Locked);
                if (item.Kind != PatternKind.Drums) menu.Items.Add(song.PatternColour(item));
            }

            AddTo(menu, song.ShowItems(clip.Block, "Playlist").Where(i => i.Header != "Rack"));
            if (clip.Whole) AddTo(menu, "Give it bars...", () => song.PlaceBlock(clip.Block), !Locked);
            else AddTo(menu, "Duplicate", () => Copy(clip, (int)Math.Ceiling(clip.End - 1e-6), clip.Track), !Locked);
            if (song.tracksView?.MenuBar is { } bar && bar > clip.At && bar < clip.End) AddTo(menu, $"Split at bar {bar}", () => Cut(clip, bar), !Locked);
            if (clip.Drum is not null)
            {
                MenuItem other = new() { Header = "Pattern", IsEnabled = !Locked };
                foreach (string name in song.patternItems.Where(i => i.Block == clip.Block).Select(i => i.Pattern ?? DrumPatternSet.Main))
                {
                    MenuItem one = new() { Header = name == DrumPatternSet.Main ? clip.Block : name, IsChecked = name == clip.Drum };
                    one.Click += (_, _) => song.EditDrumClips(clip.Block, clip.Room, [(clip.Source, clip.At, clip.Track)],
                        now => DrumPatternSet.SetSectionName(now, clip.Index, name), $"Bar {clip.At:0} of {clip.Block} plays {(name == DrumPatternSet.Main ? "its main pattern" : name)}.");
                    other.Items.Add(one);
                }

                menu.Items.Add(other);
            }

            menu.Items.Add(new Separator());
            AddTo(menu, "Play it on its own (Alt+right click)", () => song.BlockPlayRequested?.Invoke(clip.Block, null));
            song.AddAudioItem(menu, clip.Pattern is null ? clip.Source : clip.Block, !Locked);
            AddTo(menu, "Show in the rack", () => song.ShowBlockInRack(clip.Block));
            AddTo(menu, "Show in the text", () => { if (song.Parsed?.Blocks.FirstOrDefault(b => b.Name == clip.Block) is { } node) song.GoToLine(node.Line, 1); });
            if (clip.Pattern is not null)
            {
                menu.Items.Add(new Separator());
                song.AddStyleItems(menu, clip.Block, !Locked);
            }

            menu.Items.Add(new Separator());
            AddTo(menu, "Delete", () => Remove([clip]), !Locked && !clip.Whole);
            ThingMenu.Open(menu, "track-clip");
        }

        // the menu of clips that are chosen together
        private void ManyMenu(TracksView view)
        {
            ContextMenu menu = Menu();
            int count = view.Picked.Count;
            AddTo(menu, $"Duplicate {count} clips" + KeyMap.Hint("pl-duplicate"), () => view.ManyKey("pl-duplicate", Key.None), !Locked);
            AddTo(menu, "Join them where they touch", () => song.JoinClips(view.Picked), !Locked);
            if (!Locked)
            {
                menu.Items.Add(song.ClipsColour(view.Picked));
                AddTo(menu, "Each sound its own colour", () => song.ColourEach(view.Picked));
            }

            AddTo(menu, "Zoom to them" + KeyMap.Hint("pl-view-selection"), () => view.ManyKey("pl-view-selection", Key.None));
            AddTo(menu, "Deselect" + KeyMap.Hint("pl-deselect"), view.Unpick);
            menu.Items.Add(new Separator());
            AddTo(menu, $"Delete {count} clips (Del)", () => Remove(view.Picked), !Locked);
            ThingMenu.Open(menu, "track-clips");
        }

        public void Style(TrackClip clip)
        {
            if (clip.Curve is null && ItemOf(clip) is { } item) song.StylePattern(item);
        }

        public void LaneMenu(int track, int bar)
        {
            ContextMenu menu = Menu();
            if ((song.tracksView?.Drawn ?? song.patternsPanel?.Chosen) is { } item) AddTo(menu, $"Place {item.Name} at bar {bar}", () => Place(item, [bar], Math.Max(1, item.Bars), track), !Locked);
            AddTo(menu, "New pattern...", song.NewPatternHere, !Locked);
            AddTo(menu, $"Record audio at bar {bar}...", () => song.RecordRequested?.Invoke(track, bar), !Locked);
            menu.Items.Add(new Separator());
            FillTrack(menu, track);
            ThingMenu.Open(menu, "track");
        }

        public void TrackMenu(int track)
        {
            ContextMenu menu = Menu();
            FillTrack(menu, track);
            ThingMenu.Open(menu, "track");
        }

        private void FillTrack(ContextMenu menu, int track)
        {
            if (song.tracksView is not { } view) return;
            AddTo(menu, "Name...", () => Rename(track), !Locked);
            AddTo(menu, view.Muted.Contains(track) ? "Unmute" : "Mute for listening", () => view.ToggleMute(track));
            AddTo(menu, "Only this track (right-click on the light)", () => view.Solo(track));
            AddTo(menu, "Unmute all tracks", view.ClearMutes, view.Muted.Count > 0);
            menu.Items.Add(new Separator());
            AddTo(menu, "Insert an empty track", () => song.ShiftTracks(track, 1), !Locked);
            AddTo(menu, "Move up", () => song.SwapTracks(track, track - 1), !Locked && track > 1);
            AddTo(menu, "Move down", () => song.SwapTracks(track, track + 1), !Locked && track < ViewTracks.Last);
            AddTo(menu, "Remove the empty track", () => song.ShiftTracks(track, -1), !Locked && view.Clips.All(c => c.Track != track));
            AddTo(menu, "Delete the clips on this track", () => Remove([.. view.Clips.Where(c => c.Track == track && !c.Whole)]), !Locked && view.Clips.Any(c => c.Track == track && !c.Whole));
        }

        public void Rename(int track)
        {
            string now = song.SongView.Tracks.GetValueOrDefault(track.ToString(CultureInfo.InvariantCulture)) ?? string.Empty;
            if (ArrangementDialogs.AskName(Window.GetWindow(song), $"Name of track {track}", now, "Empty: the track shows its number.") is not { } name || name == now) return;
            song.EditSong((t, _) => ViewEdits.TrackName(t, track, name), name.Length == 0 ? $"Track {track} has no name now." : $"Track {track} is called {name}.");
        }

        public void SectionMenu(IReadOnlyList<SongSection> sections, LoopRange? loop, int bar) =>
            SectionMenus.Open(song.tracksView!, SectionMenus.WithMarker(SectionMenus.Items(Sections(sections, loop), bar), song.Markers(), bar));

        public void RenameSection(IReadOnlyList<SongSection> sections, int index) => SectionMenus.Rename(Sections(sections, null), index);

        private SectionPlace Sections(IReadOnlyList<SongSection> sections, LoopRange? loop) => new(
            sections,
            loop,
            Locked,
            edit => song.EditSong((t, _) => edit(t), "Changed the sections of the song."),
            Loop,
            Seek,
            (title, name) => ArrangementDialogs.AskName(Window.GetWindow(song), title, name));

        public void Seek(double bar) => song.SeekRequested?.Invoke(bar);

        public void Loop(LoopRange? range)
        {
            song.SetLoop(range);
            song.LoopChanged?.Invoke(range);
        }

        public void Hear(IReadOnlySet<int> muted) => song.HearTracks(muted);

        public void Say(string why) => song.Say(why);

        private PatternItem? ItemOf(TrackClip clip) => song.patternItems.FirstOrDefault(i => i.Source == clip.Source && i.Pattern == clip.Listed);

        private ContextMenu Menu() => new() { PlacementTarget = song.tracksView, Placement = PlacementMode.MousePoint };
    }
}
