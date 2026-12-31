using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The channel rack of the whole song (issues 9 and 23) and the sequencer of a sequence that is kept in the song (issue 36). The rack is another way to write the same text: every
/// change goes through <see cref="EditSong"/>, so it is one step of Undo and the board and the Playlist show it at once.
/// </summary>
public sealed partial class SongDocument
{
    private const string RackKey = "song-rack";
    private readonly Dictionary<string, string> rackPatterns = new(StringComparer.Ordinal);   // the pattern of a sequencer that the rack shows

    /// <summary>
    /// Shows the channel rack of the song. A song without a rack gets one when the behaviour <c>rack.open</c> says so: kick, clap, hat and snare without steps, connected to the mixer, in one
    /// step of Undo; else the empty rack offers it.
    /// </summary>
    public void ShowRack()
    {
        if (!session.ReadOnly && StudioBehaviour.Of("rack.open") == "make" && !HasRack) MakeRack();
        OpenEditor(RackKey, () => new SongRackWindow(this));
    }

    /// <summary>Gets a value indicating whether the song has a block with steps.</summary>
    public bool HasRack => Parsed?.Blocks.Any(b => b.Type is "drums" or "sequencer") == true;

    /// <summary>Uses a sound of the Sounds panel in this song: a new channel of the rack, or a clip on the Playlist at the play line.</summary>
    /// <param name="path">The full path of the sound.</param>
    /// <param name="use">What it becomes.</param>
    internal void UseSound(string path, SoundsPanel.SoundUse use)
    {
        if (Refused("Use a sound")) return;
        if (use == SoundsPanel.SoundUse.Channel)
        {
            SongRackPanel rack = RackHost.Content as SongRackPanel ?? new SongRackPanel(this);
            rack.Draw();   // a rack that is not on the screen has no rows yet, and the rows say which block gets the channel
            rack.DropSound(path, null);
        }

        // fire-and-forget-ok: DropFileAsync says in the status line what was not possible
        else _ = DropFileAsync(path, FreeSpot(Parsed ?? session.Parse(editor.Text), "import-audio"), null, 1);
    }

    /// <summary>Makes a channel rack in the song: kick, clap, hat and snare, without steps, connected to the mixer (one step of Undo).</summary>
    /// <param name="samples">The files of its channels with their names, for a sequencer that plays them; null for the built-in kit.</param>
    /// <returns>The block, or null when it was refused.</returns>
    public string? MakeRack(IReadOnlyList<(string Name, string File)>? samples = null)
    {
        if (Refused("Add a channel rack")) return null;
        AmpleDocument now = Parsed ?? session.Parse(editor.Text);
        int bars = Math.Clamp(now.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(4).Max(), 4, 256);
        Point place = FreeSpot(now, "drums");
        SongEditResult? made = EditSong(
            (t, context) => EmbeddedSequence.NewRack(t, context,
                new RackPlan(Bars: bars, Connect: StudioBehaviour.Of("sound.connect") == "on") { Place = ((int)place.X, (int)place.Y), Samples = samples ?? [] }),
            "Added a channel rack.");
        if (made?.Selection?.Names is not [string block, ..]) return null;
        Announce(block, made.Summary ?? $"Added the channel rack {block}.");
        return block;
    }

    /// <summary>Puts a sound on a strip of the mixer (the row "Mixer track" in Properties), as one change.</summary>
    /// <param name="block">The block that makes the sound.</param>
    /// <param name="lane">The strip from 0; -1 for the first free one; null to take it out of the mixer.</param>
    internal void SetTrack(string block, int? lane)
    {
        SongEditResult? made = EditSong(
            (t, context) => RouteEdits.Track(t, context, block, lane is null, lane is >= 0 ? lane : null),
            lane is null ? $"{block} is not connected any more." : $"{block} is on another strip.");
        if (made?.Summary is { } note) Say(note);
    }

    private string? rackBlock;   // the block of the row that was used last in the rack

    /// <summary>
    /// The pattern that is open in the rack, for the Pattern button and L (the web has <c>openPattern()</c> in sequencer.js): of the chosen block, else of the one that was used last in the rack,
    /// else of the first block with patterns.
    /// </summary>
    /// <returns>The pattern, or null when the song has no drums block and no sequencer with one.</returns>
    public OpenPattern? PatternInRack()
    {
        AmpleDocument doc = ModelNow();
        BlockNode? Of(string? name) => name is null ? null : doc.Blocks.FirstOrDefault(b => b.Name == name && b.Type is "drums" or "sequencer" && !b.Flags.Contains("disabled"));
        BlockNode? node = Of(SelectedNode?.Name) ?? Of(rackBlock) ?? doc.Blocks.FirstOrDefault(b => b.Type is "drums" or "sequencer" && !b.Flags.Contains("disabled"));
        if (node is null) return null;
        if (node.Type == "sequencer")
        {
            string? text = PlaylistEditors.FileOf(node) is { Length: > 0 } file ? ReadSequenceText(file) : EmbeddedSequence.Read(editor.Text, node.Line);
            if (text is null) return null;
            try
            {
                SequenceFile seq = SequenceFile.Parse(text);
                string? chosen = editorWindows.TryGetValue("sequence\n" + node.Name, out Window? open) ? (open as KeptSequenceWindow)?.View.Pattern : rackPatterns.GetValueOrDefault(node.Name);
                SeqPattern? own = seq.Patterns.FirstOrDefault(p => p.Name == chosen) ?? seq.Patterns.FirstOrDefault();
                return own is null ? null : new OpenPattern(node.Name, own.Name, ChannelRackSong.FirstBar(node, own.Name, seq), own.Bars);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                return null;   // the rack says what is wrong with it
            }
        }

        return DrumsOpen(doc, node, RackPattern(node.Name));
    }

    // the pattern of a block that was chosen in the rack, or for drums in the Patterns view, which shows the same one
    private string? RackPattern(string block)
    {
        if (rackPatterns.GetValueOrDefault(block) is not { } chosen) return StepEditors.ChosenPattern(Path + "\n" + block) is var other && other != DrumPatternSet.Main ? other : null;
        return chosen;
    }

    private void ShowRackPattern(string block, string pattern)
    {
        rackPatterns[block] = pattern;
        StepEditors.Choose(Path + "\n" + block, pattern);
        TellPatternShown(block);
    }

    // the lanes view of the song draws the rack here (SongDocument.Lanes.cs)
    partial void MountRack(ContentControl host) => host.Content = new SongRackPanel(this);

