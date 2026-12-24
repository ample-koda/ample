using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        string Word(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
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

        (string pattern, string grid) = ChannelRackSong.DrumPattern(node, RackPattern(node.Name));
        int bar = StepPatterns.StepsOfBlock(Word("steps"), SongPlaces.BeatsOf(doc.Project, node));
        return new OpenPattern(node.Name, pattern == DrumPatternSet.Main ? "main" : pattern, ChannelRackSong.FirstBar(node, pattern, null),
            StepPatterns.GridWidth(grid, bar, AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project))) / bar);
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
            Say("This is an older state of the project: the sequencer plays and changes the song of now.");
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
    private AmpleDocument ModelNow() => Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);

    /// <summary>The channel rack of the song in any place: the lanes view, or a window of its own. It follows the song.</summary>
    internal sealed class SongRackPanel : DockPanel, ISongRackHost
    {
        private readonly SongDocument song;
        private readonly Button add = new() { Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border foot;
        private AmpleDocument? shownOf;
        private PlaylistLayout layout = PlaylistLayout.Empty;
        private bool waiting;

        /// <summary>Initializes a new instance of the <see cref="SongRackPanel"/> class.</summary>
        /// <param name="song">The song.</param>
        public SongRackPanel(SongDocument song)
        {
            this.song = song;
            View = new SongRackView(this);
            SetResourceReference(BackgroundProperty, "Back");
            AutomationProperties.SetAutomationId(this, "SongRack");
            foot = new Border { Child = add, Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0, 1, 0, 0) };
            foot.SetResourceReference(Border.BorderBrushProperty, "Line");
            AutomationProperties.SetAutomationId(add, "SongRackAdd");
            add.Click += (_, _) => AddMenu();
            // the first heights of the lanes count whole rows above the foot, and its height is known only now
            foot.SizeChanged += (_, e) => { if (e.HeightChanged && Lanes.IsStart) song.ShowLanes(); };
            SetDock(foot, Dock.Bottom);
            Children.Add(foot);
            Children.Add(new ScrollViewer { Content = View, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            View.DragEnded += () => { if (waiting) Draw(); };
            Loaded += (_, _) =>
            {
                song.Checked -= Follow;
                song.Checked += Follow;
                song.FileOfSongChanged -= Draw;
                song.FileOfSongChanged += Draw;
                Draw();
            };
            Unloaded += (_, _) =>
            {
                song.Checked -= Follow;
                song.FileOfSongChanged -= Draw;
            };
            IsVisibleChanged += (_, _) => { if (IsVisible) Draw(); };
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
            if (!ReferenceEquals(shownOf, doc)) layout = PlaylistModel.Derive(doc, doc.Spec ?? song.session.Spec, song.LoadGroups(), PlaylistViewLines.Read(doc.Lines));
            shownOf = doc;
            IReadOnlyList<RackRow> rows = ChannelRackSong.Rows(doc, doc.Spec ?? song.session.Spec, layout, SequenceText, song.RackPattern);
            // song-clock-ok: only how the steps are put in groups; the length of each bar comes with its row (RackRow.BarSizes)
            View.Show(rows, doc.Project?.BeatsPerBar ?? 4, song.session.ReadOnly);
            add.Content = rows.Count > 0 ? "+ Add instrument" : "Add your first instrument";
            add.IsEnabled = !song.session.ReadOnly;
        }

        /// <inheritdoc/>
        public void SetSteps(RackRow row, IReadOnlyList<RackCell> cells, char value, bool painted)
        {
            song.rackBlock = row.Block;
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
        public void MoveStrip(RackRow row, int to)
        {
            if (row.Mixer is { } mixer) song.EditSong((t, context) => RouteEdits.Input(t, context, mixer.Block, mixer.Lane, to), $"{row.Name} is on strip {to + 1} of {mixer.Block}.");
        }

        /// <inheritdoc/>
        public void Connect(RackRow row)
        {
            SongEditResult? made = song.EditSong((t, context) => RouteEdits.Auto(t, context, row.Block), $"Connected {row.Block}.");
            if (made?.Summary is { } note) song.Say(note);
        }

        /// <inheritdoc/>
        public void Open(RackRow row, bool notes)
        {
            song.rackBlock = row.Block;
            song.board.SelectBlock(row.Block);
            if (row.Type == "sequencer") song.OpenSequence(row.Block, row.Pattern.Length > 0 ? row.Pattern : null);
            else if (row.Type == "drums") song.OpenPatternsView(row.Block);
            else if (notes && row.Clip is { } clip) OpenNotes(clip);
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
            Add(menu, "Show in the text", () => { if (shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } node) song.GoToLine(node.Line, 1); });
            if (!free) return;
            if (row.Kind == RackRowKind.Block)
            {
                Add(menu, "New pattern...", () => NewPattern(row));
                Add(menu, "Loop the pattern", () => Head(row, RackHead.Loop, this));
                Add(menu, "Clear the pattern", () => ClearPattern(row));
            }

            if (row.Steps is { Count: > 0 })
            {
                MenuItem fill = new() { Header = "Fill steps" };
                foreach (int every in new[] { 2, 4, 8 }) Add(fill, $"Every {every} steps", () => Fill(row, every));
                Add(fill, "None", () => SetSteps(row, row.Steps, '.', painted: true));
                menu.Items.Add(fill);
            }

            if (row.Kind is not (RackRowKind.Voice or RackRowKind.Closed))
            {
                Add(menu, "Rename (F2)", () => Rename(row));
                Add(menu, "Duplicate", () => Duplicate(row));
            }

            menu.Items.Add(new Separator());
            Add(menu, "Delete", () => Remove(row), row.Kind != RackRowKind.Closed);
        }

        /// <inheritdoc/>
        public void Rename(RackRow row)
        {
            if (row.Kind is RackRowKind.Voice or RackRowKind.Closed)
            {
                Open(row, notes: false);   // the name of a voice is the name of a sound of its kit: the Patterns view has them
                return;
            }

            if (ArrangementDialogs.AskName(Window.GetWindow(this), "Rename " + row.Name, row.Name, "Letters, digits, - and _.")?.Trim() is not { Length: > 0 } to || to == row.Name) return;
            if (row.Kind == RackRowKind.Channel) Sequence(row, s => SequenceEdits.RenameChannel(s, row.Name, to), $"Renamed the channel {row.Name} to {to}.");
            else song.RenameBlock(row.Block, to);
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
            if (own.Length > 0) return char.IsAsciiDigit(own[0]) && !own.Contains("|>", StringComparison.Ordinal) ? own : string.Empty;
            return RollBake.WrittenNotes(shownOf, clip)?.Text ?? string.Empty;
        }

        /// <inheritdoc/>
        public string About(RackRow row)
        {
            if (row.Kind == RackRowKind.Channel) return row.Text.Length == 0 ? "no notes in this pattern" : "a formula: open the sequencer";
            if (row.Clip is { } clip) return $"the notes of {clip} are made by the build";
            return shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block) is { } node && PlaylistEditors.FileOf(node) is { Length: > 0 } file ? file : "No notes: this block makes its own sound";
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
                default:
                    int now = Swing(row);
                    ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
                    foreach (int percent in new[] { 0, 5, 10, 15, 20, 30, 40, 50, 60 })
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
        public int Swing(RackRow row) =>
            ChannelRack.SwingOf(shownOf?.Blocks.FirstOrDefault(b => b.Name == row.Block)?.Parameters.LastOrDefault(p => p.Name == SequencerSwing.Word)?.Value.Trim().Trim('"'));

        /// <inheritdoc/>
        public void SetOwnSwing(RackRow row, int? percent)
        {
            // the swing of the block again: its own goes
            int? own = percent == Swing(row) ? null : percent;
            string done = own is null ? $"{row.Name} has the swing of {row.Block}." : $"Swing of {row.Name}: {own}%.";
            if (row.Kind == RackRowKind.Channel) Sequence(row, s => SequenceEdits.SetChannel(s, row.Name, [(SequencerSwing.Word, own?.ToString(CultureInfo.InvariantCulture))]), done);
            else Voices(row, (voices, _) => [.. voices.Select((v, i) => i == row.Index ? v with { Swing = own ?? -1 } : v)], done);
        }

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
            if (song.session.ReadOnly) return ("This is an older state of the project", string.Empty);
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

            string? file = FileKinds.ProjectPath(song.session.ProjectRoot, path);
            if (file is null && FileKinds.KindOf(path, false) is { } kind) file = await song.CopyIntoProjectAsync(path, kind);
            if (file is null) return;   // the person was told why it was not copied
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            (bool replace, string? block, _) = ChannelRackSong.DropOf(View.Rows, row, file);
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
                MenuItem add = new() { Header = "New pattern..." };
                add.Click += (_, _) => NewPattern(row);
                menu.Items.Add(new Separator());
                menu.Items.Add(add);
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

        private void AddMenu()
        {
            ContextMenu menu = new() { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            void Item(ItemsControl to, string header, Action run)
            {
                MenuItem item = new() { Header = header };
                item.Click += (_, _) => run();
                to.Items.Add(item);
            }

            Item(menu, "Drum rack: kick, clap, hat and snare", () => song.MakeRack());
            MenuItem more = new() { Header = "Instrument" };
            foreach (string type in PlaylistChoices.SourceTypes(shownOf?.Spec ?? song.session.Spec)) Item(more, type, () => song.AddBlock(type));
            menu.Items.Add(more);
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