    /// <summary>
    /// Opens the sequencer of a sequencer block: the file it reads opens as its own tab, a sequence that is kept in the song in a window that writes back into the song.
    /// </summary>
    /// <param name="block">The sequencer block.</param>
    /// <param name="pattern">The pattern to show, or null.</param>
    public void OpenSequence(string block, string? pattern = null)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "sequencer" } node) return;
        if (PlaylistEditors.FileOf(node) is { Length: > 0 } file)
        {
            OpenProjectFile(file);
            return;
        }

        if (session.ReadOnly)
        {
            Say("This is an older checkpoint: the sequencer plays and changes the song of now.");
            return;
        }

        OpenEditor("sequence\n" + block, () => new KeptSequenceWindow(this, block));
        if (pattern is not null && editorWindows.TryGetValue("sequence\n" + block, out Window? open)) (open as KeptSequenceWindow)?.View.ChoosePattern(pattern);
    }

    /// <summary>The text of the sequence a sequencer block keeps in the song as it is now, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The text.</returns>
    internal string? KeptSequence(string block)
    {
        AmpleDocument model = ModelNow();
        return model.Blocks.FirstOrDefault(b => b.Name == block) is { Type: "sequencer" } node ? EmbeddedSequence.Read(editor.Text, node.Line) : null;
    }

    /// <summary>Writes the sequence of a block back into the song, as one step of Undo. The comments and the order of the lines are those of the text that comes in.</summary>
    /// <param name="block">The block.</param>
    /// <param name="before">The text the change was made for.</param>
    /// <param name="after">The new text.</param>
    /// <param name="done">What the person did.</param>
    /// <returns>False when the song has another sequence by now, or refused it.</returns>
    internal bool WriteKeptSequence(string block, string before, string after, string done)
    {
        if (KeptSequence(block) != before)
        {
            Say($"The sequence of {block} was changed in another place: it is shown again, do your change once more.");
            return false;
        }

        return EditSong((t, context) => EmbeddedSequence.Write(t, context.Parse, block, after), $"{block}: {done}") is not null;
    }

    /// <summary>What plays a sequence that is kept in the song: the block itself, from the text as it is now.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, or null when it is not there.</returns>
    internal SequencerUser? KeptUser(string block)
    {
        AmpleDocument model = ModelNow();
        if (model.Blocks.All(b => b.Name != block)) return null;
        ProjectInfo? here = SongTime.Here(model, block);
        return new SequencerUser(Path, editor.Text, block, here?.Tempo is > 0 and { } tempo ? tempo : 120, here?.BeatsPerBar ?? 4) { Map = SongPlaces.Changes(here) ? here : null };
    }

    // the model of the last check is the model of this text when nothing was typed since
    internal AmpleDocument ModelNow() => Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);

    /// <summary>The channel rack of the song in any place: the lanes view, or a window of its own. It follows the song.</summary>
    internal sealed class SongRackPanel : DockPanel, ISongRackHost
    {
        private readonly SongDocument song;
        private readonly Button add = new() { Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border foot;
        private AmpleDocument? shownOf;
        private PlaylistLayout layout = PlaylistLayout.Empty;
        private bool waiting;
        private readonly Dictionary<string, SequenceFile?> sequences = new(StringComparer.Ordinal);   // read once for a model of the song
        private bool ahead;   // the rows show steps that the last model of the song does not have yet

        /// <summary>Initializes a new instance of the <see cref="SongRackPanel"/> class.</summary>
        /// <param name="song">The song.</param>
        public SongRackPanel(SongDocument song)
        {
            this.song = song;
            View = new SongRackView(this) { GroupOf = GroupTitle };
            SetResourceReference(BackgroundProperty, "Back");
            AutomationProperties.SetAutomationId(this, "SongRack");
            foot = new Border { Child = add, Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 1, 0, 0) };
            foot.SetResourceReference(Border.BorderBrushProperty, "Line");
            AutomationProperties.SetAutomationId(add, "SongRackAdd");
            add.Click += (_, _) => AddMenu();
            // the first heights of the lanes count whole rows above the foot, and its height is known only now
            foot.SizeChanged += (_, e) => { if (e.HeightChanged && Lanes.IsStart) song.ShowLanes(); };
            if (StudioMaterials.On)
            {
                // AMPLE Metal has the name and the button in one bar above the rows
                TextBlock name = new() { Text = "Channel rack", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                DockPanel bar = new() { Height = StudioSizes.ViewHead, Background = StudioMaterials.PanelHead(), LastChildFill = false };
                foot.Child = null;
                add.Margin = new Thickness(0, 5, 8, 5);
                add.Padding = new Thickness(10, 0, 10, 0);
                SetDock(add, Dock.Right);
                bar.Children.Add(name);
                bar.Children.Add(add);
                AddZoom(bar, "\u2194 +", "Wider bars in the rack (Ctrl and the wheel)", () => View.ZoomBars(1));
                AddZoom(bar, "\u2194 -", "Narrower bars in the rack (Ctrl and the wheel)", () => View.ZoomBars(-1));
                AddZoom(bar, "\u2195 +", "Higher rows in the rack (Ctrl+Shift and the wheel)", () => View.ZoomRows(1));
                AddZoom(bar, "\u2195 -", "Lower rows in the rack (Ctrl+Shift and the wheel)", () => View.ZoomRows(-1));
                UIElement[] zooms = [.. bar.Children.OfType<UIElement>().Skip(2)];
                bar.Children.Add(StrengthSwitch());
                Grid find = FindBox("Find a channel or an instrument", t => View.Search = t);
                find.Width = 130;
                SetDock(find, Dock.Left);
                bar.Children.Add(find);
                bar.SizeChanged += (_, e) =>
                {
                    // a narrow rack: the zoom gives way first (Ctrl and the wheel do the same), then the search field, then the name; nothing is squeezed
                    static Visibility From(SizeChangedEventArgs size, double width) => size.NewSize.Width < width ? Visibility.Collapsed : Visibility.Visible;
                    foreach (UIElement zoom in zooms) zoom.Visibility = From(e, 600);
                    find.Visibility = From(e, 440);
                    name.Visibility = From(e, 300);
                };
                SetDock(bar, Dock.Top);
                Children.Add(bar);
            }
            else
            {
                SetDock(foot, Dock.Bottom);
                Children.Add(foot);
            }

            Children.Add(new ScrollViewer { Content = View, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            View.DragEnded += () => { if (waiting) Draw(); };
            Loaded += (_, _) =>
            {
                song.Checked -= Follow;
                song.Checked += Follow;
                song.FileOfSongChanged -= Draw;
                song.FileOfSongChanged += Draw;
                song.SelectionChanged -= ShowChosen;
                song.SelectionChanged += ShowChosen;
                song.HeardMoved -= ShowHeard;
                song.HeardMoved += ShowHeard;
                Draw();
            };
            Unloaded += (_, _) =>
            {
                song.Checked -= Follow;
                song.FileOfSongChanged -= Draw;
                song.SelectionChanged -= ShowChosen;
                song.HeardMoved -= ShowHeard;
            };
            IsVisibleChanged += (_, _) => { if (IsVisible) Draw(); };
        }

        /// <inheritdoc/>
        public bool Chosen(RackRow row) => song.SelectedNode?.Name is { } block
            && (row.Block == block || row.Clip == block || (row.Line is { } line && song.playlist.SelectedLineId == line));

        private void ShowChosen(string? block) => View.InvalidateVisual();

        private void ShowHeard()
        {
            if (IsVisible) View.ShowPlaces(song.Heard is null ? null : PlaceOf);
        }

        private double? PlaceOf(RackRow row) => row.Kind != RackRowKind.Notes ? song.PlaceIn(row.Block, row.Pattern, row.Bars, SequenceOf)
            : song.NoteArtOf(row.Block) is { } art ? song.PlaceIn(row.Block, art) : null;

        // the sequence of a sequencer, for the line that goes with the sound: it is asked for many times a second
        private SequenceFile? SequenceOf(BlockNode node)
        {
            if (sequences.TryGetValue(node.Name, out SequenceFile? known)) return known;
            SequenceFile? read = null;
            try
            {
                if (SequenceText(node) is { } text) read = SequenceFile.Parse(text);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                // the row says that it cannot be read
            }

            return sequences[node.Name] = read;
        }

        private ToggleButton StrengthSwitch()
        {
            const string Tip = "How hard each step sounds: drag in a step, or press 1 to 9";
            ToggleButton button = new() { Content = "Velocity", ToolTip = Tip, MinHeight = 24, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
            button.SetResourceReference(StyleProperty, "BarIconToggle");
            AutomationProperties.SetName(button, Tip);
            button.Click += (_, _) => View.Strengths = button.IsChecked == true;
            View.StrengthsChanged += () => button.IsChecked = View.Strengths;
            View.Strengths = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_STRENGTHS") == "1";   // for a picture
            SetDock(button, Dock.Right);
            return button;
        }

        private static void AddZoom(DockPanel bar, string text, string tip, Action run)
        {
            Button button = new() { Content = text, ToolTip = tip, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 5, 5, 5), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => run();
            SetDock(button, Dock.Right);
            bar.Children.Add(button);
        }

        /// <summary>Gets the height of the foot with the button, 0 before it is laid out.</summary>
        internal double FootHeight => foot.ActualHeight;

        /// <summary>Gets the drawn rows.</summary>
        public SongRackView View { get; }

        /// <summary>Draws the rows of the song as it is now.</summary>
        public void Draw()
        {
            if (View.Dragging)
            {
                waiting = true;
                return;
            }

            waiting = false;
            if (song.Parsed is not { } doc) return;
            if (ahead && ReferenceEquals(shownOf, doc) && song.ParsedRevision != song.Revision) return;   // the check of the new text draws them
            ahead = false;
            if (!ReferenceEquals(shownOf, doc)) layout = PlaylistModel.Derive(doc, doc.Spec ?? song.session.Spec, song.LoadGroups(), PlaylistViewLines.Read(doc.Lines));
            shownOf = doc;
            sequences.Clear();
            IReadOnlyList<RackRow> rows =
                ChannelRackSong.Coloured(ChannelRackSong.Rows(doc, doc.Spec ?? song.session.Spec, layout, SequenceText, song.RackPattern), song.SongView);
            // the song of now may stand in a view without its rack
            if (song.SongOfNow is { } beside && (beside.RackHost.Content as SongRackPanel ?? new SongRackPanel(beside))
                .RowsOf(block => rows.FirstOrDefault(r => r.Block == block && r.Pattern.Length > 0)?.Pattern) is { } now)
            {
                rows = ChannelRackSong.BesideNow(rows, now);
            }

            View.Groups = song.GroupColours;
            // song-clock-ok: only how the steps are put in groups; the length of each bar comes with its row (RackRow.BarSizes)
            View.Show(rows, doc.Project?.BeatsPerBar ?? 4, song.session.ReadOnly);
            add.Content = rows.Count > 0 ? "+ Add instrument" : "Add your first instrument";
            add.IsEnabled = !song.session.ReadOnly;
        }

        // the rows of this song with the patterns that another one shows, or null while the song is not read
        private IReadOnlyList<RackRow>? RowsOf(Func<string, string?> patternOf)
        {
            if (song.Parsed is not { } doc) return null;
            Ample.Language.SpecData spec = doc.Spec ?? song.session.Spec;
            sequences.Clear();
            return ChannelRackSong.Rows(doc, spec, PlaylistModel.Derive(doc, spec, song.LoadGroups(), PlaylistViewLines.Read(doc.Lines)), SequenceText, patternOf);
        }

        /// <inheritdoc/>
        public void SetSteps(RackRow row, IReadOnlyList<RackCell> cells, char value, bool painted)
        {
            song.rackBlock = row.Block;
            long before = song.Revision;
            WriteSteps(row, cells, value, painted);
            if (song.Revision == before) return;   // refused, or the sequence is in a file: that is read at once
            ahead = true;
            View.Put(row, cells, value);
        }

        /// <inheritdoc/>
        public void SetStrengths(RackRow row, IReadOnlyList<(RackCell Cell, int Strength)> cells)
        {
            song.rackBlock = row.Block;
            long before = song.Revision;
            string done = cells.Count == 1 ? $"Step {cells[0].Cell.Step + 1} of {row.Name}: strength {cells[0].Strength}." : $"The strength of {cells.Count} steps of {row.Name}.";
            if (row.Kind == RackRowKind.Voice)
            {
                Voices(row, (voices, _) => ChannelRackSong.WithStrengths(
                    voices, row.Index, cells.Select(c => ((c.Cell.Bar * row.Width) + c.Cell.Step, c.Strength)), row.Width * row.Bars), done);
            }
            else
            {
                Sequence(row, s => SequenceEdits.SetStrengths(s, row.Pattern, row.Name, [.. cells.Select(c => (c.Cell.Bar, c.Cell.Step, c.Strength))], row.Width), done);
            }

            if (song.Revision == before) return;
            ahead = true;
            foreach (IGrouping<int, (RackCell Cell, int Strength)> same in cells.GroupBy(c => c.Strength)) View.Put(row, [.. same.Select(c => c.Cell)], (char)('0' + same.Key));
        }

        private void WriteSteps(RackRow row, IReadOnlyList<RackCell> cells, char value, bool painted)
        {
            string done = cells.Count == 1 ? $"Step {cells[0].Step + 1} of {row.Name}." : $"{cells.Count} steps of {row.Name}.";
            if (row.Kind == RackRowKind.Voice)
            {
                Voices(row, (voices, _) => ChannelRackSong.WithSteps(voices, row.Index, cells.Select(c => (c.Bar * row.Width) + c.Step), value, row.Width * row.Bars), done);
                return;
            }

            Sequence(
                row,
                s => painted
                    ? SequenceEdits.PaintRow(s, row.Pattern, row.Name, [.. cells.Select(c => (c.Bar, c.Step))], value.ToString(), row.Width)
                    : SequenceEdits.ToggleStep(s, row.Pattern, row.Name, cells[0].Bar, cells[0].Step, row.Width, value.ToString()),
                done);
        }

        /// <inheritdoc/>
        public void Light(RackRow row, bool solo)
        {
            if (row.Kind == RackRowKind.Voice)
            {
                Voices(
                    row,
                    (voices, _) => solo ? StepPatterns.ToggleSolo(voices, row.Index) : [.. voices.Select((v, i) => i == row.Index ? v with { Mute = !v.Mute } : v)],
                    solo ? $"Solo of {row.Name}." : $"{row.Name} is {(row.Mute ? "heard" : "muted")} in the song.");
                return;
            }

            if (row.Kind == RackRowKind.Channel)
            {
                Sequence(row, s => SequenceEdits.SetChannel(s, row.Name, [("mute", row.Mute ? null : "on")]), $"{row.Name} is {(row.Mute ? "heard" : "muted")} in the song.");
                return;
            }

            if (row.Line is not { } line) return;
            song.playlist.Derive();   // the lines of the Playlist may be those of an older text while it is not shown
            if (solo) song.playlist.ToggleSolo(line);
            else song.playlist.ToggleMute(line);
            View.InvalidateVisual();
        }

        /// <inheritdoc/>
        public bool Heard(RackRow row)
        {
            if (row.Inside) return !row.Mute;
            if (row.Line is not { } line) return false;
            IReadOnlySet<string> solo = song.playlist.SoloedLines;
            return !song.playlist.MutedLines.Contains(line) && (solo.Count == 0 || solo.Contains(line));
        }

        /// <inheritdoc/>
        public (double? Level, int? Pan) Strip(RackRow row)
        {
            if (row.Mixer is not { } mixer || shownOf?.Blocks.FirstOrDefault(b => b.Name == mixer.Block) is not { } node) return (null, null);
            string? Raw(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
            string? gains = Raw("gains"), pans = Raw("pan");
            return (
                Moving(gains) ? null : MixerView.ReadDb(MixerView.Item(MixerView.GainItems(gains), mixer.Lane)),
                Moving(pans) ? null : MixerView.ReadPan(MixerView.Item(MixerView.Items(pans), mixer.Lane)));
        }

        /// <inheritdoc/>
        public void SetStrip(RackRow row, bool pan, double value)
        {
            if (row.Mixer is not { } mixer || shownOf?.Blocks.FirstOrDefault(b => b.Name == mixer.Block) is not { } node) return;
            string name = pan ? "pan" : "gains";
            string? raw = node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
            if (Moving(raw)) return;
            double set = pan && node.Type == "bus" ? value < -10 ? -32 : value > 10 ? 32 : 0 : value;   // a bus places its inputs only left, centre or right
            string word = pan ? MixerView.PanText((int)set) : set.ToString("0.#", CultureInfo.InvariantCulture);
            song.SetParameter(mixer.Block, name, MixerView.WithItem(raw, !pan, mixer.Lane, word, pan ? "c" : "0"));
        }

        /// <inheritdoc/>
        public void ResetStrip(RackRow row, bool pan)
        {
            if (row.Mixer is not { } mixer) return;
            string parameter = MixChannels.Name(pan ? "pan" : "gain", mixer.Lane + 1);
            if (!song.RefusesReset(mixer.Block, parameter, (pan ? "Pan of " : "Volume of ") + row.Name)) SetStrip(row, pan, 0);
        }

        /// <inheritdoc/>
        public void KnobMenu(RackRow row, bool pan, FrameworkElement at)
        {
            if (row.Mixer is not { } mixer) return;
            (double? level, int? side) = Strip(row);
            ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            ControlMenu.Into(menu, () => pan
                ? new ControlFacts("Pan of " + row.Name, () => side is { } s ? MixerView.PanText(s) : "a curve", () => side, v => SetStrip(row, true, Math.Round(v)))
                {
                    Min = -32,
                    Max = 32,
                    Default = 0,
                    Song = song,
                    Block = mixer.Block,
                    Parameter = MixChannels.Name("pan", mixer.Lane + 1),
                }
                : new ControlFacts("Volume of " + row.Name, () => level is { } db ? ControlMenu.CopiedText(db, "dB") : "a curve", () => level, v => SetStrip(row, false, MixerLevels.Clamp(v)))
                {
                    Unit = "dB",
                    Min = MixerLevels.Min,
                    Max = MixerLevels.Max,
                    Default = 0,
                    Song = song,
                    Block = mixer.Block,
                    Parameter = MixChannels.Name("gain", mixer.Lane + 1),
                }, at);
            menu.IsOpen = true;
        }

        /// <inheritdoc/>
        public void MoveStrip(RackRow row, int to)
        {
            if (row.Mixer is { } mixer) song.MoveStrip(mixer.Block, mixer.Lane, to, row.Name);
        }

        /// <inheritdoc/>
        public void Connect(RackRow row) => song.ConnectSound(row.Block);

        /// <inheritdoc/>
        public int Strips(RackRow row) =>
            Math.Clamp(int.TryParse(shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Mixer?.Block)?.Parameters.LastOrDefault(p => p.Name == "inputs")?.Value, out int inputs) ? inputs : 0, 16, 512);

        /// <inheritdoc/>
        public void AddHere() => AddMenu(here: true);

        // an instrument that reads no notes yet
        private bool PlaysNotes(RackRow row) =>
            row.Kind == RackRowKind.Sound && NotesInput(song.session.Spec, row.Type) is { } input
            && shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } node && node.Froms.All(c => c.Input != input);

        private void AddNotes(RackRow row)
        {
            string clip = string.Empty;
            if (song.EditSong((t, c) => WithNotesFor(t, c, row.Block, out clip), $"Added notes for {row.Block}.") is not null) OpenNotes(clip);
        }

        /// <inheritdoc/>
        public void Open(RackRow row, bool notes)
        {
            song.rackBlock = row.Block;
            song.board.SelectBlock(row.Block);
            if (row.Type == "sequencer") song.OpenSequence(row.Block, row.Pattern.Length > 0 ? row.Pattern : null);
            else if (row.Type == "drums") song.OpenPatternsView(row.Block);
            else if (notes && row.Clip is { } clip) OpenNotes(clip);
            else if (notes && !song.session.ReadOnly && PlaysNotes(row)) AddNotes(row);
            else song.OpenBlockEditor(row.Block);
        }

        /// <inheritdoc/>
        public void FillMenu(RackRow row, ContextMenu menu)
        {
            void Add(ItemsControl to, string header, Action run, bool enabled = true)
            {
                MenuItem item = new() { Header = header, IsEnabled = enabled };
                item.Click += (_, _) => run();
                to.Items.Add(item);
            }

            bool free = !song.session.ReadOnly;
            Add(menu, "Open", () => Open(row, notes: false));
            if (row.Clip is { } clip) Add(menu, "Piano roll", () => OpenNotes(clip));
            else if (free && PlaysNotes(row)) Add(menu, "Piano roll", () => AddNotes(row));
            if (row.Kind is RackRowKind.Voice or RackRowKind.Channel or RackRowKind.Notes or RackRowKind.Sound) Add(menu, "Hear it (Ctrl+click)", () => Hear(row));
            Add(menu, "Show in the text", () => { if (shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } node) song.GoToLine(node.Line, 1); });
            foreach ((string header, _, Action run) in song.ShowItems(row.Block, "Rack")) Add(menu, header, run);
            foreach ((string header, _, Action run) in song.HelpItems(row.Type)) Add(menu, header, run);
            if (row.Kind == RackRowKind.Block && song.Sounds(row.Type)) Add(menu, "Hear it", () => song.PlayAlone(row.Block));
            if (!free) return;
            if (row.Kind is RackRowKind.Block or RackRowKind.Voice or RackRowKind.Channel && row.Type is "drums" or "sequencer")
            {
                MenuItem sounds = new() { Header = "Add a sound" };
                AddSounds(sounds, row);
                menu.Items.Add(sounds);
            }

            // what a click on the light does; the light of a whole block is for listening only and stays there
            if (row.Kind is RackRowKind.Voice or RackRowKind.Channel) Add(menu, row.Mute ? "Unmute" : "Mute", () => Light(row, solo: false));
            if (row.Kind == RackRowKind.Voice) Add(menu, "Solo", () => Light(row, solo: true));
            if (row.Kind == RackRowKind.Block)
            {
                Add(menu, "New pattern...", () => NewPattern(row));
                Add(menu, "Loop the pattern", () => Head(row, RackHead.Loop, this));
                Add(menu, "Clear the pattern", () => ClearPattern(row));
                if (row.Type == "sequencer") song.AddStyleItems(menu, row.Block, free);
            }

            if (row.Steps is { Count: > 0 })
            {
                MenuItem fill = new() { Header = "Fill steps" };
                foreach (int every in new[] { 2, 4, 8 }) Add(fill, $"Every {every} steps", () => Fill(row, every));
                Add(fill, "None", () => SetSteps(row, row.Steps, '.', painted: true));
                menu.Items.Add(fill);
                void Step(string header, string id, bool enabled = true) => Add(menu, header + KeyMap.Hint(id), () => Steps(row, id), enabled);
                Step("Cut steps", "rack-cut");
                Step("Copy steps", "rack-copy");
                Step("Paste steps", "rack-paste", RackSteps.Copied is not null);
                Step("Rotate left", "rack-left");
                Step("Rotate right", "rack-right");
                menu.Items.Add(new Separator());
                Add(menu, "Replace the sound...", () => ReplaceSound(row));
            }

            if (row.Kind != RackRowKind.Closed) menu.Items.Add(ColourOf(row));
            if (row.Kind is not (RackRowKind.Voice or RackRowKind.Closed))
            {
                Add(menu, "Rename... (F2)", () => Rename(row));
                Add(menu, "Duplicate" + KeyMap.Hint("rack-clone"), () => Duplicate(row));
                song.AddLayerItems(menu, row.Block, free);
            }

            if (row.Kind != RackRowKind.Closed)
            {
                Add(menu, "Move up" + KeyMap.Hint("rack-up"), () => MoveRow(row, true));
                Add(menu, "Move down" + KeyMap.Hint("rack-down"), () => MoveRow(row, false));
            }

            menu.Items.Add(new Separator());
            Add(menu, "Delete", () => Remove(row), row.Kind != RackRowKind.Closed);
        }

        // the colour of a row: that of its block, or its own for a voice of a kit and a channel of a sequence
        private MenuColourItem ColourOf(RackRow row) => row.Kind switch
        {
            RackRowKind.Voice => new(BlockTints.ColourOf(row.Colour), row.Colour is not null, to =>
                song.EditSong((text, _) => ViewEdits.VoiceColour(text, row.Block, row.Name, to), $"{row.Name} of {row.Block} has another colour.")),
            RackRowKind.Channel => new(NameColourWindow.Read(row.Colour), !string.IsNullOrEmpty(row.Colour), to =>
                Sequence(row, s => SequenceEdits.SetChannel(s, row.Name, [("color", to)]), $"{row.Name} has another colour.")),
            _ => song.ColourItem(row.Block)!,
        };

        /// <inheritdoc/>
        public void Rename(RackRow row)
        {
            if (row.Kind == RackRowKind.Closed)
            {
                Open(row, notes: false);   // the name of a voice is the name of a sound of its kit: the Patterns view has them
                return;
            }

            if (row.Kind == RackRowKind.Voice)
            {
                NameColour? voice = NameColourWindow.Ask(
                    Window.GetWindow(this), row.Name, row.Name, "The name of a sound of the kit.", NameColourWindow.BlockColours, row.Colour, rename: false);
                if (voice is null || voice.Colour == row.Colour) return;
                song.EditSong((text, _) => ViewEdits.VoiceColour(text, row.Block, row.Name, voice.Colour), $"{row.Name} of {row.Block} has another colour.");
                return;
            }

            bool channel = row.Kind == RackRowKind.Channel;
            string? colour = channel ? row.Colour : song.TintNow(row.Block);
            if (NameColourWindow.Ask(Window.GetWindow(this), row.Name, row.Name, "Letters, digits, - and _.",
                channel ? NameColourWindow.ChannelColours : NameColourWindow.BlockColours, colour) is not { Name.Length: > 0 } made) return;
            if (!channel)
            {
                song.NameAndTint(row.Block, made.Name, made.Colour);
                return;
            }

            if (made.Name == row.Name && made.Colour == colour) return;
            Sequence(
                row,
                s =>
                {
                    SongEditResult coloured = made.Colour == colour ? SongEditResult.Of(s) : SequenceEdits.SetChannel(s, row.Name, [("color", made.Colour)]);
                    return coloured.Ok && made.Name != row.Name ? SequenceEdits.RenameChannel(coloured.Text!, row.Name, made.Name) : coloured;
                },
                made.Name == row.Name ? $"{row.Name} has another colour." : $"Renamed the channel {row.Name} to {made.Name}.");
        }

        // all steps of the row as they stand in the song now
        private bool CopySteps(RackRow row)
        {
            if (row.Steps is not { Count: > 0 } cells) return false;
            CopiedSteps? copied = row.Kind == RackRowKind.Channel ? new CopiedSteps(new string([.. cells.Select(c => c.Value)]), null) : null;
            if (copied is null && shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } node && shownOf is { } doc)
            {
                (_, string grid) = ChannelRackSong.DrumPattern(node, row.Pattern);
                (IReadOnlyList<DrumVoice> voices, _, _) = StepPatterns.ParseDrums(grid, row.Width * row.Bars, AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project)));
                if (row.Index < voices.Count && voices[row.Index].Name == row.Name) copied = RackSteps.Of(voices[row.Index], row.Width * row.Bars);
            }

            if (copied is null) return false;
            RackSteps.Copied = copied;
            return true;
        }

        /// <inheritdoc/>
        public void Steps(RackRow row, string command)
        {
            if (row.Steps is not { Count: > 0 }) return;
            switch (command)
            {
                case "rack-copy": if (CopySteps(row)) song.Say($"Copied the steps of {row.Name}."); break;
                case "rack-cut": if (CopySteps(row)) ChangeSteps(row, _ => new CopiedSteps(".", null), $"Cut the steps of {row.Name}."); break;
                case "rack-paste" when RackSteps.Copied is { } copied: ChangeSteps(row, _ => copied, $"Pasted steps in {row.Name}."); break;
                case "rack-paste": song.Say("No steps copied."); break;
                case "rack-left": ChangeSteps(row, s => RackSteps.Turned(s, -1), $"Moved the steps of {row.Name} one to the left."); break;
                case "rack-right": ChangeSteps(row, s => RackSteps.Turned(s, 1), $"Moved the steps of {row.Name} one to the right."); break;
            }
        }

        /// <inheritdoc/>
        public void FillManyMenu(IReadOnlyList<RackRow> many, ContextMenu menu)
        {
            if (song.session.ReadOnly) return;
            void Item(string header, RackMany what, bool enabled = true)
            {
                MenuItem item = new() { Header = header, IsEnabled = enabled };
                item.Click += (_, _) => Many(many, what);
                menu.Items.Add(item);
            }

            Item("Mute", RackMany.Mute, many.Any(r => !r.Mute));
            Item("Unmute", RackMany.Unmute, many.Any(r => r.Mute));
            menu.Items.Add(new Separator());
            Item("Rotate left" + KeyMap.Hint("rack-left"), RackMany.Left);
            Item("Rotate right" + KeyMap.Hint("rack-right"), RackMany.Right);
            Item("Clear steps", RackMany.Clear);
            MenuItem swing = new() { Header = "Swing" };
            foreach (int? percent in new int?[] { null }.Concat(Swings.Select(s => (int?)s)))
            {
                MenuItem item = new() { Header = percent switch { null => "That of the block", 0 => "No swing", _ => $"{percent}%" } };
                item.Click += (_, _) => SwingMany(many, percent);
                swing.Items.Add(item);
            }

            menu.Items.Add(swing);
            menu.Items.Add(new Separator());
            if (many[0].Kind == RackRowKind.Channel) Item("Duplicate" + KeyMap.Hint("rack-clone"), RackMany.Duplicate);
            Item($"Delete {many.Count} rows", RackMany.Delete);
        }

        /// <inheritdoc/>
        public void Many(IReadOnlyList<RackRow> many, RackMany what)
        {
            if (many.Count == 0) return;
            string rows = $"{many.Count} rows of {many[0].Block}";
            string done = what switch
            {
                RackMany.Mute => $"Muted {rows}.",
                RackMany.Unmute => $"{rows} are heard.",
                RackMany.Left => $"Moved the steps of {rows} one to the left.",
                RackMany.Right => $"Moved the steps of {rows} one to the right.",
                RackMany.Clear => $"Cleared {rows}.",
                RackMany.Duplicate => $"Copied {rows}.",
                _ => $"Deleted {rows}.",
            };
            if (many[0].Kind == RackRowKind.Voice)
            {
                if (what == RackMany.Duplicate) song.Say("A pattern has a sound of its kit once.");
                else Voices(many[0], (voices, width) => ManyVoices(voices, width, many, what), done);
                return;
            }

            Sequence(
                many[0],
                s =>
                {
                    SongEditResult last = SongEditResult.Of(s);
                    foreach (RackRow row in many)
                    {
                        last = ManyChannel(last.Text!, row, what);
                        if (!last.Ok) return last;
                    }

                    return last;
                },
                done);
        }

        private static IReadOnlyList<DrumVoice> ManyVoices(IReadOnlyList<DrumVoice> voices, int width, IReadOnlyList<RackRow> many, RackMany what)
        {
            bool In(DrumVoice voice, int at) => many.Any(r => r.Index == at && r.Name == voice.Name);
            if (what == RackMany.Delete)
            {
                List<DrumVoice> left = [.. voices.Where((v, i) => !In(v, i))];
                return left.Count == 0 ? voices : left;   // a pattern keeps one voice at least; Voices says so
            }

            return [.. voices.Select((v, i) => !In(v, i) ? v : what switch
            {
                RackMany.Mute or RackMany.Unmute => v with { Mute = what == RackMany.Mute },
                RackMany.Left or RackMany.Right => RackSteps.With(v, RackSteps.Turned(RackSteps.Of(v, width), what == RackMany.Left ? -1 : 1), width),
                RackMany.Clear => Empty(v, width),
                _ => v,
            })];
        }

        private static SongEditResult ManyChannel(string text, RackRow row, RackMany what)
        {
            switch (what)
            {
                case RackMany.Mute or RackMany.Unmute: return SequenceEdits.SetChannel(text, row.Name, [("mute", what == RackMany.Mute ? "on" : null)]);
                case RackMany.Clear: return SequenceEdits.SetRow(text, row.Pattern, row.Name, null);
                case RackMany.Duplicate: return SequenceEdits.CopyChannel(text, row.Name);
                case RackMany.Delete: return SequenceEdits.RemoveChannel(text, row.Name);
            }

            if (row.Steps is not { Count: > 0 } cells) return SongEditResult.Of(text);   // a channel with notes has no steps to move
            CopiedSteps now = new(new string([.. cells.Select(c => c.Value)]), null);
            return RackSteps.Write(text, row, RackSteps.Turned(now, what == RackMany.Left ? -1 : 1).Steps);
        }

        /// <inheritdoc/>
        public void MoveRow(RackRow row, bool up)
        {
            string done = $"Moved {row.Name} {(up ? "up" : "down")}.";
            int by = up ? -1 : 1;
            if (row.Kind == RackRowKind.Voice)
            {
                int to = row.Index + by, count = View.Rows.Count(r => r.Block == row.Block && r.Kind == RackRowKind.Voice);
                if (to < 0 || to >= count) return;
                Voices(
                    row,
                    (voices, _) =>
                    {
                        List<DrumVoice> next = [.. voices];
                        (next[row.Index], next[to]) = (next[to], next[row.Index]);
                        return next;
                    },
                    done);
            }
            else if (row.Kind == RackRowKind.Channel)
            {
                int at = View.Rows.Where(r => r.Block == row.Block && r.Kind == RackRowKind.Channel).ToList().FindIndex(r => r.Name == row.Name);
                Sequence(row, s => SequenceEdits.MoveChannel(s, row.Name, Math.Max(0, at + by)), done);
            }
            else if (row.Line is { } line)
            {
                song.ApplyEdit((_, t) => PlaylistLineEdits.MoveLine(t, layout.Lines, line, up), done);
            }
        }

        private void ChangeSteps(RackRow row, Func<CopiedSteps, CopiedSteps> change, string done)
        {
            if (row.Kind == RackRowKind.Voice)
            {
                Voices(row, (voices, width) => [.. voices.Select((v, i) => i == row.Index ? RackSteps.With(v, change(RackSteps.Of(v, width)), width) : v)], done);
                return;
            }

            if (row.Steps is { Count: > 0 } cells) Sequence(row, s => RackSteps.Write(s, row, change(new CopiedSteps(new string([.. cells.Select(c => c.Value)]), null)).Steps), done);
        }

        private void ReplaceSound(RackRow row)
        {
            Microsoft.Win32.OpenFileDialog dialog = new()
            {
                Title = "Sound of " + row.Name,
                Filter = "Sounds|*.wav;*.flac;*.mp3;*.ogg;*.m4a;*.aif;*.aiff|All files|*.*",
                InitialDirectory = song.session.ProjectRoot,
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) DropSound(dialog.FileName, row);
        }

        /// <inheritdoc/>
        public void Remove(RackRow row)
        {
            if (row.Kind == RackRowKind.Channel)
            {
                Sequence(row, s => SequenceEdits.RemoveChannel(s, row.Name), $"Deleted the channel {row.Name}.");
                return;
            }

            if (row.Kind == RackRowKind.Voice)
            {
                Voices(row, (voices, _) => voices.Count < 2 ? voices : [.. voices.Where((_, i) => i != row.Index)], $"Took {row.Name} out of the pattern.");
                return;
            }

            if (row.Kind == RackRowKind.Closed) return;
            if (layout.Lines.FirstOrDefault(l => l.Id == row.Line) is not { Sources.Count: 1 } line)
            {
                song.Say(row.Line is null ? $"{row.Name} is on no line: delete it on the board." : $"{row.Name} shares its line with other sounds: take it out on the board.");
                return;
            }

            SongEditResult? made = song.EditSong((t, context) => LineEdits.Remove(t, context, PlaylistChoices.OwnBlocks(line), PlaylistChoices.Cable(line)), $"Removed {row.Name}.");
            if (made?.Summary is { } kept) song.Say(kept);
        }

        /// <inheritdoc/>
        public string NotesOf(RackRow row)
        {
            if (row.Kind == RackRowKind.Channel) return row.Text;
            if (row.Clip is not { } clip || shownOf?.Blocks.FirstOrDefault(b => b.Name == clip) is not { } node) return string.Empty;
            string own = node.Parameters.LastOrDefault(p => p.Name == "notes")?.Value.Trim().Trim('"') ?? string.Empty;
            if (own.Length > 0) return char.IsAsciiDigit(own[0]) && !own.Contains("|>", StringComparison.Ordinal) ? ClipWindow.Seen(shownOf.Project, node)!.Trim().Trim('"') : string.Empty;
            return RollBake.WrittenNotes(shownOf, clip)?.Text ?? string.Empty;
        }

        /// <inheritdoc/>
        public NoteArt? ArtOf(RackRow row)
        {
            if (row.Kind != RackRowKind.Channel) return song.NoteArtOf(row.Block);
            return shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } block ? NoteArt.OfNotes(row.Text, row.Bars, SongPlaces.BeatsOf(shownOf.Project, block)) : null;
        }

        // the group on the board that a row is in, else the group of its line in the Playlist
        private string GroupTitle(RackRow row) =>
            BlockGroups.Of(song.LoadGroups(), row.Block)?.Title is { Length: > 0 } own ? own
            : row.Line is { } line && layout.Groups.FirstOrDefault(g => g.Lines.Contains(line)) is { } group ? NameOf(group, row) : "Other sounds";

        // "Lines" is what the Playlist calls the lines that are of no group; here they are sounds
        private static string NameOf(PlaylistGroup group, RackRow row) =>
            group.Custom || group.Title != "Lines" ? group.Title : row.Type switch { "drums" => "Drums", "sequencer" => "Sequencers", _ => "Other sounds" };

        /// <inheritdoc/>
        public string About(RackRow row)
        {
            if (row.Kind == RackRowKind.Channel) return row.Text.Length == 0 ? "no notes in this pattern" : "a formula: open the sequencer";
            if (row.Clip is { } clip) return StudioMaterials.On && !song.NoteArtKnown(row.Block) ? string.Empty : $"No notes known yet in {clip}: the build makes them";
            if (shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is not { } node) return string.Empty;
            return PlaylistEditors.FileOf(node) is { Length: > 0 } file ? file : ChannelRackSong.WithoutClip(node, song.Spec);
        }

        /// <inheritdoc/>
        public void Head(RackRow row, RackHead part, UIElement at)
        {
            song.rackBlock = row.Block;
            song.board.SelectBlock(row.Block);
            switch (part)
            {
                case RackHead.Pattern: ChoosePattern(row, at); return;
                case RackHead.New: NewPattern(row); return;
                case RackHead.Loop: song.RequestBlockLoop(row.Block); return;
                case RackHead.Clear: ClearPattern(row); return;
                case RackHead.Steps: StepsMenu(row, at); return;
                case RackHead.Sound:
                    ContextMenu sounds = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
                    AddSounds(sounds, row);
                    sounds.IsOpen = true;
                    return;
                default:
                    int now = Swing(row);
                    ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
                    foreach (int percent in Swings)
                    {
                        MenuItem item = new() { Header = percent == 0 ? "No swing" : $"{percent}%", IsChecked = percent == now };
                        item.Click += (_, _) => SetSwing(row, percent);
                        menu.Items.Add(item);
                    }

                    menu.IsOpen = true;
                    return;
            }
        }

        /// <inheritdoc/>
        public void Hear(RackRow row)
        {
            if (shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is not { } node) return;
            // fire-and-forget-ok: what makes no sound says so in the status line
            if (row.Kind == RackRowKind.Voice) song.ListenToVoice(row.Block, row.Name);
            else if (row.Kind == RackRowKind.Channel && SequenceOf(node)?.Channels.FirstOrDefault(c => c.Name == row.Name) is { } channel)
            {
                // fire-and-forget-ok: what makes no sound says so in the status line
                _ = SequencerView.HearChannelAsync(song.session, channel, null, song.Say);
            }
            else if (row.Kind is RackRowKind.Notes or RackRowKind.Sound) _ = song.PreviewNoteAsync(60, null, row.Block);
        }

        /// <inheritdoc/>
        public int Swing(RackRow row) =>
            ChannelRack.SwingOf(shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block)?.Parameters.LastOrDefault(p => p.Name == SequencerSwing.Word)?.Value.Trim().Trim('"'));

        private static readonly int[] Swings = [0, 5, 10, 15, 20, 30, 40, 50, 60];

        /// <summary>Gives several rows of a block one swing.</summary>
        /// <param name="many">The rows.</param>
        /// <param name="percent">The swing in percent, or null for the swing of the block.</param>
        internal void SwingMany(IReadOnlyList<RackRow> many, int? percent)
        {
            if (many.Count == 0) return;
            string rows = $"{many.Count} rows of {many[0].Block}";
            string done = percent is null ? $"{rows} have the swing of {many[0].Block}." : $"Swing of {rows}: {percent}%.";
            if (many[0].Kind == RackRowKind.Voice)
            {
                Voices(many[0], (voices, _) => [.. voices.Select((v, i) => many.Any(r => r.Index == i && r.Name == v.Name) ? v with { Swing = percent ?? -1 } : v)], done);
                return;
            }

            (string, string?)[] value = [(SequencerSwing.Word, percent?.ToString(CultureInfo.InvariantCulture))];
            Sequence(many[0], s => many.Aggregate(SongEditResult.Of(s), (made, r) => made.Ok ? SequenceEdits.SetChannel(made.Text!, r.Name, value) : made), done);
        }

        /// <inheritdoc/>
        public void SetOwnSwing(RackRow row, int? percent)
        {
            // the swing of the block again: its own goes
            int? own = percent == Swing(row) ? null : percent;
            string done = own is null ? $"{row.Name} has the swing of {row.Block}." : $"Swing of {row.Name}: {own}%.";
            if (row.Kind == RackRowKind.Channel) Sequence(row, s => SequenceEdits.SetChannel(s, row.Name, [(SequencerSwing.Word, own?.ToString(CultureInfo.InvariantCulture))]), done);
            else Voices(row, (voices, _) => [.. voices.Select((v, i) => i == row.Index ? v with { Swing = own ?? -1 } : v)], done);
        }

        // the sounds that can still come in a block with patterns: the ones of the kit that the pattern has not, or a channel of each type
        private void AddSounds(ItemsControl to, RackRow row)
        {
            void Item(string header, Action? run)
            {
                MenuItem item = new() { Header = header, IsEnabled = run is not null };
                item.Click += (_, _) => run?.Invoke();
                to.Items.Add(item);
            }

            if (row.Type == "sequencer")
            {
                foreach (string type in SequenceFile.Types) Item(type, () => song.EditSequence(row.Block, s => SequenceEdits.AddChannel(s, type, type), $"Added a {type} channel to {row.Block}."));
                return;
            }

            if (shownOf is not { } doc || doc.Blocks.FirstOrDefault(b => b.Name == row.Block) is not { } node) return;
            string pattern = View.Rows.FirstOrDefault(r => r.Block == row.Block && r.Pattern.Length > 0)?.Pattern ?? song.RackPattern(row.Block) ?? DrumPatternSet.Main;
            (_, string grid) = ChannelRackSong.DrumPattern(node, pattern);
            HashSet<string> there = [.. StepPatterns.ParseDrums(grid, 1, AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project))).Voices.Select(v => v.Name)];
            DrumKit kit = DrumKitVoices.Of(song.ProjectRoot, node.Parameters.LastOrDefault(p => p.Name == "kit")?.Value);
            List<string> free = [.. kit.Voices.Where(v => !there.Contains(v))];
            if (free.Count == 0) Item("Every sound of the kit is in the pattern", null);
            foreach (string name in free) Item(name, () => AddVoice(row.Block, pattern, name));
        }

        private void AddVoice(string block, string pattern, string name) => song.EditSong(
            (t, context) => Drums(t, context, block, pattern, (node, version, bar, open) =>
            {
                int width = StepPatterns.GridWidth(open.Grid, bar, version);
                (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(open.Grid, width, version);
                if (error is not null || open.Name != pattern || voices.Any(v => v.Name == name)) return null;
                string made = StepPatterns.FormatDrums([.. voices, new DrumVoice(name, new string('.', width), width)], version);
                if (open.Name == DrumPatternSet.Main) return ("pattern", made);
                (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(node.Parameters.LastOrDefault(p => p.Name == "patterns")?.Value.Trim().Trim('"'));
                return ("patterns", DrumPatternSet.FormatPatterns(DrumPatternSet.SetGrid(defined, open.Name, made)));
            }),
            $"Added {name} to {block}.");

        // the length of the pattern that is shown, in bars; new steps are empty
        private void StepsMenu(RackRow row, UIElement at)
        {
            if (View.Rows.FirstOrDefault(r => r.Block == row.Block && r.Kind is RackRowKind.Voice or RackRowKind.Channel) is not { } inside) return;
            ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            foreach (int bars in new SortedSet<int>([1, 2, 3, 4, 6, 8, inside.Bars]))
            {
                MenuItem item = new() { Header = $"{bars * inside.Width} steps", IsChecked = bars == inside.Bars };
                item.Click += (_, _) => SetLength(inside, bars);
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        }

        private void SetLength(RackRow inside, int bars)
        {
            string done = $"The pattern has {bars * inside.Width} steps.";
            if (bars == inside.Bars) return;
            if (inside.Kind == RackRowKind.Channel)
            {
                Sequence(inside, s => SequenceEdits.SetPattern(s, inside.Pattern, bars, null), done);
                return;
            }

            int lost = 0;
            Voices(
                inside,
                (voices, width) =>
                {
                    (IReadOnlyList<DrumVoice> next, lost) = ChannelRackSong.WithLength(voices, width, bars * inside.Width);
                    return next;
                },
                done);
            if (lost > 0) song.Say($"{done} {lost} hit(s) behind the new end went; Undo brings them back.");
        }

        private void SetSwing(RackRow row, int percent) => song.EditSong(
            (t, context) =>
            {
                AmpleDocument doc = context.Parse(t);
                EditResult made = percent > 0 ? Edits.SetParameter(doc, row.Block, "swing", percent.ToString(CultureInfo.InvariantCulture) + "%")
                    : doc.Blocks.Any(b => b.Name == row.Block && b.Parameters.Any(p => p.Name == "swing")) ? Edits.RemoveParameter(doc, row.Block, "swing") : new EditResult([], null);
                return made.Ok ? SongEditResult.Of(Edits.Apply(t, made.Edits)) : SongEditResult.Refuse(made.Error ?? "The swing could not be written.");
            },
            percent == 0 ? $"{row.Block} has no swing." : $"Swing of {row.Block}: {percent}%.");

        // the patterns of a block; a drums block has its plain pattern first
        private List<string> PatternNames(RackRow row)
        {
            if (shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is not { } node) return [];
            if (node.Type == "drums")
            {
                return [DrumPatternSet.Main, .. DrumPatternSet.ParsePatterns(node.Parameters.LastOrDefault(p => p.Name == "patterns")?.Value.Trim().Trim('"')).Patterns.Select(p => p.Name)];
            }

            try
            {
                return SequenceText(node) is { } text ? [.. SequenceFile.Parse(text).Patterns.Select(p => p.Name)] : [];
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                return [];   // the row says that it cannot be read
            }
        }

        // a pattern with the same voices or channels and no steps; the rack shows it at once
        private void NewPattern(RackRow row)
        {
            List<string> taken = PatternNames(row);
            string free = DrumPatternSet.UniqueName("pattern", taken);
            if (ArrangementDialogs.AskName(Window.GetWindow(this), "New pattern", free, "Letters, digits, - and _.")?.Trim() is not { Length: > 0 } name) return;
            if (taken.Contains(name) || !DrumPatternSet.IsName(name))
            {
                song.Say(taken.Contains(name) ? $"There is a pattern {name} already." : "A name has letters, digits, - and _.");
                return;
            }

            string done = $"Added the pattern {name} of {row.Block}. It has no steps yet.";
            if (row.Type == "sequencer")
            {
                if (!song.EditSequence(row.Block, s => SequenceEdits.AddPattern(s, name, 1), done)) return;
                song.ShowRackPattern(row.Block, name);
                Draw();
                return;
            }

            string made = name;
            SongEditResult? edit = song.EditSong(
                (t, context) => Drums(t, context, row.Block, null, (node, version, bar, open) =>
                {
                    (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(node.Parameters.LastOrDefault(p => p.Name == "patterns")?.Value.Trim().Trim('"'));
                    (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(open.Grid, StepPatterns.GridWidth(open.Grid, bar, version), version);
                    if (error is not null) voices = [new DrumVoice("kick", new string('.', bar), bar)];
                    string grid = StepPatterns.FormatDrums([.. voices.Select(v => Empty(v, bar) with { Mute = false })], version);
                    (IReadOnlyList<NamedPattern> next, made) = DrumPatternSet.Add(defined, name, grid);
                    return ("patterns", DrumPatternSet.FormatPatterns(next));
                }),
                done);
            if (edit is null) return;
            song.ShowRackPattern(row.Block, made);
            Draw();
        }

        private static DrumVoice Empty(DrumVoice voice, int steps) => voice with { Steps = new string('.', steps), Length = steps, Tokens = null, Rest = string.Empty };

        private void ClearPattern(RackRow row)
        {
            List<RackRow> inside = [.. View.Rows.Where(r => r.Block == row.Block && r.Kind is RackRowKind.Voice or RackRowKind.Channel && r.Block == row.Block && r.Steps is not null)];
            if (inside.Count == 0) return;
            if (row.Type == "drums")
            {
                Voices(inside[0], (voices, width) => [.. voices.Select(v => Empty(v, width))], $"Cleared the pattern of {row.Block}.");
                return;
            }

            song.EditSequence(
                row.Block,
                s =>
                {
                    SongEditResult last = SongEditResult.Of(s);
                    foreach (RackRow channel in inside)
                    {
                        last = SequenceEdits.SetRow(last.Text!, channel.Pattern, channel.Name, null);
                        if (!last.Ok) return last;
                    }

                    return last;
                },
                $"Cleared the pattern of {row.Block}.");
        }

        // one change of a drums block: it is read from the text as it is now, with the pattern that is shown
        private SongEditResult Drums(
            string text, SongEditContext context, string block, string? pattern, Func<BlockNode, int, int, (string Name, string Grid), (string Parameter, string Value)?> change)
        {
            AmpleDocument doc = context.Parse(text);
            if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" } node) return SongEditResult.Refuse($"{block} is not in the song any more.");
            int version = AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project));
            int bar = StepPatterns.StepsOfBlock(node.Parameters.LastOrDefault(p => p.Name == "steps")?.Value.Trim().Trim('"'), SongPlaces.BeatsOf(doc.Project, node));
            if (change(node, version, bar, ChannelRackSong.DrumPattern(node,
                pattern ?? song.RackPattern(block))) is not { } next) return SongEditResult.Refuse($"The pattern of {block} was changed: look at the rack again.");
            EditResult made = Edits.SetParameter(doc, block, next.Parameter, next.Value);
            return made.Ok ? SongEditResult.Of(Edits.Apply(text, made.Edits)) : SongEditResult.Refuse(made.Error ?? "The pattern could not be written.");
        }

        /// <inheritdoc/>
        public (string? Why, string Said) DropSays(string path, RackRow? row)
        {
            string name = System.IO.Path.GetFileName(path);
            if (song.session.ReadOnly) return ("This is an older checkpoint", string.Empty);
            if (System.IO.Directory.Exists(path)) return ($"{name}: a folder is no sound, drop one of its files", string.Empty);
            if (!Playback.SoundFiles.IsSound(path)) return ($"{name}: no channel plays this kind of file", string.Empty);
            (bool replace, string? block, string? why) = ChannelRackSong.DropOf(View.Rows, row, path);
            return (why, replace ? $"{name} on {row!.Name}" : $"{name}: a new channel{(block is null ? string.Empty : $" of {block}")}");
        }

        /// <inheritdoc/>
        public void DropSound(string path, RackRow? row) => _ = DropAsync(path, row);

        private async Task DropAsync(string path, RackRow? row)
        {
            if (DropSays(path, row).Why is { } why)
            {
                song.Say(why + ".");
                return;
            }

            // a sound of an installed pack stays where it is; another one from outside is copied into the project
            string? file = FileKinds.ProjectPath(song.session.ProjectRoot, path) ?? SoundShelf.PackValue(song.session.ProjectRoot, path);
            if (file is null && FileKinds.KindOf(path, false) is { } kind) file = await song.CopyIntoProjectAsync(path, kind);
            if (file is null) return;   // the person was told why it was not copied
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            (bool replace, string? block, string? refused) = ChannelRackSong.DropOf(View.Rows, row, file);
            if (refused is not null)
            {
                song.Say(refused + ".");
                return;
            }

            if (replace && row is { Kind: RackRowKind.Channel }) Sequence(row, s => SequenceEdits.SetChannel(s, row.Name, [("sample", file)]), $"{row.Name} plays {file} now.");
            else if (replace && row is not null)
            {
                song.EditSong(
                    (t, context) => Drums(t, context, row.Block, row.Pattern,
                        (node, _, _, _) => ChannelRackSong.WithMapEntry(node.Parameters.LastOrDefault(p => p.Name == "map")?.Value, row.Name, file) is { } map ? ("map", map) : null),
                    $"{row.Name} plays {file} now.");
            }
            else if (block is not null)
            {
                song.rackBlock = block;
                song.EditSequence(block, s => SequenceEdits.AddChannel(s, name, "drum", [("sample", file)], fromFile: true), $"{name} is a new channel of {block}.");
            }
            else song.MakeRack([(name, file)]);
        }

        // the patterns of a block in a menu, with what else can be done with them
        private void ChoosePattern(RackRow row, UIElement at)
        {
            ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            string now = View.Rows.FirstOrDefault(r => r.Block == row.Block && r.Pattern.Length > 0)?.Pattern ?? string.Empty;
            foreach (string name in PatternNames(row))
            {
                MenuItem item = new() { Header = row.Type == "drums" && name == DrumPatternSet.Main ? "main pattern" : name, IsChecked = name == now };
                item.Click += (_, _) =>
                {
                    song.ShowRackPattern(row.Block, name);
                    Draw();
                };
                menu.Items.Add(item);
            }

            if (!song.session.ReadOnly)
            {
                menu.Items.Add(new Separator());
                void Act(string header, Action run, bool enabled = true)
                {
                    MenuItem item = new() { Header = header, IsEnabled = enabled };
                    item.Click += (_, _) =>
                    {
                        run();
                        Draw();
                    };
                    menu.Items.Add(item);
                }

                Act("New pattern...", () => NewPattern(row));
                if (song.patternItems.FirstOrDefault(i => i.Block == row.Block && i.Name == now && i.Kind != PatternKind.Block) is { } own)
                {
                    Act("Name...", () => song.StylePattern(own));
                    Act("Duplicate", () =>
                    {
                        if (own.Kind == PatternKind.Drums) song.AddDrumPattern(own.Block, own.Name + "-copy", own.Name);
                        else song.EditSequence(own.Block, s => SequenceEdits.DuplicatePattern(s, own.Name), $"Copied the pattern {own.Name}.");
                    });
                    Act(own.Clips == 0 ? "Delete" : $"Delete, with its {own.Clips} clip{(own.Clips == 1 ? string.Empty : "s")}", () => song.DeletePattern(own));
                }
                else if (row.Type == "drums")
                {
                    Act("Duplicate", () => song.AddDrumPattern(row.Block, "main-copy", DrumPatternSet.Main));
                }
            }

            menu.IsOpen = true;
        }

        private static bool Moving(string? list) => list?.Contains('(', StringComparison.Ordinal) == true;   // a curve or a control in the list

        private void Follow(IReadOnlyList<Diagnostic> problems)
        {
            if (IsVisible) Draw();
        }

        private string? SequenceText(BlockNode node) =>
            PlaylistEditors.FileOf(node) is { Length: > 0 } file ? song.ReadSequenceText(file) : EmbeddedSequence.Read(string.Join('\n', shownOf!.Lines), node.Line);

        private void OpenNotes(string clip)
        {
            song.board.SelectBlock(clip);
            song.ShowRoll();
            song.ViewIndex = 3;
        }

        // the voices of a drums block, read from the text as it is now and written back as one change
        private void Voices(RackRow row, Func<IReadOnlyList<DrumVoice>, int, IReadOnlyList<DrumVoice>> change, string done) => song.EditSong(
            (t, context) =>
            {
                bool last = false;
                SongEditResult made = Drums(t, context, row.Block, row.Pattern, (node, version, steps, open) =>
                {
                    (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(open.Grid, row.Width * row.Bars, version);
                    if (error is not null || open.Name != row.Pattern || row.Index >= voices.Count || voices[row.Index].Name != row.Name) return null;
                    IReadOnlyList<DrumVoice> next = change(voices, row.Width * row.Bars);
                    last = ReferenceEquals(next, voices);
                    if (last) return null;
                    string grid = StepPatterns.FormatDrums(next, version);
                    if (open.Name == DrumPatternSet.Main) return ("pattern", grid);
                    (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(node.Parameters.LastOrDefault(p => p.Name == "patterns")?.Value.Trim().Trim('"'));
                    return ("patterns", DrumPatternSet.FormatPatterns(DrumPatternSet.SetGrid(defined, open.Name, grid)));
                });
                return last ? SongEditResult.Refuse("A pattern keeps one voice at least. Delete the block to take the drums out.") : made;
            },
            done);

        // the sequence of a sequencer block, in the song or in its file: both are a step of the same Undo
        private void Sequence(RackRow row, Func<string, SongEditResult> change, string done) => song.EditSequence(row.Block, change, done);

        private void Fill(RackRow row, int every)
        {
            if (row.Kind == RackRowKind.Channel)
            {
                Sequence(row, s => SequenceEdits.FillRow(s, row.Pattern, row.Name, every, row.Width), $"Filled {row.Name} every {every} steps.");
                return;
            }

            Voices(
                row,
                (voices, width) => ChannelRackSong.WithSteps(
                    ChannelRackSong.WithSteps(voices, row.Index, Enumerable.Range(0, width), '.', width), row.Index, Enumerable.Range(0, width).Where(i => i % every == 0), 'x', width),
                $"Filled {row.Name} every {every} steps.");
        }

        /// <inheritdoc/>
        public void Duplicate(RackRow row)
        {
            if (row.Kind is RackRowKind.Voice or RackRowKind.Closed)
            {
                song.Say($"{row.Name} is a sound of its kit: a pattern has it once.");
                return;
            }

            if (row.Kind == RackRowKind.Channel)
            {
                Sequence(row, s => SequenceEdits.CopyChannel(s, row.Name), $"Copied the channel {row.Name}.");
                return;
            }

            SongEditResult? made = song.EditSong((t, context) => ClipEdits.CopyBlock(t, context, row.Block, row.Mixer?.Block), $"Copied {row.Name}.");
            if (made?.Summary is { } note) song.Say(note);
        }

        private void AddMenu(bool here = false)
        {
            ContextMenu menu = new()
            {
                PlacementTarget = here ? View : add,
                Placement = here ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Top,
            };
            void Item(ItemsControl to, string header, Action run)
            {
                MenuItem item = new() { Header = header };
                item.Click += (_, _) => run();
                to.Items.Add(item);
            }

            Item(menu, "Drum rack: kick, clap, hat and snare", () => song.MakeRack());
            SpecData spec = shownOf?.Spec ?? song.session.Spec;
            menu.Items.Add(new Separator());
            foreach ((string name, IReadOnlyList<(string Type, string Title, string About)> types) in InstrumentGroups.Of(spec))
            {
                MenuItem group = new() { Header = name };
                foreach ((string type, string title, string about) in types)
                {
                    Item(group, title, () => song.AddBlock(type, stay: true));
                    ((MenuItem)group.Items[^1]!).ToolTip = about;
                }

                menu.Items.Add(group);
            }

            menu.IsOpen = true;
        }
    }
}

/// <summary>The channel rack of a song in a window of its own, over the workspace.</summary>
internal sealed class SongRackWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="SongRackWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    public SongRackWindow(SongDocument song)
    {
        Title = "Channel rack";
        Width = 760;
        Height = 420;
        MinWidth = 420;
        MinHeight = 160;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Channel rack of the song");
        SongDocument.SongRackPanel panel = new(song);
        Content = panel;
        song.Closed += Close;
        Closed += (_, _) => song.Closed -= Close;
        Loaded += (_, _) => panel.View.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            Close();
            e.Handled = true;
        };
    }
}
