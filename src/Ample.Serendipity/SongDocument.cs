using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the window needs from any open file: its path, whether it has unsaved changes, save, undo and redo, go to a line.</summary>
public interface IStudioDocument
{
    /// <summary>Gets the full path of the file.</summary>
    string Path { get; }

    /// <summary>Gets the text as it is in the editor now.</summary>
    string Text { get; }

    /// <summary>Gets whether the text differs from the file as it was read or last saved.</summary>
    bool Dirty { get; }

    /// <summary>Gets the problems of the last check (empty for a file that is not checked).</summary>
    IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Raised when <see cref="Dirty"/> changes.</summary>
    event Action? DirtyChanged;

    /// <summary>Raised with a line for the status bar.</summary>
    event Action<string>? StatusChanged;

    /// <summary>Writes the text into the file.</summary>
    Task SaveAsync();

    /// <summary>Undoes the last change.</summary>
    void Undo();

    /// <summary>Redoes the last undone change.</summary>
    void Redo();

    /// <summary>Shows the text at a line and column (1-based).</summary>
    void GoToLine(int line, int col);

    /// <summary>Gets or sets where the person is in the file (the caret, the scroll, the view); a reopened tab comes back there (H2, H4).</summary>
    DocumentPlace Place { get; set; }

    /// <summary>Applies the editor settings of the person to the editor of this document.</summary>
    /// <param name="settings">The settings.</param>
    void ApplyEditorSettings(EditorSettings settings);

    /// <summary>Applies the pause that ends a typing group (and writes the recovery draft).</summary>
    /// <param name="settings">The Redux settings.</param>
    void ApplyReduxSettings(ReduxSettings settings);

    /// <summary>Ends the typing group of this document, so what was typed so far reaches Redux (at a blur, a build, a save, a close).</summary>
    void FlushRedux();

    /// <summary>Writes the recovery draft now (the file is closed with "keep a draft"). Returns false when it could not be written.</summary>
    bool KeepDraft();

    /// <summary>The person closes the file without saving: the text that is thrown away goes to Redux first, and the draft is removed.</summary>
    void DiscardChanges();

    /// <summary>Puts the text of a recovery draft into the document as one change that can be undone.</summary>
    /// <param name="text">The text of the draft.</param>
    void RestoreDraft(string text);

    /// <summary>Puts an older text back (from AMPLE Redux) as one change that can be undone.</summary>
    /// <param name="text">The text.</param>
    /// <param name="description">What the change is called ("Restored AR-12 (after)").</param>
    void RestoreText(string text, string description);

    /// <summary>Notes that this text is now in the file (a save, or the file was read again).</summary>
    /// <param name="text">The text that is in the file.</param>
    void MarkSaved(string text);

    /// <summary>Puts the saved text of the file back as one change that Undo takes back (File > Revert); false when there is nothing to revert.</summary>
    /// <returns>True when the text changed.</returns>
    bool Revert();

    /// <summary>The person discards a recovery draft that was offered: its text goes to Redux first, then the draft is removed.</summary>
    /// <param name="draft">The draft.</param>
    void DiscardDraft(RecoveryDraft draft);

    /// <summary>Opens the find and replace bar in the text of this document (a song shows its Source view first).</summary>
    void ShowReplace();

    /// <summary>Runs a command of the source editor (IntelliSense, go to definition, references, rename, quick actions, format); false when it is not one.</summary>
    /// <param name="id">The command id of the key map.</param>
    /// <returns>True when the editor ran it.</returns>
    bool RunEditorCommand(string id);

    /// <summary>Stops the timers of the document (it is being closed).</summary>
    void Close();
}

/// <summary>
/// One open song (.amplet) as a document tab: its own text, undo and redo, the parsed song and the check timer, and five views on the same text
/// (Blocks, Source, Arrangement, Piano roll, Mixer) as small tabs at the bottom, like the Design/Code switch of Visual Studio.
/// </summary>
public sealed partial class SongDocument : UserControl, IStudioDocument
{
    private readonly StudioSession session;

    /// <summary>Gets the spec of the song: the one it was parsed with, else the project's.</summary>
    public SpecData Spec => Parsed?.Spec ?? session.Spec;

    // the priority of input, not lower: a screen that moves all the time must not hold the check up (UiTurn)
    private readonly DispatcherTimer checkTimer = UiTurn.Rest(TimeSpan.FromMilliseconds(400));

    private readonly Stack<UndoStep> undo = new(), redo = new();
    private readonly TabControl views;
    private readonly BlockGraphView board;
    private readonly CodeEditor editor;
    private readonly TimelineView timeline;
    private readonly PianoRollView roll;
    private readonly MixerView mixer;
    private readonly MixerFxRow mixerFx;
    private readonly PlaylistView playlist;
    private bool typing;              // the last change was typed and no pause (a check), edit, undo or redo came after it: the next key belongs to the same undo step
    private bool restoring;            // an undo or redo (or an edit of a view) is putting a text in: it is not a typed step
    private string savedText;          // the text as it is in the file
    private bool openingChecked;       // the first check after the song was opened has run (it chooses the Source view for a text that cannot be read into blocks)
    private bool wasDirty;
    private bool fitNext = true;       // the first board of a song is fitted into view (once the board has a size)
    private readonly VersionGate checks = new();
    private bool closed;

    internal long Revision { get; private set; }

    /// <summary>Gets the revision of the text that <see cref="Parsed"/> was made from (a parse that finishes later than an edit shows the text before that edit).</summary>
    internal long ParsedRevision { get; set; }
    private readonly StepRecorder recorder;
    private const double LightStep = 1.0 / 8;   // the lit set is worked out again every eighth of a bar
    private const double SilentLevel = 0.012;   // a block whose own sound is quieter than this is not lit
    private readonly BoardLightsLayer lights = new();
    private readonly CardMeterLayer cardMeters = new();   // F5.1: the level of a live block on its card
    private readonly BoardPlayheadLayer playhead = new();
    private ActivityGraph activityGraph = ActivityGraph.Empty;
    private IReadOnlyDictionary<string, WavePeaks> blockPeaks = new Dictionary<string, WavePeaks>();
    private long lightsStamp;
    private string lightsKey = string.Empty;
    private readonly DraftKeeper draftKeeper;
    private readonly string relativePath;
    private readonly DispatcherTimer reduxIdle = new() { Interval = TimeSpan.FromSeconds(2) };
    private string reduxText;          // the text as Redux last saw it (the 'before' of the next typing, also for undo)
    private string? checkedText;   // the text that Parsed and the views were made from (null before the first check)
    private bool viewsWhole;       // the check of checkedText filled every view; a newer change can stop it halfway, and then the same text is checked again
    private string? rollBlock;
    private string? rollWritten;   // a clip written with melody or chords that the roll shows read-only (it can be pinned, never edited)
    private IReadOnlyList<string>? rollSteps;   // NT18: the step of every note of a pipeline shown in the roll, or null
    private string rollMade = string.Empty;   // what that pipeline makes, as notes text
    private int rollBars = 4;
    private bool askedForBlock;   // the status line asks to choose a block; taken back once one is shown
    private string? pinnedRoll;                 // the block the piano roll keeps showing while another block is selected
    private TextBlock rollTitle = new();
    private TextBlock rollNote = new();
    private System.Windows.Controls.Primitives.ToggleButton rollPin = new();
    private Button rollCopy = new();
    private Button rollTools = new();
    private Button rollChoose = new();
    private ComboBox rollClips = new();
    private bool updatingClips;
    private List<string> clipNames = [];
    private System.Windows.Controls.Primitives.ToggleButton rollLanesToggle = new();
    private JamLanesView? rollLanes;
    private ScrollViewer rollLanesHost = new();
    private (string Chord, ChordVoicing Voicing)? stamp;   // the chord stamp while it is on
    // the MIDI file the roll shows read-only: Text is what the roll draws (plain notes), Copy keeps channel, bank and program, Take is the review's notes
    private (string Block, string Text, RollBars Meter, int Bars, string Copy, IReadOnlyList<ToolNote> Take)? rollFile;   // a MIDI file shown read-only in the roll
    private long rollFileTicket;
    private bool rollQuoted;

    /// <summary>Creates the document for a song of the project, with the text read from its file.</summary>
    /// <param name="session">The open project.</param>
    /// <param name="path">The full path of the song.</param>
    /// <param name="text">The text of the file.</param>
    public SongDocument(StudioSession session, string path, string text)
    {
        this.session = session;
        Path = path;
        savedText = text;
        relativePath = session.RelativePath(path);
        recorder = new StepRecorder(relativePath, session.Redux.Record);
        draftKeeper = new DraftKeeper(session.Drafts, relativePath);
        reduxText = text;
        reduxIdle.Tick += (_, _) =>
        {
            FlushRedux();   // a pause ends the typing group
            _ = draftKeeper.KeepLater(savedText, Text, Dirty);   // and writes the recovery draft (or removes it when there are no changes)
        };
        IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false) FlushRedux(); };   // leaving the document ends it too

        board = new BlockGraphView
        {
            Focusable = true,
            KodaTypeOf = name => Parsed?.Blocks.FirstOrDefault(b => b.Name == name)?.Type,
        };
        editor = new CodeEditor { BreakpointFile = path };   // the breakpoints of this file show in its gutter (BL6)
        timeline = new TimelineView { Focusable = true, KodaBars = KodaBars };
        roll = new PianoRollView();
        roll.PreviewMouseLeftButtonUp += (_, _) => { if (rollSteps is not null) rollNote.Text = NoteBake.WhyText(rollSteps, roll.SelectedIndexes); };
        roll.KeyUp += (_, _) => { if (rollSteps is not null) rollNote.Text = NoteBake.WhyText(rollSteps, roll.SelectedIndexes); };   // after Alt+A
        roll.EditRefused += () => StatusChanged?.Invoke(
            roll.ReadOnly ? "This roll only shows its notes: they are made by a pipeline, a melody or chords." : "The curve cannot take another point there.");
        mixer = new MixerView();
        mixer.OpenMain();   // a song opens with its last mixer; the list above the strips has the others
        mixerFx = new MixerFxRow(mixer);
        mixer.Spec = session.Spec;
        playlist = new PlaylistView { MarkersOf = Markers, KodaBars = KodaBars };
        views = new TabControl { Style = (Style)Application.Current.FindResource("DocumentViewTabs") };
        lights.Follow(board);
        Grid boardHost = new() { ClipToBounds = true };   // cards and llamas past the edge must not cover the view tabs
        boardHost.Children.Add(board);
        boardHost.Children.Add(lights);   // the play lights lie over the board and take no input
        cardMeters.Follow(board);
        boardHost.Children.Add(cardMeters);   // F5.1: the meters of the live blocks, over the cards, no input
        playhead.Follow(board);
        boardHost.Children.Add(playhead);   // the play position of a block that plays on its own
        boardHost.Children.Add(llamaLayer);   // plan S2: the llamas of the Delay Llama blocks float over the board
        boardHost.Children.Add(waitingNote);
        llamaLayer.StatusChanged += line => StatusChanged?.Invoke(line);
        llamaLayer.ScaleChanged += (block, scale) => EditSong(
            (t, _) => ViewEdits.Size(t, ViewSizes.LlamaKey(block), scale),
            $"The llama of {block} is {scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}× as big.");
        Checked += _ => llamaLayer.Refresh(Parsed, checkedText ?? editor.Text);
        WirePluginRescan();
        views.Items.Add(new TabItem { Header = "Blocks", Content = boardHost });
        DockPanel sourcePage = new() { LastChildFill = true };   // J1: the listening bar above the source
        DockPanel.SetDock(listenBar, Dock.Top);
        sourcePage.Children.Add(listenBar);
        sourcePage.Children.Add(KodaBarElement());   // R3: the inline draft of Koda, above the text
        sourcePage.Children.Add(editor);
        editor.Editor.TextArea.Caret.PositionChanged += (_, _) => CaretMoved?.Invoke();
        views.Items.Add(new TabItem { Header = "Source", Content = sourcePage });
        views.Items.Add(new TabItem { Header = "Arrangement", Content = WithTempoLane(timeline) });
        views.Items.Add(new TabItem { Header = "Piano roll", Content = BuildRollHost() });
        // the effect chips (E3) sit in a row under the strips
        views.Items.Add(new TabItem { Header = "Mixer", Content = new MixerPlace(mixer, new MixerPage(mixer, mixerFx, new MixerLearn(mixer, this))) });
        playlistTab = new TabItem { Header = "Playlist", Content = WithTempoLane(playlist) };
        views.Items.Add(playlistTab);   // plan L1: lines of the same song; it works its lines out only while shown
        timelineView = new StaleView(() => timeline.IsVisible, ShowTimeline);
        mixerView = new StaleView(() => mixer.IsVisible, ShowMixer);
        timeline.IsVisibleChanged += (_, e) => { if (e.NewValue is true) timelineView.Refresh(); };
        mixer.IsVisibleChanged += (_, e) => { if (e.NewValue is true) mixerView.Refresh(); };
        NameViewTabs();
        views.SelectionChanged += (_, e) => { if (ReferenceEquals(e.OriginalSource, views)) ViewShown?.Invoke(views.SelectedIndex); };   // Q3: the tips of a view
        void Name(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);
        Name(views, "Song views");
        Name(board, "Block board");
        Name(editor, "Source text");
        Name(timeline, "Arrangement");
        Name(roll, "Piano roll");
        Name(mixer, "Mixer");
        Name(playlist, "Playlist");
        views.SelectedIndex = 0;
        Content = views;
        ApplyLayout();   // the lanes view, when that is the layout of the person or of the project (SongDocument.Lanes.cs)
        if (StartupTrace.On) Loaded += (_, _) => StartupTrace.Mark("song tab visible (its view Loaded)");

        editor.Text = text;
        editor.TextChanged += EditorTextChanged;
        // IntelliSense and the rest, answered in-process by the language lib; a migration fix is checked when it is chosen
        editor.Assist = new SongLanguage(session.Spec, session.Parse, session.NoteOptions) { SettingHints = session.SettingHints, MigrationFix = session.MigrationFix };
        editor.ConfirmMigration = ConfirmMigrationAsync;
        editor.TextReplaced += (next, description) => ApplyEdit((_, _) => (next, null), description);   // a rename, fix or format is one change that can be undone
        editor.AssistStatus += line => StatusChanged?.Invoke(line);
        editor.NoteLineEditRequested += OpenMelodyEditorAt;
        WireValuePlay();   // Play and Loop of the hover of a value
        editor.ShowOnBoardRequested += name =>
        {
            // as the web: with errors the board may not be the song, so the text stays at the definition and says why
            if (Diagnostics.Any(d => d.Severity == Ample.Language.Severity.Error) || Parsed?.Blocks.Any(b => b.Name == name) != true)
            {
                editor.RunCommand("go-definition");
                StatusChanged?.Invoke("The song has errors, so the board may not show " + name + ": here is its definition.");
                return;
            }

            views.SelectedIndex = 0;   // the Blocks view
            board.ShowBlock(name);
            board.Focus();
            StatusChanged?.Invoke("Shown on the board: " + name + ".");
        };
        editor.IgnoreRequested += d =>
        {
            ignored.Add(SourceDiagnostics.IgnoreKey(d, checkedText ?? string.Empty));   // hidden for this session; the song is not changed
            ShowProblems();
            StatusChanged?.Invoke(d.Code + " is hidden until the Studio closes; the song is not changed (the menu has Show ignored).");
        };
        editor.ShowIgnoredRequested += () =>
        {
            ignored.Clear();
            ShowProblems();
            StatusChanged?.Invoke("The ignored warnings and notes show again.");
        };
        editor.AskKodaRequested += () => AskKodaRequested?.Invoke();
        editor.OpenRollRequested += line => OpenRollAt(line);
        editor.NotesEditorAt = line => PatternsAt(line) is not null ? "Open in Patterns View" : RollableAt(line) is not null ? "Open in Piano Roll" : null;
        editor.ClipNoteActions = NotesActionsAt;
        board.AskKodaRequested += () => AskKodaRequested?.Invoke();
        editor.CheckOutputRequested += () => new TextDialog(
            "ample check",
            "This is what the command line tool prints for this text.",
            SourceDiagnostics.CheckOutput(System.IO.Path.GetFileName(Path), allProblems))
        { Owner = Window.GetWindow(this) }.ShowDialog();
        editor.OpenElsewhere += target => OpenFileAt?.Invoke(target);
        checkTimer.Tick += async (_, _) => { checkTimer.Stop(); typing = false; await CheckNowAsync(); };

        board.AllowDrop = true;
        ShowReadOnly();   // a song of an older state (SongDocument.ReadOnly.cs)
        board.TypeDropped += (type, at) => { looseDrop = AltHeld; TypeDropped?.Invoke(type, at); looseDrop = false; };
        board.FileDropped += (path, at, on) => _ = DropFileAsync(path, at, on, alone: AltHeld);
        board.BlockMoved += MoveBlock;
        board.BlocksMoved += MoveBlocks;
        board.GroupExpandRequested += (id, on) => ExpandGroup(id, on);
        board.GroupPortsRequested += (id, on) => CollapsePorts(id, on);
        board.GroupKeys = GroupKey;
        board.GroupCardItems = GroupCardItems;
        board.BlockOpened += node =>
        {
            if (node.Type == BlockGraph.GroupCardType) OpenGroup(node.Name);
            else if (!node.IsGroupPart) OpenBlock(node.Name);
        };
        board.SourceRequested += node => { if (!node.IsGroupPart) GoToLine(node.Line + 1, 1); };
        board.EditorRequested += node => { if (!node.IsGroupPart) OpenBlockEditor(node.Name); };
        board.OpensEditor = () => StudioBehaviour.Of("block.open") == "editor";
        board.BlockAvatarRequested += name => { llamaLayer.Toggle(name); board.InvalidateVisual(); };
        board.AvatarOut = name => llamaLayer.Out.Contains(name);
        board.SelectionChanged += BoardChose;
        board.ChosenAgain += block => { if (!IsGroupName(block)) ChosenAgain?.Invoke(); };
        board.HiddenChosen += ChooseHidden;
        board.LinkRequested += Connect;
        board.LinkRemoveRequested += Disconnect;
        board.BlockRemoveRequested += RemoveBlock;
        board.BlockRenameRequested += AskBlockName;
        board.BoardCommandRequested += id => RunBoardCommand(id);
        board.PinRequested += (blocks, on) => EditSong((text, _) => ViewEdits.Pin(text, blocks, on), on ? $"Pinned {string.Join(", ", blocks)}." : $"Unpinned {string.Join(", ", blocks)}.");
        board.ArrangeRequested += ArrangeBlocks;
        board.ArrangeBoardRequested += ArrangeBoard;
        board.AddMenu = at => AddMenu?.Invoke(at);
        board.MoreBlockItems = node =>
            [.. ShowItems(node.Name, "Board"), .. ListenItems(node), .. LlamaItems(node), .. PluginMenu(node), .. MelodyItems(node), .. DrumVoiceItems(node), .. SynthItems(node), .. OplItems(node),
                .. SamplerItems(node), .. TrackerItems(node), .. FadeItems(node),
                .. GroupItems(node), .. BakeItems(node), .. ComponentItems(node), .. EditorItems(node), .. HelpItems(node.Type)];
        board.ColourItem = blocks => ColourItem(blocks);
        board.CardFace = CardFaceOf;   // F5: the dials of a component on its card (SongDocument.Editors.cs)
        board.CardDialChanged += (block, property, value) =>
        {
            long before = Revision;
            ApplyEdit(
                (doc, text) => Edits.SetParameter(doc, block, property, value) is { Ok: true } r ? (Edits.Apply(text, r.Edits), null) : (null, $"{property} of {block} could not be set."),
                $"{block}: {property} {value}");
            if (Revision == before) board.DialNotWritten(block, property);   // refused: the dial shows the written value again
        };
        board.CardDialMoved += (block, property, value) => FuseChainHost.Preview(block, property, value);   // heard while it turns when it runs live
        board.CrumbClicked += level => { if (level == 0) OpenGroup(null); };   // one level of groups, as on the web
        board.BlockEnableRequested += SwitchBlock;
        board.BlockPlayRequested += node => BlockPlayRequested?.Invoke(node.Name, null);   // the play button of a card plays the block on its own (again: stop)
        board.BlockScrubbed += (node, part) => BlockPlayRequested?.Invoke(node.Name, part);
        board.BlockFailureRequested += node => BlockFailureRequested?.Invoke(node.Name);
        board.SizeChanged += (_, _) => FitWhenReady();
        board.IsVisibleChanged += (_, e) =>
        {
            // a block that was chosen in another view is in view when the board is shown
            if (e.NewValue is true && !fitNext && board.SelectedBlock is { } chosen) board.BringIntoView([chosen]);
        };
        timeline.TextRevision = () => Revision;
        timeline.ReadNow = () => ShowTimeline(Model);
        timeline.SongNow = () => Model;
        timeline.Said += Say;
        timeline.PartChanged += MoveClip;
        timeline.PartRemoveRequested += RemoveClip;
        timeline.SeekRequested += bar => SeekRequested?.Invoke(bar);
        timeline.AllowDrop = true;   // B7: a sound dropped on the arrangement plays from the bar it lands on
        timeline.FileDropped += (path, bar) => _ = DropFileAsync(path, new Point(420, 330), null, bar);
        timeline.SliceChanged += (from, to) => ApplyEdit(   // the master slice (plan C2): written on the last master block as one change
            (_, text) => MasterSlice.Write(text, from, to, session.Parse),
            from is null && to is null ? "Cleared the master slice." : $"Master slice: bars {from} to {(to is { } last ? $"{last}" : "the end")}.");
        timeline.LoopChanged += range =>
        {
            roll.SetLoop(range);   // one loop for the song: the arrangement and the piano rolls show the same bars
            playlist.SetLoop(range);
            tracksView?.SetLoop(range);
            floatRoll?.SetLoop(range);
            FollowTempoLanes();
            LoopChanged?.Invoke(range);
        };
        // the clips and sections of the arrangement (plan/native-studio-gaps.md C3, C4, C5, C7): each change is one edit of the text, so Undo and Redux get it
        timeline.TimingRequested += AskClipTiming;
        timeline.ClipSplitRequested += (block, part, bar) =>
            ApplyEdit((doc, t) => TimelineClipEdits.Split(doc, t, block, part, bar, SplitContext(doc, t)), $"Split clip {part + 1} of {block} at bar {bar}.");
        timeline.ClipCopyRequested += (block, part) =>
            ApplyEdit((doc, t) => TimelineClipEdits.CopyAfter(doc, t, block, part), $"Copied clip {part + 1} of {block} to the bars after it.");
        timeline.ClipPlayRequested += block => BlockPlayRequested?.Invoke(block, null);   // the lane button and Ctrl+Enter play the block on its own (again: stop)
        timeline.SectionsEdited += edit => EditSong((t, _) => edit(t), "Changed the sections of the song.");
        timeline.BlockOpened += OpenBlock;
        timeline.SourceRequested += ShowBlockSource;
        timeline.SelectionChanged += name => { if (name is not null) board.SelectBlock(name); };
        roll.NotesChanged += RollNotesChanged;
        WireRollRuler(roll);
        roll.NotePreviewRequested += pitch => _ = PreviewNoteAsync(pitch);
        roll.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && stamp is not null) { StopStamp(); e.Handled = true; }
        };
        mixer.Song = this;   // its menus (MixerView.Menu.cs)
        mixer.ParameterChanged += SetParameter;
        mixer.LaneCopyRequested += CopyLane;
        mixer.BlocksPasteRequested += StartPaste;
        mixerFx.SongEdited += (edit, done) => EditSong(edit, done);
        mixerFx.Song = this;
        mixerFx.HoldsTurn = (block, name, value) => HoldsKnob(block, [(name, value)]);
        mixerFx.BlockChosen += name => board.SelectBlock(name);   // Properties shows the block and its panel (F4)
        mixerFx.Document = this;
        mixerFx.Show(() => Parsed, session.Spec);
        board.DialMenuRequested += (name, property) => LearnMenu.Fill(BlockGraphView.OpenMenuAtPointer(), new LearnTarget(name, property));
        WirePlaylist();

        _ = CheckNowAsync();
    }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => editor.Text;

    /// <summary>Gets the source editor (tests read its caret and foldings).</summary>
    internal CodeEditor SourceEditor => editor;

    /// <inheritdoc/>
    public bool Dirty => editor.Text != savedText;

    /// <summary>Raised when a block got another name: the one of before and the new one.</summary>
    internal event Action<string, string>? BlockRenamed;

    /// <summary>Gets a value indicating whether <see cref="Parsed"/> is of the text as it is now.</summary>
    internal bool IsSettled => Parsed is not null && checkedText == editor.Text;

    /// <summary>Gets the song of the text as it is now; read again when it was changed since the last check.</summary>
    internal AmpleDocument Model => Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);

    /// <summary>
    /// Gets the song as the views show it now (the last check), as its text has it, or null before the first check. Not for sound: a block of an older song is read here
    /// with the defaults of now. What makes sound takes <see cref="AsPlayed"/>.
    /// </summary>
    public AmpleDocument? Parsed { get; private set; }

    /// <summary>
    /// Gets the song of <see cref="Parsed"/> as the build reads it (<see cref="AmpleVersions.ForBuild"/>), for what makes sound: the same text and lines, an older song with
    /// the words that keep its sound.
    /// </summary>
    internal AmpleDocument? AsPlayed { get; private set; }

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics { get; private set; } = Array.Empty<Diagnostic>();

    /// <summary>Where the thing Koda looks at is, in the coordinates of <paramref name="layer"/>: the card of the block on the board (Blocks view), or the selected text (Source view).</summary>
    /// <summary>
    /// Koda is pointed at a point of the window: the block under it on the board, or the line under it in the Source view, is selected and named (null when there is
    /// nothing there). A line of code is named as "line N".
    /// </summary>
    /// <param name="inWindow">The point in the window.</param>
    /// <param name="window">The window.</param>
    /// <returns>The block or the line, or null.</returns>
    public string? KodaAim(Point inWindow, Visual window)
    {
        ArgumentNullException.ThrowIfNull(window);
        try
        {
            if (views.SelectedIndex == 0 && board.IsVisible && board.BlockAt(window.TransformToVisual(board).Transform(inWindow)) is { } block)
            {
                board.SelectBlock(block);
                return block;
            }

            if (views.SelectedIndex == 1 && editor.Editor.IsVisible
                && editor.Editor.GetPositionFromPoint(window.TransformToVisual(editor.Editor).Transform(inWindow)) is { } position)
            {
                ICSharpCode.AvalonEdit.Document.DocumentLine line = editor.Editor.Document.GetLineByNumber(position.Line);
                editor.Editor.Select(line.Offset, line.Length);
                return "line " + position.Line.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        catch (InvalidOperationException)
        {
            // the document is in another window: nothing there
        }

        return null;
    }

    public Rect? KodaTarget(string block, bool selection, Visual layer)
    {
        try
        {
            if (views.SelectedIndex == 0 && block.Length > 0 && board.IsVisible && board.CardRectInView(block) is { } card) return board.TransformToVisual(layer).TransformBounds(card);
            if (views.SelectedIndex == 1 && selection && editor.SelectionRect() is { } text) return editor.TransformToVisual(layer).TransformBounds(text);
        }
        catch (InvalidOperationException)
        {
            // not in the same window (a document that was dragged out): no line
        }

        return null;
    }

    /// <summary>The person asked Koda about the block or the text in view (from the context menu of the board or of the source).</summary>
    public event Action? AskKodaRequested;

    /// <summary>The files of the project a file parameter can point to (relative paths, filtered by the extensions it accepts).</summary>
    /// <summary>Gets how the project shows the parameters of a block type (<c>blockType/parameter</c> to the words of its line); empty when it says nothing.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyDictionary<string, string> ProjectParameterUi()
    {
        string file = System.IO.Path.Combine(session.ProjectRoot, Ample.Storage.Projects.ProjectLayout.AmpleFolder, Ample.Storage.Projects.ProjectLayout.ProjectFile);
        try
        {
            return System.IO.File.Exists(file) ? Ample.Storage.Projects.ProjectFile.Load(file).Settings.ParameterUi : new Dictionary<string, string>();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            return new Dictionary<string, string>();
        }
    }

    public IReadOnlyList<string> ProjectFiles(IReadOnlyList<string>? accept) => ProjectFileList.For(session.ProjectRoot, accept);

    /// <summary>Gets the text that is selected in the source editor (empty when none).</summary>
    public string SelectedSource => editor.Editor.SelectedText ?? string.Empty;

    /// <summary>Gets the chosen block (<see cref="ChosenBlock"/>), or null.</summary>
    public BlockNode? SelectedNode => ChosenBlock is { } name ? Parsed?.Blocks.FirstOrDefault(b => b.Name == name) : null;

    /// <inheritdoc/>
    public DocumentPlace Place
    {
        get => editor.PlaceOf(ViewIndex);
        set
        {
            ViewIndex = value.View;
            editor.ShowPlace(value);
        }
    }
    /// <summary>Raised when another view of the song is shown (its index, as <see cref="ViewIndex"/>).</summary>
    public event Action<int>? ViewShown;

    /// <summary>Gets or sets the view that shows (0 Blocks, 1 Source, 2 Arrangement, 3 Piano roll, 4 Mixer, 5 Playlist, 6 the lanes with the rack chosen).</summary>
    public int ViewIndex
    {
        get => ShownView;
        set
        {
            if (ShowLaneOf(value)) return;   // the playlist and the mixer stand in the lanes view while the song has one
            int index = Math.Clamp(value, 0, PlaylistIndex);
            if (views.Items[index] is TabItem { Visibility: not Visibility.Visible }) return;   // a hidden tab (the Playlist, by the setting) is not chosen
            views.SelectedIndex = index;
        }
    }

    /// <inheritdoc/>
    public event Action? DirtyChanged;

    /// <summary>Raised after every change of the text (typing, undo, or an edit made in a view).</summary>
    public event Action? TextChanged;

    /// <summary>The cursor of the source moved (J1 listens to the block under it).</summary>
    public event Action? CaretMoved;

    /// <summary>Gets the listening bar of the source (J1).</summary>
    public ListenBar Listen => listenBar;

    /// <summary>Gets the line of the cursor in the source (1-based).</summary>
    public int CaretLine => editor.Editor.TextArea.Caret.Line;

    private readonly ListenBar listenBar = new();

    /// <summary>Raised after a check with the problems of the text.</summary>
    public event Action<IReadOnlyList<Diagnostic>>? Checked;

    /// <summary>Raised when the song is closed (its controls windows close with it).</summary>
    public event Action? Closed;

    /// <summary>Raised when all the controls of a block are asked for in a window of their own (plan B12): the block.</summary>
    public event Action<string>? ControlsWindowRequested;

    /// <summary>Raised when the chosen block changes (its name, or null).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>The block that was chosen already was clicked again on the board: the keys go back to it from a sound set.</summary>
    public event Action? ChosenAgain;

    /// <summary>Raised when a bar of the arrangement was clicked to play from (1-based, with a fraction).</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Raised when a right click with the Play tool of the roll asks to pause.</summary>
    public event Action? PauseRequested;

    /// <summary>Raised when the loop range of the arrangement is set or cleared (null).</summary>
    public event Action<LoopRange?>? LoopChanged;

    /// <summary>Gets the loop range that is set on the arrangement, or null.</summary>
    public LoopRange? Loop => timeline.Loop;

    /// <summary>Sets or clears the loop range of the arrangement without raising <see cref="LoopChanged"/>.</summary>
    /// <param name="range">The range, or null.</param>
    public void SetLoop(LoopRange? range)
    {
        timeline.SetLoop(range);
        roll.SetLoop(range);
        floatRoll?.SetLoop(range);
        playlist.SetLoop(range);
        tracksView?.SetLoop(range);
        FollowTempoLanes();
    }

    private double quantizeStrength = 1;

    // the ruler of a piano roll: a drag sets the loop of the song (the same loop as the arrangement), a right click clears it, a click moves the play position
    private void WireRollRuler(PianoRollView view)
    {
        view.LoopRequested += range =>
        {
            SetLoop(range);
            LoopChanged?.Invoke(range);
        };
        view.SeekRequested += bar => SeekRequested?.Invoke(bar);
        view.StopRequested += () => PauseRequested?.Invoke();
    }

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <summary>Sets a parameter of a block (from the properties or the piano roll).</summary>
    /// <summary>
    /// A file or folder dropped on the board, as the web does (web/lib/file-kinds.mjs): on a block with a parameter that takes it, that parameter points at it; elsewhere a block
    /// of the right type is made there with the path. A file from outside the project is copied into the folder of its kind first (never over a file).
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="at">The board point.</param>
    /// <param name="onBlock">The block it was dropped on, or null.</param>
    /// <param name="atBar">B7: the bar it was dropped on in the arrangement (the block then plays from there, as long as the sound lasts), or null for the board.</param>
    /// <param name="alone">True to leave a new sound unconnected (Alt was held).</param>
    /// <returns>When it is done.</returns>
    public async Task DropFileAsync(string path, Point at, string? onBlock, int? atBar = null, bool alone = false, bool connect = false)
    {
        if (Refused("Add a file")) return;
        if (onBlock is null && MidiImport.IsMidi(path))
        {
            await ImportMidiAsync(path, at);   // a MIDI file on the board or the arrangement is imported (its tracks become blocks), not only pointed at
            return;
        }

        if (onBlock is null && Tracker.TrackerModuleDocument.Is(path))
        {
            TrackerImportRequested?.Invoke(path);   // a module can come in as itself, as a text or as tracks: the person says which
            return;
        }

        bool folder = System.IO.Directory.Exists(path);
        FileKindInfo? kind = FileKinds.KindOf(path, folder);
        if (Parsed is not { } model || kind is null)
        {
            StatusChanged?.Invoke($"{System.IO.Path.GetFileName(path)}: no block reads this kind of file.");
            return;
        }

        SpecData spec = model.Spec ?? session.Spec;
        string? project = PathInSong(path);
        string? onParam = onBlock is not null && model.Blocks.FirstOrDefault(b => b.Name == onBlock) is { } target
            && ComponentTemplates.For(model, target, spec) is { } template
            ? template.ParameterSpecs.Values.FirstOrDefault(p => FileKinds.Accepts(p, kind))?.Name
            : null;
        IReadOnlyList<(string Block, string Param)> makers = FileKinds.BlocksFor(kind, spec.Templates.Values);
        if (onParam is null && makers.Count == 0)
        {
            StatusChanged?.Invoke($"{System.IO.Path.GetFileName(path)}: a {kind.Label.ToLowerInvariant()} makes no block here.");
            return;
        }

        if (project is null)
        {
            if (folder)
            {
                StatusChanged?.Invoke("Copy the folder into the project first; a kit is read from the project.");
                return;
            }

            project = await CopyIntoProjectAsync(path, kind);
            if (project is null) return;
        }

        string value = FileKinds.FormatValue(project);
        if (onBlock is not null && onParam is not null)
        {
            SetParameter(onBlock, onParam, value);
            return;
        }

        (string type, string param) = makers[0];
        // B7: a sound dropped on the arrangement plays from that bar for as long as it lasts (its length read off the window's thread)
        int bars = 1;
        if (atBar is not null && kind.Id == "audio")
        {
            ProjectInfo? line = model.Project;
            int from = Math.Max(1, atBar.Value);
            string root = session.ProjectRoot, relative = project;
            bool pack = relative.StartsWith("pack:", StringComparison.Ordinal);
            bars = await Task.Run(() => SongTime.BarsOf(line, pack ? SoundSeconds(path) : SoundSeconds(root, relative), from));
        }

        string fileName = System.IO.Path.GetFileName(project);
        string? block = null, where = null;
        ApplyEdit(
            (doc, text) =>
            {
                // B7: the block is named after the file (valid and free), not after its type
                string name = FileBlocks.BlockNameForFile(fileName, kind.Id, doc.Blocks.Select(b => b.Name).ToHashSet(StringComparer.Ordinal));
                (string? added, string? error, string? made) = BlockGraph.AddedAs(
                    doc, doc.Spec ?? session.Spec, text, type, name, at.X - (BlockGraph.NodeWidth / 2), at.Y - 14);
                if (added is null || made is null) return (null, error ?? $"A {type} block could not be added.");
                EditResult set = Edits.SetParameter(session.Parse(added), made, param, value);
                if (!set.Ok) return (null, set.Error ?? $"{made} could not read {project}.");
                string withFile = Edits.Apply(added, set.Edits);
                block = made;
                if (atBar is not { } bar)
                {
                    (string routed, where) = Routed(withFile, made, alone, connect);
                    return (routed, null);
                }

                EditResult placed = Edits.SetParts(session.Parse(withFile), made, [new Part(Math.Clamp(bar, 1, TimelineEdits.MaxBar), bars, string.Empty)]);
                if (!placed.Ok) return (null, placed.Error ?? $"{made} could not be placed at bar {bar}.");
                (string both, where) = Routed(Edits.Apply(withFile, placed.Edits), made, alone, connect);   // the block, its file, its bars and its cable are one change
                return (both, null);
            },
            atBar is { } from1 ? $"Added {Grammar.A(type)} block for {project} at bar {from1}." : $"Added {Grammar.A(type)} block for {project}.");
        if (block is not null && where is not null) Announce(block, where);
    }

    /// <summary>
    /// The blocks of the song that can point at a project file (G4, the web's "Point a block at it"): every block with a parameter that takes the file's kind, as
    /// the block and the parameter. Empty for a file outside the project, a kind no parameter takes, or a song that does not read.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <returns>The block and parameter pairs, in the order of the song.</returns>
    public IReadOnlyList<(string Block, string Param)> PointTargets(string path)
    {
        bool folder = System.IO.Directory.Exists(path);
        if (Parsed is not { } model || FileKinds.KindOf(path, folder) is not { } kind || FileKinds.ProjectPath(session.ProjectRoot, path) is null) return [];
        SpecData spec = model.Spec ?? session.Spec;
        List<(string, string)> found = [];
        foreach (BlockNode block in model.Blocks)
        {
            if (ComponentTemplates.For(model, block, spec) is not { } template) continue;
            foreach (TemplateParameterSpec p in template.ParameterSpecs.Values)
            {
                if (FileKinds.Accepts(p, kind)) found.Add((block.Name, p.Name));
            }
        }

        return found;
    }

    /// <summary>Points a parameter of a block at a project file (G4): one change of the text that Undo takes back.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter that takes the file.</param>
    /// <param name="path">The full path of the file (inside the project).</param>
    public void PointAt(string block, string parameter, string path)
    {
        if (FileKinds.ProjectPath(session.ProjectRoot, path) is not { } project)
        {
            StatusChanged?.Invoke($"{System.IO.Path.GetFileName(path)} is not inside the project.");
            return;
        }

        SetParameter(block, parameter, FileKinds.FormatValue(project));
        StatusChanged?.Invoke($"{block}: {parameter} is now {project}");
    }

    // copies a file from outside into the upload folder of its kind (never over a file) off the window's thread; the project path, or null with the reason in the status bar
    // the length of a sound of the project in seconds, or 0 when it cannot be read here (the part is then one bar long)
    // a file of the project, or one of an installed pack, as a block writes it; null for any other file
    private string? PathInSong(string path) =>
        FileKinds.ProjectPath(session.ProjectRoot, path) ?? (SoundShelf.PackValue(session.ProjectRoot, path) is { } pack ? SoundShelf.FileValue(pack) : null);

    private static double SoundSeconds(string root, string relative)
    {
        try
        {
            return SoundSeconds(ProjectPathRules.Resolve(root, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static double SoundSeconds(string full)
    {
        try
        {
            using NAudio.Wave.WaveStream sound = Playback.SoundFiles.Open(full);
            return sound.TotalTime.TotalSeconds;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or Ample.Core.Abstractions.AmpleException)
        {
            return 0;
        }
    }

    // B7: asks where a file from outside goes: a folder of the project (project path, "" for its root), or null for Cancel; a folder picked in the system
    // dialog must be inside the project and not private (decided on the resolved path, never on the text)
    private string? AskCopyFolder(Window owner, string name, FileKindInfo kind)
    {
        string songFolder = ProjectPathRules.RelativeOf(session.ProjectRoot, System.IO.Path.GetDirectoryName(Path) ?? session.ProjectRoot) ?? string.Empty;
        IReadOnlyList<string> folders = FileBlocks.CopyFolders(kind, songFolder);
        List<string> answers = [.. folders.Select(f => "Into " + FileBlocks.FolderLabel(f)), "Another folder of the project…", "Cancel"];
        int answer = ChoiceDialog.Ask(owner, "Copy into the project", $"{name} is outside the project. A block reads files of the project: where should the copy go?", answers);
        if (answer < folders.Count) return folders[answer];
        if (answer != folders.Count) return null;
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "A folder of the project for " + name, InitialDirectory = session.ProjectRoot, Multiselect = false };
        if (dialog.ShowDialog(owner) != true) return null;
        string? chosen = string.Equals(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(dialog.FolderName)),
            System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(session.ProjectRoot)), StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : FileKinds.ProjectPath(session.ProjectRoot, dialog.FolderName);
        if (chosen is null || Ample.Audio.IO.ProjectPath.IsPrivate(chosen))
        {
            StatusChanged?.Invoke("That folder is not a folder of the project: nothing is written outside the project.");
            return null;
        }

        return chosen;
    }

    // copies a file from outside into a folder the person chose (never over a file without asking) off the window's thread; the project path, or null with the reason
    private async Task<string?> CopyIntoProjectAsync(string path, FileKindInfo kind)
    {
        if (Refused("Copy a file into the project")) return null;
        // F1: a taken name asks Overwrite / Keep both / Cancel, as the file picker and the web's upload do (FilePickerCopy checks the place again at the write)
        string name = System.IO.Path.GetFileName(path);
        Window? owner = Window.GetWindow(this);
        // B7: the person chooses where the copy goes (the folder of its kind, the song's folder, the project folder or another folder of the project)
        string? folder = owner is null ? null : AskCopyFolder(owner, name, kind);
        if (owner is not null && folder is null)
        {
            StatusChanged?.Invoke($"{name} was not copied into the project.");
            return null;
        }

        StatusChanged?.Invoke($"Copying {name} into the project…");
        bool overwrote = false;
        (string? project, string? problem) = await FilePickerCopy.CopyAsync(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, path, kind,
            plan =>
            {
                CopyChoice choice = FilePickerCopy.ChoiceOf(owner is null ? -1 : ChoiceDialog.Ask(owner, "File already exists",
                    FilePickerCopy.Question(plan, new System.IO.FileInfo(plan.Full).Length, new System.IO.FileInfo(path).Length), FilePickerCopy.Answers));
                overwrote = choice == CopyChoice.Overwrite;
                return choice;
            },
            DateTime.UtcNow,
            folder);
        if (project is null) StatusChanged?.Invoke(problem ?? $"{name} was not copied into the project.");
        else if (overwrote) session.RecordProject($"Overwrote {project} with {name} from outside the project");   // F1: the web's "Overwrite and record" (Redux keeps the step)
        return project;
    }

    /// <summary>
    /// The system file dialog of a file parameter (plan F1): a file inside the project is used where it is; a file outside is copied into the upload folder of its kind first
    /// (as the web's upload: a taken name asks overwrite or keep both, <see cref="FilePickerCopy"/>), then the parameter points at the copy. One change that Undo takes back.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The file parameter.</param>
    /// <param name="accept">The extensions it takes, or null for any.</param>
    /// <param name="owner">The window the dialog belongs to.</param>
    /// <param name="into">The project folder a file from outside is copied into; null for the upload folder of its kind.</param>
    /// <returns>When it is done.</returns>
    public async Task BrowseFileAsync(string block, string parameter, IReadOnlyList<string>? accept, Window? owner, string? into = null)
    {
        if (Refused("Choose a file")) return;
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = $"{block}: choose a file for {parameter}",
            Filter = FileDialogFilter(accept),
            InitialDirectory = session.ProjectRoot,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(owner) != true) return;
        string path = dialog.FileName;
        string? project = FileKinds.ProjectPath(session.ProjectRoot, path);
        if (project is null)
        {
            if (FileKinds.KindOf(path) is not { } kind)
            {
                StatusChanged?.Invoke($"{System.IO.Path.GetFileName(path)}: no block reads this kind of file, so it is not copied into the project.");
                return;
            }

            // a taken name asks overwrite or keep both, as the web's upload (Z7)
            StatusChanged?.Invoke($"Copying {System.IO.Path.GetFileName(path)} into the project…");
            bool overwrote = false;
            (project, string? problem) = await FilePickerCopy.CopyAsync(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, path, kind,
                plan =>
                {
                    CopyChoice choice = FilePickerCopy.ChoiceOf(owner is null ? -1 : ChoiceDialog.Ask(owner, "File already exists",
                        FilePickerCopy.Question(plan, new System.IO.FileInfo(plan.Full).Length, new System.IO.FileInfo(path).Length), FilePickerCopy.Answers));
                    overwrote = choice == CopyChoice.Overwrite;
                    return choice;
                },
                DateTime.UtcNow,
                into);
            if (project is null)
            {
                StatusChanged?.Invoke(problem ?? "Nothing was copied.");
                return;
            }

            if (overwrote) session.RecordProject($"Overwrote {project} with {System.IO.Path.GetFileName(path)} from outside the project");   // F1: overwrite and record
        }

        SetParameter(block, parameter, FileKinds.FormatValue(project));
    }

    /// <summary>
    /// F1: makes a new folder in the project (its path from the project folder, one level or more), then asks for a file for the parameter; a file from outside is
    /// copied into that folder.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The file parameter.</param>
    /// <param name="accept">The extensions it takes.</param>
    /// <param name="folder">The new folder, from the project folder.</param>
    /// <param name="owner">The window.</param>
    /// <returns>When it is done.</returns>
    public async Task BrowseIntoNewFolderAsync(string block, string parameter, IReadOnlyList<string>? accept, string folder, Window? owner)
    {
        if (await MakeFolderAsync(folder) is { } made) await BrowseFileAsync(block, parameter, accept, owner, made);
    }

    /// <summary>Makes a folder and the folders above it that are missing, each through the same command as the Project panel; null when it may not be made.</summary>
    /// <param name="folder">The folder, from the project folder.</param>
    /// <returns>The folder, or null.</returns>
    public async Task<string?> MakeFolderAsync(string folder)
    {
        if (Refused("Make a folder")) return null;
        string[] parts = (folder ?? string.Empty).Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;
        string at = string.Empty;
        try
        {
            foreach (string part in parts)
            {
                string next = at.Length == 0 ? part : at + "/" + part;
                if (!System.IO.Directory.Exists(Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, next)))
                {
                    await session.CreateFolderAsync(at, part);
                }

                at = next;
            }
        }
        catch (Exception exception) when (exception is Ample.Core.Abstractions.AmpleException or System.IO.IOException or UnauthorizedAccessException)
        {
            StatusChanged?.Invoke("The folder could not be made: " + exception.Message);
            return null;
        }

        StatusChanged?.Invoke("Made the folder " + at + ".");
        return at;
    }

    /// <summary>The filter of the system file dialog for the extensions a parameter takes (the accepted ones first, then all files).</summary>
    /// <param name="accept">The extensions, with or without the dot.</param>
    public static string FileDialogFilter(IReadOnlyList<string>? accept)
    {
        IEnumerable<string> given = (accept ?? []).Where(a => !string.IsNullOrWhiteSpace(a));
        string[] patterns = [.. given.Select(a => "*." + a.Trim().TrimStart('.').ToLowerInvariant()).Where(p => p.All(c => c != ';' && c != '|')).Distinct()];
        return patterns.Length == 0 ? "All files (*.*)|*.*" : $"Accepted files ({string.Join(", ", patterns)})|{string.Join(';', patterns)}|All files (*.*)|*.*";
    }

    /// <summary>Sets several parameters of a block as one change that Undo takes back (an effect panel's handle that moves a gain and a corner together).</summary>
    /// <param name="block">The block.</param>
    /// <param name="changes">The parameters and their values as written.</param>
    public void SetParameters(string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0 || HoldsKnob(block, changes)) return;
        if (changes.Count == 1)
        {
            SetParameter(block, changes[0].Name, changes[0].Value);
            return;
        }

        ApplyEdit(
            (doc, text) => Edits.WithParameters(doc, text, block, changes, session.Parse, session.Spec),   // D4: no parse per value on the UI thread
            Changed(block, changes));
        if (IsSettled) CurveTurns.Refused(block, changes);
    }

    /// <summary>What the status line says of changed values: the values as long as they are short, and not the text of a whole pattern or a list of points.</summary>
    /// <param name="block">The block.</param>
    /// <param name="changes">The parameters and their values.</param>
    /// <returns>For example "bass gain -3 dB" or "beat: patterns changed".</returns>
    internal static string Changed(string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        const int Most = 40;
        string values = string.Join(", ", changes.Select(c => $"{c.Name} {c.Value}"));
        return changes.All(c => c.Value.Length <= Most) && values.Length <= 2 * Most ? $"{block} {values}" : $"{block}: {string.Join(", ", changes.Select(c => c.Name))} changed";
    }

    /// <summary>Takes a parameter line away (the template's default applies again): one change that Undo takes back.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    public void RemoveParameter(string block, string name) => ApplyEdit(
        (doc, text) => Edits.RemoveParameter(doc, block, name) is { Ok: true } r ? (Edits.Apply(text, r.Edits), null) : (null, $"{block} {name} could not be cleared."),
        $"{block}: no {name}");

    /// <summary>Writes the tempo of the song into its composition line (plan F3), as one change that Undo takes back.</summary>
    /// <param name="typed">The tempo as typed.</param>
    /// <returns>Whether the song has that tempo now; a refusal is in the status line.</returns>
    public bool SetSongTempo(string typed)
    {
        (double tempo, string? error) = TempoTyping.Read(typed);
        if (error is null) return EditSong((text, context) => SongTempoEdits.Set(text, context, tempo), $"Tempo {TempoTyping.Text(tempo)}") is not null || SongTempoIs(tempo);
        StatusChanged?.Invoke(error);
        return false;
    }

    // the edit says nothing when the song had the tempo already
    // song-clock-ok: the tempo of the composition line is what was typed
    private bool SongTempoIs(double tempo) => ParsedNow().Project?.Tempo == tempo;

    /// <summary>Writes the meter of the song into its composition line (plan F3), as one change that Undo takes back.</summary>
    /// <param name="typed">The meter as typed (3/4).</param>
    public void SetSongMeter(string typed) => ApplyEdit((doc, text) => SongProjectLine.WithMeter(doc, text, typed), $"Meter {typed.Trim()}");

    /// <summary>Lets another block drive the key input of a block (a compressor's sidechain, plan F2), or none: one change that Undo takes back.</summary>
    /// <param name="block">The block with the key input.</param>
    /// <param name="from">The block whose sound drives it, or null.</param>
    public void SetSidechain(string block, string? from) => EditSong(
        (text, context) => KeyEdits.Set(text, context, block, from),
        from is null ? $"{block}: no sidechain" : $"{block} is keyed by {from}.");

    /// <summary>The folder of the project.</summary>
    public string ProjectRoot => session.ProjectRoot;

    /// <summary>Sets the tint of a block, or takes it away (null): one change of the source that Undo and Redux see.</summary>
    /// <param name="block">The block.</param>
    /// <param name="tint">A tint name, or null.</param>
    public void SetTint(string block, string? tint) => ApplyEdit(
        (doc, text) => (tint is null ? Edits.RemoveParameter(doc, block, "tint") : Edits.SetParameter(doc, block, "tint", BlockTints.Written(tint))) is { Ok: true } r
            ? (Edits.Apply(text, r.Edits), null)
            : (null, $"The tint of {block} could not be changed."),
        tint is null ? $"{block}: no tint" : $"{block} tint {tint}");

    /// <summary>The tint a block has now, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The name of the tint.</returns>
    internal string? TintNow(string block) =>
        BlockTints.NameOf(ModelNow().Blocks.FirstOrDefault(b => b.Name == block)?.Parameters.LastOrDefault(p => p.Name == "tint")?.Value) is { Length: > 0 } tint ? tint : null;

    /// <summary>Gives a block a name and a tint as one change.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">Its name after it.</param>
    /// <param name="tint">Its tint after it, or null for none.</param>
    internal void NameAndTint(string block, string name, string? tint)
    {
        bool coloured = tint != TintNow(block);
        if (name == block)
        {
            if (coloured) SetTint(block, tint);
            return;
        }

        if (!coloured)
        {
            RenameBlock(block, name);
            return;
        }

        SongEditResult? made = EditSong(
            (text, context) =>
            {
                SongEditResult painted = Tinted(text, context, block, tint);
                return painted.Ok ? SongEditResult.From(painted.Text!, Edits.RenameBlock(context.Parse(painted.Text!), block, name, Spec)) : painted;
            },
            $"Renamed {block} to {name}.");
        if (made is null) return;
        BlockRenamed?.Invoke(block, name);
        board.SelectBlock(name);
    }

    // the name of a line of the Playlist and the colour of its sound, as one change
    private void NameAndTintLine(string block, string? name, bool renamed, string coloured, string? tint) => EditSong(
        (text, context) =>
        {
            SongEditResult made = renamed ? ViewEdits.LineName(text, block, name) : SongEditResult.Of(text);
            return made.Ok && tint != TintNow(coloured) ? Tinted(made.Text!, context, coloured, tint) : made;
        },
        renamed ? $"Renamed the line of {block}." : $"The line of {block} has another colour.");

    private static SongEditResult Tinted(string text, SongEditContext context, string block, string? tint) => SongEditResult.From(
        text, tint is null ? Edits.RemoveParameter(context.Parse(text), block, "tint") : Edits.SetParameter(context.Parse(text), block, "tint", BlockTints.Written(tint)));

    // a knob that a recording holds back, or that is turned on a parameter with a curve: heard, not written
    private bool HoldsKnob(string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        if (!KnobTape.Holds(this, block, changes)) return CurveTurns.Holds(this, block, changes);
        foreach ((string name, _) in changes) CurveTurns.Kept(block, name);   // that movement is the take's: a number that is typed later is no knob
        return true;
    }

    public void SetParameter(string block, string name, string value)
    {
        if (HoldsKnob(block, [(name, value)])) return;
        ApplyEdit((doc, text) => BlockGraph.WithParameter(doc, text, block, name, value, session.Spec), Changed(block, [(name, value)]));
        if (IsSettled) CurveTurns.Refused(block, [(name, value)]);
    }

    private bool looseDrop;   // a drop with Alt: the block that is added now stays unconnected

    /// <summary>Adds a block of a type and selects it: where it was dropped, else on a free place near the middle of the view. A sound is connected to the mixer in the same change.</summary>
    /// <param name="type">The type.</param>
    /// <param name="version">The version of a component, or null.</param>
    /// <param name="where">Where it was dropped on the board, or null.</param>
    /// <param name="stay">Whether the view that is shown stays: it was asked for in the rack.</param>
    public void AddBlock(string type, string? version = null, Point? where = null, bool stay = false)
    {
        string? name = null, note = null;
        bool alone = looseDrop;
        ApplyEdit(
            (doc, text) =>
            {
                // where the person dropped it, else the middle of the view; with "Connect new sounds" on a free place there, so that no card lies on another one
                Point corner = where is null && StudioBehaviour.Of("sound.connect") == "on"
                    ? FreeSpot(doc, type) : new Point((where ?? board.ViewCentre).X - (BlockGraph.NodeWidth / 2), (where ?? board.ViewCentre).Y - 30);
                (string? next, string? error, string? made) = BlockGraph.Added(doc, doc.Spec ?? session.Spec, text, type, corner.X, corner.Y, version);
                name = made;
                if (next is null || made is null) return (next, error);
                (string routed, note) = Routed(next, made, alone);
                return (routed, null);
            },
            $"Added {Grammar.A(type)} block.");
        if (stay)
        {
            if (name is not null) Dispatcher.BeginInvoke(() => board.SelectBlock(name), DispatcherPriority.ApplicationIdle);
            return;
        }

        views.SelectedIndex = 0;
        if (name is not null) Announce(name, note);
    }

    /// <summary>
    /// K5: adds a midi-clip with the notes of a hum (bar:beat:length:pitch:velocity entries) and its length in bars, in the middle of the board, selected; one change.
    /// </summary>
    /// <param name="notes">The notes text (<c>HumTranscriber.NotesText</c>).</param>
    /// <param name="bars">The bars the clip lasts.</param>
    public void AddHummedClip(string notes, int bars)
    {
        Point at = board.ViewCentre;
        string? name = null;
        ApplyEdit(
            (doc, text) =>
            {
                (string? added, string? error, string? made) = BlockGraph.Added(doc, doc.Spec ?? session.Spec, text, "midi-clip", at.X - (BlockGraph.NodeWidth / 2), at.Y - 30);
                if (added is null || made is null) return (null, error ?? "A midi-clip could not be added.");
                name = made;
                AmpleDocument next = session.Parse(added);
                string notesValue = System.Text.Json.JsonSerializer.Serialize(notes);
                // D4: the notes and the length from one parse; a length that cannot be written leaves the notes, as before
                string barsValue = Math.Clamp(bars, 1, 999).ToString(System.Globalization.CultureInfo.InvariantCulture);
                (string? both, _) = Edits.WithParameters(next, added, made, [("notes", notesValue), ("bars", barsValue)], session.Parse);
                if (both is not null) return (both, null);
                EditResult set = Edits.SetParameter(next, made, "notes", notesValue);
                return set.Ok ? (Edits.Apply(added, set.Edits), null) : (null, set.Error ?? "The hummed notes could not be written.");
            },
            "Added a midi-clip with the hummed notes.");
        views.SelectedIndex = 0;
        if (name is not null) Dispatcher.BeginInvoke(() => board.SelectBlock(name), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Adds an instance of a component. A component the song already sees is added like any block type; one of a project file the song does not import yet
    /// gets its import line first, and a built-in one is only named (ComponentEmbedding.AddImport, the same edit as the web Studio's library).
    /// </summary>
    public void AddComponent(ComponentEntry component, Point? where = null)
    {
        if (component.ImportPath is null && !component.BuiltIn) { AddBlock(component.Name, component.Version, where); return; }
        string? made = null;
        ApplyEdit(
            (_, text) =>
            {
                ComponentImportAdd added = ComponentEmbedding.AddImport(text, component.ImportPath ?? component.Name, component.Name, addBlock: true, session.Spec, builtIn: component.BuiltIn, version: component.Version);
                made = added.Block;
                if (!added.Ok) return (null, added.Message);
                // dropped on the board: the new card goes where it was dropped (an import line has no place of its own)
                string next = where is { } at && added.Block is { } name ? BlockGraph.Placed(added.SongText, name, at.X, at.Y, session.Parse) : added.SongText;
                return (next, null);
            },
            $"Added the component {component.Name}.");
        views.SelectedIndex = 0;
        if (made is not null) Dispatcher.BeginInvoke(() => board.SelectBlock(made), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Raised when a Toolbox item is dropped on the board: its type (or component key) and the board position.</summary>
    public event Action<string, Point>? TypeDropped;

    /// <summary>Applies the control scheme of the settings to the boards of this song.</summary>
    /// <param name="controls">The settings.</param>
    public void ApplyControls(ControlSettings controls)
    {
        ArgumentNullException.ThrowIfNull(controls);
        bool web = WorkflowRules.Scheme(controls.BoardScheme, StudioBehaviour.Of(WorkflowRules.Mouse)) == ControlSettings.WebScheme;
        board.WebControls = web;
        timeline.WebControls = web;   // the same scheme in every editor of the song
        roll.WebControls = PianoRollView.WebControlsDefault = web;   // a roll that is made later (a channel of a sequencer) begins with them
        roll.QuantizeStrength = PianoRollView.QuantizeStrengthDefault = controls.QuantizeStrength / 100;
        if (floatRoll is not null)
        {
            floatRoll.WebControls = web;
            floatRoll.QuantizeStrength = controls.QuantizeStrength / 100;
        }

        quantizeStrength = controls.QuantizeStrength / 100;
        webControls = web;
    }

    private bool webControls;   // for a piano roll window that opens later

    /// <summary>Shows or hides the waveforms on the blocks of the board.</summary>
    /// <param name="shown">True to show them.</param>
    public void ShowWaveforms(bool shown)
    {
        board.ShowWaveforms = shown;
        board.InvalidateVisual();
    }

    /// <summary>Shows or hides the waveforms on the clips of the arrangement.</summary>
    /// <param name="shown">True to show them.</param>
    public void ShowClipWaveforms(bool shown) => timeline.ShowWaveforms(shown);

    /// <summary>For a picture: gives the view that shows the keyboard focus and presses keys in it, as a person would.</summary>
    /// <param name="keys">The keys.</param>
    public void PressForPicture(params Key[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        UIElement target = views.SelectedIndex switch { 2 => timeline, 4 => mixer, 5 => playlist, _ => board };
        ShotFocus.Pretend(target);   // a picture run has no keyboard focus: the logical focus stands in
        PresentationSource? source = PresentationSource.FromVisual(target);
        if (source is null) return;
        foreach (Key key in keys) target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    /// <summary>Gives the control lanes of the arrangement the curves of the song that was built (plan C1).</summary>
    /// <param name="curves">The curve by block name.</param>
    public void SetControlCurves(IReadOnlyDictionary<string, ControlLine> curves)
    {
        timeline.SetControlCurves(curves, Parsed?.Project?.Tempo ?? 120);
        playlist.SetControlCurves(curves, Parsed?.Project?.Tempo ?? 120);   // the lane rows of the Playlist (L1)
    }

    /// <summary>Shows the part of the master's waveform that is read so far in the Playlist (the whole one follows with <see cref="SetWaveforms"/>).</summary>
    /// <param name="master">The master's peaks so far.</param>
    public void ShowMasterSoFar(WavePeaks master) => playlist.SetWaveforms(new Dictionary<string, WavePeaks> { [string.Empty] = master }, Parsed?.Project?.Tempo ?? 120);

    /// <summary>Gives the board and the arrangement the waveforms of the blocks of the song that was built.</summary>
    /// <param name="peaks">The waveform by block name.</param>
    public void SetWaveforms(IReadOnlyDictionary<string, WavePeaks> peaks)
    {
        blockPeaks = peaks;   // the play lights follow the loudness of each block's own sound
        lightsStamp++;
        board.SetWaveforms(peaks);
        timeline.SetWaveforms(peaks, Parsed?.Project?.Tempo ?? 120);   // the clips too: a block's sound runs on the song's time
        playlist.SetWaveforms(peaks, Parsed?.Project?.Tempo ?? 120);
        RefreshLanes();
    }

    // a block that is gone takes its waveform along: a new block of that name starts without one, not with the sound of the block before it
    private void DropWaveformsOfGoneBlocks(AmpleDocument doc, IReadOnlyList<Diagnostic> found)
    {
        if (blockPeaks.Count == 0 || found.Any(d => d.Severity == Severity.Error && DiagnosticKinds.BreaksGraph(d.Code))) return;   // half typed: the blocks come back
        Dictionary<string, WavePeaks> left = WavesOf(blockPeaks, doc);
        if (left.Count < blockPeaks.Count) SetWaveforms(left);
    }

    /// <summary>The waveforms of the blocks that a song has, with that of the master (the empty name).</summary>
    /// <param name="peaks">The waveforms by block name.</param>
    /// <param name="doc">The song.</param>
    /// <returns>What stays.</returns>
    internal static Dictionary<string, WavePeaks> WavesOf(IReadOnlyDictionary<string, WavePeaks> peaks, AmpleDocument doc)
    {
        HashSet<string> names = [.. doc.Blocks.Select(b => b.Name), .. doc.Uses.Select(u => u.Instance), string.Empty];
        return peaks.Where(p => names.Contains(p.Key) || names.Contains(p.Key.Split('/')[0])).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }

    /// <summary>The waveform of the sound that comes into a block (the block its audio input reads, from the last build), or null.</summary>
    /// <param name="block">The block.</param>
    public WavePeaks? InputPeaks(string block)
    {
        BlockNode? node = Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        FromLine? from = node?.Froms.FirstOrDefault(f => f.Input is "audio" or "in") ?? node?.Froms.FirstOrDefault();
        return from is not null && blockPeaks.TryGetValue(from.Block, out WavePeaks? peaks) ? peaks : null;
    }

    /// <summary>Adds the waveform of one block (a block that was built on its own to play it) to the waveforms the cards and clips show.</summary>
    /// <param name="block">The block.</param>
    /// <param name="peaks">Its waveform.</param>
    public void AddWaveform(string block, WavePeaks peaks)
    {
        Dictionary<string, WavePeaks> all = blockPeaks is null ? new(StringComparer.Ordinal) : new(blockPeaks, StringComparer.Ordinal);
        all[block] = peaks;
        SetWaveforms(all);
    }

    /// <inheritdoc/>
    public void FlushRedux()
    {
        reduxIdle.Stop();
        recorder.FlushTyping();
    }

    /// <summary>A build of this song starts: what was typed goes to Redux first, then the moment with the text that is built.</summary>
    public void RecordBuild()
    {
        reduxIdle.Stop();
        recorder.Marker(ReduxKind.Build, "Built", Text, Revision);
    }

    /// <inheritdoc/>
    public bool KeepDraft()
    {
        FlushRedux();
        return draftKeeper.KeepNow(savedText, editor.Text, Dirty);
    }

    /// <inheritdoc/>
    public void DiscardChanges()
    {
        FlushRedux();
        if (Dirty) session.Redux.Record(new ReduxStep(ReduxKind.CloseWithChanges, relativePath, "Closed without saving",
            Guid.NewGuid().ToString("N"), Revision, savedText, editor.Text, DateTimeOffset.UtcNow));
        draftKeeper.KeepNow(savedText, savedText, false);
    }

    /// <inheritdoc/>
    public void RestoreDraft(string text) => RestoreText(text, "Restored the recovery draft.");

    /// <inheritdoc/>
    public void RestoreText(string text, string description) => ApplyEdit((_, _) => (text, null), description);

    /// <inheritdoc/>
    public bool Revert()
    {
        if (!Dirty) return false;
        RestoreText(savedText, "Reverted to the saved text (Undo brings the changes back).");
        if (!Dirty) draftKeeper.KeepNow(savedText, savedText, false);   // now, and not after the pause: a Studio that ends in between must not offer the text again
        return true;
    }

    /// <inheritdoc/>
    public void DiscardDraft(RecoveryDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (Refused("Discard a draft")) return;
        session.Redux.Record(new ReduxStep(ReduxKind.Draft, relativePath, "Discarded a recovery draft", Guid.NewGuid().ToString("N"), Revision, editor.Text, draft.Text, DateTimeOffset.UtcNow));
        draftKeeper.KeepNow(savedText, savedText, false);
    }

    /// <inheritdoc/>
    public void ApplyEditorSettings(EditorSettings settings) => editor.ApplySettings(settings);

    /// <inheritdoc/>
    public void ApplyReduxSettings(ReduxSettings settings) => reduxIdle.Interval = TimeSpan.FromSeconds((settings ?? new ReduxSettings()).TypingPauseSeconds);

    /// <inheritdoc/>
    public bool RunEditorCommand(string id) => id.StartsWith("board-", StringComparison.Ordinal) ? RunBoardCommand(id) : editor.RunCommand(id);

    /// <summary>Raised when a definition is in another file of the project (an imported component).</summary>
    public event Action<CodeTarget>? OpenFileAt;

    /// <inheritdoc/>
    public void ShowReplace()
    {
        views.SelectedIndex = 1;   // the Source view
        editor.ShowReplace(editor.Editor.SelectedText);
    }

    /// <summary>Selects a block on the board by name (null: none).</summary>
    public void SelectBlock(string? block)
    {
        board.SelectBlock(block);
        if (block is null && chosen is not null) BoardChose(null);   // a block without a card was not the board's to let go
    }

    /// <inheritdoc/>
    public void Undo()
    {
        if (Refused("Undo")) return;
        if (undo.Count == 0) { StatusChanged?.Invoke("Nothing to undo."); return; }
        Step(undo, redo, back: true);
    }

    /// <inheritdoc/>
    public void Redo()
    {
        if (Refused("Redo")) return;
        if (redo.Count == 0) { StatusChanged?.Invoke("Nothing to redo."); return; }
        Step(redo, undo, back: false);
    }

    // one step from one stack to the other: a text of the song, or a change of a file that it reads (SongDocument.Files.cs)
    private void Step(Stack<UndoStep> from, Stack<UndoStep> to, bool back)
    {
        UndoStep step = from.Pop();
        if (step.File is { } file)
        {
            if (StepFile(file, back)) to.Push(step);
            return;
        }

        to.Push(new UndoStep(editor.Text));
        Restore(step.Text!, back ? "Undone." : "Redone.");
    }

    /// <inheritdoc/>
    public async Task SaveAsync()
    {
        if (Refused("Save")) return;
        FlushRedux();
        string text = editor.Text;
        await session.SaveFileAsync(Path, text);   // through the black box journal
        MarkSaved(text);
        StatusChanged?.Invoke("Saved " + System.IO.Path.GetFileName(Path) + ".");
    }

    /// <summary>Notes that this text is now in the file (a build saves the song too).</summary>
    public void MarkSaved(string text)
    {
        savedText = text;
        GroupsSaved(text);   // the Studio's older groups go aside once the song on disk holds them
        NotifyDirty();
        _ = draftKeeper.KeepLater(savedText, editor.Text, Dirty);   // saved: the draft goes (or follows what was typed since)
    }

    /// <summary>Goes to the line of the source where a block is written (H7: from a failed block in the Build Log to its line); false when the song has no such block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>Whether the block was found.</returns>
    public bool GoToBlockSource(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } found) return false;
        GoToLine(found.Line + 1, 1);   // a block counts its lines from 0
        return true;
    }

    /// <inheritdoc/>
    public void GoToLine(int line, int col)
    {
        views.SelectedIndex = 1;
        Dispatcher.BeginInvoke(() =>
        {
            int at = Math.Clamp(line, 1, Math.Max(1, editor.LineCount));
            int start = editor.GetCharacterIndexFromLineIndex(at - 1);
            editor.Focus();
            editor.CaretIndex = Math.Min(editor.Text.Length, Math.Max(0, start) + Math.Max(0, col - 1));
            editor.ScrollToLine(at - 1);
        }, DispatcherPriority.Loaded);
    }

    private IReadOnlyDictionary<string, ControlLine> reductions = new Dictionary<string, ControlLine>();

    /// <summary>Keeps the <c>reduction</c> output of the compressors with sections of the song that was built (the compressor panel shows it at the play position).</summary>
    /// <param name="curves">The curve by block name.</param>
    public void SetReductionCurves(IReadOnlyDictionary<string, ControlLine> curves) => reductions = curves ?? throw new ArgumentNullException(nameof(curves));

    /// <summary>Gets the reduction in dB of a compressor's built take at a time (seconds from bar 1), or null when the block has none or the time is outside it.</summary>
    /// <param name="block">The compressor.</param>
    /// <param name="seconds">The time, or null.</param>
    /// <returns>The reduction, positive when turned down.</returns>
    public double? ReductionAt(string block, double? seconds)
    {
        if (seconds is not { } at || !reductions.TryGetValue(block, out ControlLine? line) || line.Values.Length == 0 || Parsed?.Project is not { Tempo: > 0 } p) return null;
        return SongPlaces.Changes(p) ? line.ValueInCurve(at - SongPlaces.SecondsAt(p, line.FirstBar)) : line.ValueAt(at, p.BeatsPerBar * 60.0 / p.Tempo);
    }

    /// <summary>Gets where the song plays now in seconds from bar 1 (null: it does not play), from the last play bar (F9.1).</summary>
    public double? PlaySeconds => lastPlayBar is { } bar && Parsed?.Project is { Tempo: > 0 } p ? Math.Max(0, SongPlaces.SecondsAt(p, bar)) : null;

    private double? lastPlayBar;

    /// <summary>Raised each time the play bar is set (a panel with a meter that follows the song listens while it is shown).</summary>
    public event Action? PlayMoved;

    /// <summary>Sets the bar that plays now (or null): the board, the arrangement and the piano roll show it.</summary>
    public void SetPlayBar(double? bar)
    {
        lastPlayBar = bar;
        ShowHeard(bar is { } now ? new HeardPlace(now, null, null) : null);
        PlayMoved?.Invoke();
        FollowTempoLanes();
        board.SetPlayBar(bar);
        timeline.SetPlayBar(bar);
        playlist.SetPlayBar(bar);
        tracksView?.SetPlayBar(bar);
        roll.SetPlayBar(bar);
        floatRoll?.SetPlayBar(bar);
        if (bar is null) { mixer.ClearLevels(); playlist.ShowGroupLevels(); }
        if (ManyLines.Choice == Ample.Storage.Projects.ProjectManyLines.Sounding) mixer.ShowSounding(playlist.SoundingBlocks);
    }

    /// <summary>Shows where the next Play starts in every view of the song, or nothing at bar 1. The song itself is not changed.</summary>
    /// <param name="bar">The bar, or null.</param>
    public void SetStartBar(int? bar)
    {
        SetPlayBar(bar);
        ShowHeard(null);   // it is a place, no sound
    }

    /// <summary>Gets the blocks the play lights show now (for a test and a picture).</summary>
    public IReadOnlyCollection<string> LitBlocks => lights.LitBlocks;

    /// <summary>R3: how loud a block is now by the play lights: null while the lights show nothing, 0 when it does not sound.</summary>
    internal double? LitLevel(string block) =>
        lights.LitBlocks.Count == 0 ? null : !lights.LitBlocks.Contains(block) ? 0 : litLevels.TryGetValue(block, out double level) ? level : 0.5;

    private IReadOnlyDictionary<string, double> litLevels = new Dictionary<string, double>();

    // shows the element at this opacity; when it fades, it is gone half a second after the first three
    internal static void Fade(UIElement element, double opacity, bool fades)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = opacity;
        if (!fades) return;
        element.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(opacity, 0, TimeSpan.FromSeconds(0.5)) { BeginTime = TimeSpan.FromSeconds(3) });
    }

    // top right over the board, taking no input
    private readonly TextBlock waitingNote = new()
    {
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 10, 16, 0),
        FontSize = 20,
        Foreground = Brushes.White,
        Visibility = Visibility.Collapsed,
    };

    /// <summary>Names the place the playing waits for on the board, or hides it (null).</summary>
    /// <param name="text">The text.</param>
    /// <param name="fades">Whether it goes away by itself after three seconds.</param>
    public void SetWaiting(string? text, bool fades = false)
    {
        Fade(waitingNote, 0.75, fades);
        waitingNote.Text = text ?? string.Empty;
        waitingNote.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Moves the play lights to a bar of the song that plays (null puts them out: stopped, switched off, or the text was edited since the build). The lit set is worked out again only
    /// every eighth of a bar, as in the browser; between those moments only the animations of the lights run.
    /// </summary>
    /// <param name="bar">The song bar (1-based, fractional), or null.</param>
    /// <param name="seconds">The playback time (for the phase of the motions).</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    public void SetLights(double? bar, double seconds, double tempo, double beatsPerBar) => SetLights(bar, seconds, tempo, beatsPerBar, null);

    /// <summary>
    /// Lights a block that plays on its own and what feeds it, at the place in the song its take is at (null: lights out). The tempo and the meter are those of the song text.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="takeSeconds">The length of its take.</param>
    /// <param name="position">The position in its take (seconds).</param>
    public void SetSoloLights(string? block, double takeSeconds, double position)
    {
        ProjectInfo? line = Parsed?.Project;
        double tempo = line?.Tempo is { } t and > 0 ? t : 120;
        int beats = 4;
        if (block is null)
        {
            SetLights(null, 0, tempo, beats, null);
            return;
        }

        double bar = SoloBarOf(block, takeSeconds, position);
        SetLights(bar, SongPlaces.Changes(line) ? SongPlaces.SecondsAt(line, bar) : (bar - 1) * BlockActivity.SecondsPerBar(tempo, beats), tempo, beats, block);
    }

    private void SetLights(double? bar, double seconds, double tempo, double beatsPerBar, string? only)
    {
        int beats = Math.Max(1, (int)Math.Round(beatsPerBar));
        if (bar is not { } now)
        {
            if (lightsKey.Length > 0) lights.Clear();
            lightsKey = string.Empty;
            return;
        }

        string key = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Floor(now / LightStep)}|{lightsStamp}|{tempo}|{only}");
        if (key == lightsKey) return;
        lightsKey = key;
        ActivityState lit = BlockActivity.Activity(activityGraph, now);
        HashSet<string> nodes = [.. lit.Nodes];
        if (only is not null) nodes.IntersectWith(BlockActivity.ChainOf(activityGraph, only));   // a block on its own: only it and what feeds it
        Dictionary<string, double> levels = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<(int At, int Length)>> parts = activityGraph.Nodes.GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Parts, StringComparer.Ordinal);
        foreach (string id in lit.Nodes)
        {
            // a block with sound of its own dims while it is quiet, and goes dark under the silent threshold
            if (blockPeaks.GetValueOrDefault(id) is not { } peaks) continue;
            double? level = SongPlaces.Changes(Parsed?.Project)
                ? BlockActivity.LevelAt(peaks, now, Parsed!.Project!, 0.5, parts.GetValueOrDefault(id))
                : BlockActivity.LevelAt(peaks, now, tempo, 1, 0.5, parts.GetValueOrDefault(id), beats);
            if (level is not { } l) continue;
            if (l < SilentLevel) nodes.Remove(id);
            else levels[id] = l;
        }

        static string FromOf(string k) => k[..k.IndexOf(':', StringComparison.Ordinal)];
        static string ToOf(string k) => k[(k.IndexOf('>', StringComparison.Ordinal) + 1)..k.LastIndexOf(':')];
        HashSet<string> links = [.. lit.Links.Where(k => nodes.Contains(FromOf(k)) && nodes.Contains(ToOf(k)))];
        Dictionary<string, string> types = activityGraph.Nodes.GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);
        foreach ((string card, double level) in groupLights ? BlockGroups.LitCards(shownBoard, nodes, levels) : new Dictionary<string, double>())
        {
            nodes.Add(card);   // a group card glows with its loudest block: its blocks are not drawn
            levels[card] = level;
            types[card] = BlockGraph.GroupCardType;
        }

        litLevels = new Dictionary<string, double>(levels);
        lights.Show(new ActivityState(nodes, links), activityGraph.Links, types, levels, 60.0 / (tempo > 0 ? tempo : 120), seconds);
    }

    /// <summary>Sets the level of what plays now (0..1, the peak of the last buffer played; 0 when nothing plays): the mixer's master meter shows it.</summary>
    public void SetMasterLevel(float peak) => mixer.SetMasterLevel(peak);

    /// <summary>Gives the mixer what the master of the last build measures (its loudness; null clears it).</summary>
    public void SetMasterMeasure(MasterMeasure? measure) => mixer.SetMasterMeasure(measure);

    /// <summary>Picture mode: opens a mixer of the song.</summary>
    /// <param name="name">The mixer, or "all" for every mixer beside each other.</param>
    internal void OpenMixerForPicture(string name)
    {
        mixerView.Refresh();
        mixer.OpenMixer(name == "all" ? null : name);
    }

    /// <summary>Picture mode: gives the mixer a measured master and starts a pan drag on the first lane, so the picture shows the knob and the value label.</summary>
    public void MixerForPicture()
    {
        mixerView.Refresh();
        mixer.ShowForPicture();
    }

    /// <summary>Gives the mixer the lane envelopes of the built song.</summary>
    public void SetLaneEnvelopes(Dictionary<(string Mixer, int Index), float[]> envelopes) => mixer.SetLaneEnvelopes(envelopes);

    /// <summary>Gives the mixer the level envelope of one lane, as soon as it is read.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="envelope">Its peaks.</param>
    internal void SetLaneEnvelope(LaneSource lane, float[] envelope) => mixer.SetLaneEnvelope((lane.Mixer, lane.Index), envelope);

    /// <summary>Gets the mixer in view, or null when all of them are.</summary>
    internal string? OpenedMixer => mixer.OpenedMixer;

    /// <summary>
    /// Moves the meters of the mixer and of the closed groups in the Playlist while the song plays live (Fuse, Pulse): the strips from the tree that plays, the master from
    /// the output.
    /// </summary>
    /// <param name="master">The peak of the output now.</param>
    internal void SetLiveLevels(float master)
    {
        mixer.SetMasterLevel(master);
        mixer.SetLiveLanes(FuseChainHost.LaneMeter, System.Diagnostics.Stopwatch.GetTimestamp());
        playlist.ShowGroupLevels();
    }

    /// <summary>Gets the level the master strip of the mixer shows now (a test).</summary>
    internal float MasterLevel => mixer.MasterLevel;

    /// <summary>Gets the level a strip of the mixer shows now (a test).</summary>
    internal float LaneLevel(string name, int lane) => mixer.LaneLevel(name, lane);

    /// <summary>Moves the lane meters of the mixer to a playback position.</summary>
    public void SetLanePosition(TimeSpan at)
    {
        mixer.SetLanePosition(at);
        playlist.ShowGroupLevels();
        if (llamaLayer.Out.Count > 0) llamaLayer.Sing(SongPlaces.QuartersAt(Parsed?.Project, SongPlaces.BarsAt(Parsed?.Project, at.TotalSeconds)));   // the llamas sing along (S2)
    }

    private readonly LlamaLayer llamaLayer = new();

    /// <summary>S2: the llamas learn where the card of their block is, for the rope.</summary>
    internal void WireLlamaBlocks() => llamaLayer.BlockBox = block => board.CardRectInView(block);

    /// <summary>Gets the layer of the llama avatars over the board (plan S2).</summary>
    internal LlamaLayer Llamas => llamaLayer;

    /// <summary>Shows the board and fits every block into view.</summary>
    public void Fit()
    {
        views.SelectedIndex = 0;
        // the board has its size only after the tab is shown
        Dispatcher.BeginInvoke(() => board.Fit(), DispatcherPriority.Loaded);
    }

    /// <inheritdoc/>
    public void Close()
    {
        FlushRedux();
        closed = true;
        UnwirePluginRescan();
        StopRollPreview();   // a Play from the tab roll has a timer and listens to the output: both end with the song
        rollWindow?.Close();
        checks.Next();
        checkStop.Cancel();
        checkTimer.Stop();
        Closed?.Invoke();
    }

    private void EditorTextChanged(object? sender, EventArgs e)
    {
        // typing (or any change that is not a graphical edit, an undo or a redo) is grouped for Redux; the group ends after a pause
        string current = editor.Text, before = reduxText;
        if (!restoring && !string.Equals(current, reduxText, StringComparison.Ordinal))
        {
            if (editor.TakePendingStep() is { } moment) recorder.Moment(moment.Kind, moment.Description, reduxText, current, Revision + 1);
            else recorder.Typed(reduxText, current, Revision + 1);
            reduxIdle.Stop();
            reduxIdle.Start();
        }

        reduxText = current;
        if (!closed)
        {
            reduxIdle.Stop();   // every change (also a graphical edit, an undo) waits for the pause that writes the draft
            reduxIdle.Start();
        }

        // Typing is one undo step until a pause (the check that follows it). What the Studio writes itself (an edit, an undo, a redo) keeps its own step and ends the
        // group. This goes by what happened, not by whether a check has run or waits: a key before the first check, or right after an Undo, is a step too, and it
        // clears redo, or a Redo would throw away what was typed
        if (restoring) typing = false;
        else if (current != before)
        {
            if (!typing && (undo.Count == 0 || undo.Peek().Text != before)) undo.Push(new UndoStep(before));
            typing = true;
            redo.Clear();
        }

        checks.Next();
        Revision++;
        NotifyDirty();
        try
        {
            TextChanged?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // AvalonEdit raises this inside TextDocument.EndUpdate and puts its update count down only after the handlers: a throw that left here kept the
            // document in an update for good, so it raised no change again and typing reached neither undo nor Redux (D5, issue 2524). The failure goes on
            // after the editor's change has ended: to the Studio's own write that caused it (Replace), else to the dispatcher, as before.
            subscriberFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
            if (!restoring) Dispatcher.BeginInvoke(RethrowSubscriberFailure);
        }
        finally
        {
            // also when a subscriber threw (D5, issue 2524): the new text is checked, so the problems, the model and undo follow it
            if (!closed)
            {
                checkTimer.Stop();
                checkTimer.Start();
            }
        }
    }

    private void NotifyDirty()
    {
        bool dirty = Dirty;
        if (dirty == wasDirty) return;
        wasDirty = dirty;
        DirtyChanged?.Invoke();
    }

    private int pendingChecks;
    private CancellationTokenSource checkStop = new();   // of the newest check

    /// <summary>Gets whether a check of the text is running now.</summary>
    public bool IsChecking => pendingChecks > 0;

    /// <summary>Raised when a check ended, however it ended (finished, replaced by a newer one, the document closed, a failure): the busy screen for the first check ends on it.</summary>
    public event Action? CheckEnded;

    /// <summary>Raised when the text went back to the one that was read last, so no check runs: a view that showed a change ahead of the check shows the song again.</summary>
    internal event Action? ReadBack;

    private async Task CheckNowAsync()
    {
        string text = editor.Text;
        if (viewsWhole && CheckPacing.IsUpToDate(text, checkedText) && Parsed is not null)
        {
            ParsedRevision = Revision;   // an edit and its undo gave the text of the last check back: its model is the model of this revision too
            CurveTurns.Seen(Path, Parsed, CurveTurns.Mark);   // what was written and undone is not in the song: the keys have the text of the last check
            ReadBack?.Invoke();
            return;
        }

        pendingChecks++;
        try
        {
            await RunCheckAsync(text);
        }
        finally
        {
            pendingChecks--;
            CheckEnded?.Invoke();
        }
    }

    private async Task RunCheckAsync(string text)
    {
        long mine = checks.Next();
        checkStop.Cancel();   // the problems of the older text are not shown any more: its samples and modules need not be read
        CancellationToken token = (checkStop = new CancellationTokenSource()).Token;
        long revisionOfText = Revision;
        StudioSession current = session;
        System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
        // the problems (a parse with the modules expanded) and the model for the views (a plain parse) are two independent parses: they run side by side
        Task<IReadOnlyList<Diagnostic>> problems = Task.Run(() => { using (StartupTrace.Phase("check (problems parse)")) return current.Check(text, token); });
        Task<(AmpleDocument Written, AmpleDocument Played)> model = Task.Run(() =>
        {
            using (StartupTrace.Phase("parse (model for the views)"))
            {
                AmpleDocument written = current.Parse(text, token);
                return (written, AmpleVersions.ForBuild(written));
            }
        });
        try
        {
            await Task.WhenAll(problems, model);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;   // a newer check owns the views, or the song was closed
        }

        checkTimer.Interval = TimeSpan.FromMilliseconds(CheckPacing.DelayMs(took.Elapsed.TotalMilliseconds));   // a big song is checked less eagerly while typing
        (AmpleDocument doc, AmpleDocument played) = model.Result;
        IReadOnlyList<Diagnostic> found = StudioSession.WithEditorRules(problems.Result, doc);
        if (!checks.Owns(mine) || closed) return;   // an edit or newer check owns the views now
        System.Diagnostics.Stopwatch apply = System.Diagnostics.Stopwatch.StartNew();
        viewsWhole = false;
        checkedText = text;
        Parsed = doc;
        AsPlayed = played;
        ParsedRevision = revisionOfText;
        DropWaveformsOfGoneBlocks(doc, found);
        editor.Assist?.Know(text, doc);   // the help reuses the model of the last check
        allProblems = found;
        Diagnostics = SourceDiagnostics.WithoutIgnored(found, text, ignored);   // what was ignored for this session stays hidden
        if (!openingChecked)
        {
            // plan A8, as in the web: a song whose text cannot be read into blocks and links opens in the Source view, where its errors are fixed
            openingChecked = true;
            if (found.Any(d => d.Severity == Severity.Error && DiagnosticKinds.BreaksGraph(d.Code)))
            {
                views.SelectedIndex = 1;
                StatusChanged?.Invoke(System.IO.Path.GetFileName(Path) + " cannot be read into blocks: it opens in the Source view, where its errors are fixed.");
            }
        }

        BlockGraph shown = BlockGraph.From(doc, doc.Spec ?? current.Spec).WithBadges(doc.Blocks, Diagnostics);   // the badges follow the Error List (Z17)
        BeforeBoard?.Invoke();
        if (!await StillMineAsync(mine)) return;
        List<string> parts = [];
        double lapped = apply.Elapsed.TotalMilliseconds;
        // what one view took, without the pause that lets input through
        void Lap(string name)
        {
            parts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name} {apply.Elapsed.TotalMilliseconds - lapped:0}"));
            lapped = apply.Elapsed.TotalMilliseconds;
        }

        songTitle = doc.Project?.Name is { Length: > 0 } title ? title : System.IO.Path.GetFileNameWithoutExtension(Path);
        lastShown = shown;
        using (StartupTrace.Phase("board filled (ShowGrouped)")) ShowGrouped();   // the whole board, or the inside of the group that is open, with the frames of the groups
        Lap("board");
        // fire-and-forget on purpose: the mark waits for the render pass, the views below must not. BeginInvoke (not InvokeAsync)
        // sends an exception to Dispatcher.UnhandledException, which App writes to errors.log: discarding the operation loses nothing
        if (StartupTrace.On && board.IsVisible)
            _ = Dispatcher.BeginInvoke(StartupTrace.BoardDrawn, System.Windows.Threading.DispatcherPriority.Loaded);
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        board.SetPins(SongPins.Read(text));   // the pinned blocks of the view block of the song
        ShowBuildStates(always: true);   // a change after the build makes its cards out of date
        Lap("build states");
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        activityGraph = ActivityGraph.From(doc, shown);   // what the play lights read
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        lightsStamp++;
        FitWhenReady();
        editor.ShowDiagnostics(Diagnostics);
        Lap("editor");
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        timelineView.Checked();   // a hidden view shows the song when it comes into view
        Lap("timeline");
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        ShowRoll();
        Lap("roll");
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        mixerView.Checked();   // hidden, the chips were made for every column (no width to cull by): 200-360 ms a check, 324 blocks
        Lap("mixer");
        if (!await StillMineAsync(mine)) return;
        lapped = apply.Elapsed.TotalMilliseconds;
        ShowGroupColours();
        playlist.Show(doc, doc.Spec ?? current.Spec, LoadGroups());
        ShowTracks(doc);
        // fire-and-forget-ok: a file that cannot be read has no waveform (PeaksOfFile); nothing else can fail in it
        _ = ShowFileWavesAsync(doc);
        ShowTempoLanes(doc);
        Lap("playlist");
        viewsWhole = true;
        ApplyParts = string.Join(", ", parts);
        ApplyMilliseconds = apply.Elapsed.TotalMilliseconds;
        ShowArrived();
        Checked?.Invoke(Diagnostics);
    }

    // the arrangement and the mixer are made again only while they are in view
    private readonly StaleView timelineView;
    private readonly StaleView mixerView;

    private void ShowTimeline()
    {
        if (Parsed is { } doc) ShowTimeline(doc);
    }

    private void ShowTimeline(AmpleDocument doc) =>
        timeline.Show(doc, [.. ControlSteering.Controls(doc, doc.Spec ?? session.Spec).Select(c => c.Block).Distinct()]);   // plan C1: a lane per control

    private void ShowMixer()
    {
        mixer.UseGroups(LoadGroups());
        mixer.Show(Parsed);
        mixer.ShowSounding(playlist.SoundingBlocks);
        mixerFx.Rebuild();
    }

    /// <summary>A recording ended: the mixer shows what the song has, and not what the recording held back.</summary>
    internal void ShowMixerAgain()
    {
        if (!mixer.IsVisible) return;
        mixer.ShowAgain(Parsed);
        mixerFx.Rebuild();
    }

    /// <summary>Adds an effect at the end of the chain of a mixer input.</summary>
    /// <param name="mixerBlock">The mixer or bus.</param>
    /// <param name="lane">The input, 0 for the first.</param>
    /// <param name="type">The block type.</param>
    internal void AddLaneEffect(string mixerBlock, int lane, string type) =>
        EditSong((text, context) => ChainEdits.Add(text, context, mixerBlock, lane, type), $"Added {Grammar.A(type)} to input {lane + 1} of {mixerBlock}.");

    /// <summary>Adds an effect on the whole song, right in front of the master.</summary>
    /// <param name="type">The block type.</param>
    internal void AddMasterEffect(string type)
    {
        if (Parsed is not { } doc || MasterChain.Of(doc, doc.Spec ?? session.Spec) is not { } chain || (chain.Effects.Count > 0 ? chain.Effects[^1] : chain.From) is not { } last)
        {
            StatusChanged?.Invoke("Nothing plays into the master yet.");
            return;
        }

        EditSong((text, context) => ChainEdits.Append(text, context, last, type), $"Added {Grammar.A(type)} in front of {chain.Master}.");
    }

    // gives the UI thread back for a moment (input and the frames go first) and says whether this check still owns the views
    private async Task<bool> StillMineAsync(long mine)
    {
        await UiTurn.NextAsync(Dispatcher);
        return checks.Owns(mine) && !closed;
    }

    private readonly HashSet<string> ignored = new(StringComparer.Ordinal);   // warnings and notes hidden for this session (code and line text)
    private IReadOnlyList<Diagnostic> allProblems = Array.Empty<Diagnostic>();

    /// <summary>Gets every problem of the last check, also the ones ignored for this session (what ample check prints).</summary>
    public IReadOnlyList<Diagnostic> AllProblems => allProblems;

    // shows the problems of the last check again with the ignored ones left out (the editor, the Error List)
    private void ShowProblems()
    {
        Diagnostics = SourceDiagnostics.WithoutIgnored(allProblems, checkedText ?? string.Empty, ignored);
        editor.IgnoredCount = ignored.Count;
        editor.ShowDiagnostics(Diagnostics);
        Checked?.Invoke(Diagnostics);
    }

    /// <summary>Gets how long the last check took on the UI thread to show its result (the board, the arrangement, the roll, the mixer), in milliseconds.</summary>
    public double ApplyMilliseconds { get; private set; }

    /// <summary>Gets the milliseconds per view of the last check, as text for the trace.</summary>
    public string ApplyParts { get; private set; } = string.Empty;

    /// <summary>Gets or sets what a test does between the check of the text and its board, where input and layout can come in.</summary>
    internal Action? BeforeBoard { get; set; }

    /// <summary>Fits the first board of the song once it has blocks and a size.</summary>
    private void FitWhenReady()
    {
        if (!fitNext || lastShown is null || board.ActualWidth <= 0) return;   // the blocks come a moment after Parsed: a size that comes in between fits nothing
        fitNext = false;
        board.FitToRead();
    }

    /// <summary>Shows the notes of the chosen block in the piano roll (a block with a notes parameter, such as a midi-clip), or an empty roll.</summary>
    /// <summary>The piano roll with a bar above it: which block it edits, a pin that keeps it on that block, and why it is empty when it is.</summary>
    // one height for every button of the roll bar
    private const double RollBarButtonHeight = 22;

    private DockPanel BuildRollHost()
    {
        Brush back = new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)), text = new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1));
        Brush muted = new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D));
        rollTitle = new TextBlock { Foreground = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        rollNote = new TextBlock { Foreground = muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        rollPin = new System.Windows.Controls.Primitives.ToggleButton
        {
            Content = "Pin",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(10, 1, 10, 1),
            Height = RollBarButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Keep the piano roll on this block while you select other blocks",
            Background = Brushes.Transparent,
            Foreground = text,
            Focusable = false,
        };
        rollPin.Click += (_, _) => TogglePinRoll();
        rollCopy = new Button
        {
            Content = "Editable copy",
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 1, 10, 1),
            Height = RollBarButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Make an editable copy of the notes of this MIDI file as a midi-clip (one change that Undo takes back)",
            Visibility = Visibility.Collapsed,
            Focusable = false,
        };
        System.Windows.Automation.AutomationProperties.SetName(rollCopy, "Make an editable copy");
        rollCopy.Click += (_, _) => CopyMidiFileToClip();
        DockPanel bar = new() { Background = back, Height = 30, LastChildFill = true };
        DockPanel.SetDock(rollPin, Dock.Right);
        bar.Children.Add(rollPin);
        DockPanel.SetDock(rollCopy, Dock.Right);
        bar.Children.Add(rollCopy);
        rollChoose = new Button
        {
            Content = "Choose bars…",
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 1, 10, 1),
            Height = RollBarButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Review the file as a take: choose the bars to keep, listen to them, and make a midi-clip of them",
            Visibility = Visibility.Collapsed,
            Focusable = false,
        };
        System.Windows.Automation.AutomationProperties.SetName(rollChoose, "Choose the bars to keep");
        rollChoose.Click += (_, _) => ReviewMidiFile();
        DockPanel.SetDock(rollChoose, Dock.Right);
        bar.Children.Add(rollChoose);
        rollTools = ToolsButton(() => roll);
        DockPanel.SetDock(rollTools, Dock.Right);
        bar.Children.Add(rollTools);
        Button tabPlay = PreviewButton();
        tabPlay.Margin = new Thickness(0, 0, 14, 0);   // a wider gap between the groups: snap | play | lanes, tools, pin
        DockPanel.SetDock(tabPlay, Dock.Right);
        bar.Children.Add(tabPlay);
        Button snap = SnapButton();
        snap.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(snap, Dock.Right);
        bar.Children.Add(snap);
        DockPanel.SetDock(rollTitle, Dock.Left);
        bar.Children.Add(rollTitle);
        rollClips = new ComboBox
        {
            MinWidth = 90,
            MaxWidth = 170,
            Margin = new Thickness(0, 3, 8, 3),
            Focusable = false,
            ToolTip = "Open another clip of the song in the piano roll",
        };
        System.Windows.Automation.AutomationProperties.SetName(rollClips, "Clip in the piano roll");
        System.Windows.Automation.AutomationProperties.SetAutomationId(rollClips, "RollClips");
        rollClips.SelectionChanged += (_, _) =>
        {
            if (!updatingClips && rollClips.SelectedItem is string chosenClip) OpenClipInRoll(chosenClip);
        };
        DockPanel.SetDock(rollClips, Dock.Left);
        bar.Children.Add(rollClips);
        StackPanel toolStrip = RollToolStrip.Make();
        DockPanel.SetDock(toolStrip, Dock.Left);
        bar.Children.Add(toolStrip);
        bar.Children.Add(rollNote);
        bar.SizeChanged += (_, e) => FitRollBar(e.NewSize.Width);
        rollLanesToggle = new System.Windows.Controls.Primitives.ToggleButton
        {
            Content = "Lanes",
            IsChecked = PianoRollView.LanesOpenDefault,
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 1, 10, 1),
            Height = RollBarButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Show the lanes under the roll: where the clip sits in the arrangement, the sound of the block after it and its automation",
            Background = Brushes.Transparent,
            Foreground = text,
            Focusable = false,
        };
        rollLanesToggle.Click += (_, _) =>
        {
            ShowLanes(rollLanesToggle.IsChecked == true);
            PianoRollView.ChooseLanes(rollLanesToggle.IsChecked == true);
        };
        DockPanel.SetDock(rollLanesToggle, Dock.Right);
        bar.Children.Insert(bar.Children.IndexOf(rollTools) + 1, rollLanesToggle);
        // the lanes under the roll (web jam-lanes.js): parts, sound, automation; they follow the roll's zoom and scroll
        rollLanes = new JamLanesView(roll);
        rollLanes.PartChanged += MoveClip;
        rollLanes.LaneOpened += (block, parameter) =>
        {
            board.SelectBlock(block);
            StatusChanged?.Invoke($"Selected {block}: edit its {parameter} in Properties (an automation is written as auto(bar:value, ...)).");
        };
        rollLanesHost = new ScrollViewer
        {
            Content = rollLanes,
            MaxHeight = 170,   // the roll keeps most of the room; more lanes scroll
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Visibility = PianoRollView.LanesOpenDefault ? Visibility.Visible : Visibility.Collapsed,   // the arrangement lane and the sound lane start closed
        };
        DockPanel host = new() { LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Top);
        host.Children.Add(bar);
        rollBake = BakeBar();   // computed notes (a pipeline, a melody, chords): where they come from and the buttons that make them editable
        DockPanel.SetDock(rollBake, Dock.Top);
        host.Children.Add(rollBake);
        DockPanel.SetDock(rollLanesHost, Dock.Bottom);
        host.Children.Add(rollLanesHost);
        RollOverview overview = new(roll) { Margin = new Thickness(0, 0, RowScrollBar.BarWidth, 0) };   // as wide as the roll, which has a scroll bar beside it
        DockPanel.SetDock(overview, Dock.Top);
        host.Children.Add(overview);
        host.Children.Add(DressRoll(roll));
        if (StudioMaterials.On)
        {
            // the notes get at least three fifths of the view; the lanes under them scroll. A height that the person gave the lower lane stays
            double given = PianoRollView.LaneHeightDefault == 80 ? roll.LaneHeight : -1;
            host.SizeChanged += (_, e) =>
            {
                rollLanesHost.MaxHeight = Math.Clamp(e.NewSize.Height * 0.15, 40, 170);
                if (given < 0 || roll.LaneHeight != given) return;
                roll.LaneHeight = Math.Clamp(e.NewSize.Height * 0.12, 80, 96);
                given = roll.LaneHeight;
            };
        }

        return host;
    }

    private Window? rollWindow;
    private static Rect? rollPlace;   // where the roll window was last, for the session (it opens there again, also on a second monitor)

    /// <summary>Gets the piano roll window when it is open, or null.</summary>
    public Window? RollWindow => rollWindow;
    private PianoRollView? floatRoll;

    /// <summary>
    /// Opens the piano roll in a window of its own (a second monitor, next to the board). It shows the same notes as the tab, follows the same pin
    /// and selection, and its edits go through the same path as the tab's (one text, one undo history); a second call brings the window forward.
    /// </summary>
    /// <param name="owner">The main window, which the roll window stays above.</param>
    public void OpenRollWindow(Window owner)
    {
        OpenRollWindow(owner, activate: true);
    }

    /// <summary>Opens the piano roll window; a test opens it without taking the focus of the desktop.</summary>
    /// <param name="owner">The main window.</param>
    /// <param name="activate">Whether the window takes the focus.</param>
    internal void OpenRollWindow(Window owner, bool activate)
    {
        if (rollWindow is not null)
        {
            if (activate) rollWindow.Activate();
            return;
        }

        floatRoll = new PianoRollView { WebControls = webControls };
        floatRoll.NotesChanged += RollNotesChanged;
        floatRoll.QuantizeStrength = quantizeStrength;
        floatRoll.SetLoop(timeline.Loop);
        WireRollRuler(floatRoll);
        floatRoll.NotePreviewRequested += pitch => _ = PreviewNoteAsync(pitch);
        rollWindow = new Window
        {
            Width = rollPlace is { } place ? place.Width : 900,
            Height = rollPlace?.Height ?? 520,
            MinWidth = 420,
            MinHeight = 240,
            Owner = owner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStartupLocation = rollPlace is null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.Manual,
            Content = FloatRollHost(floatRoll),
            ShowActivated = activate,
            Background = new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)),
        };
        if (rollPlace is { } last)
        {
            rollWindow.Left = last.Left;
            rollWindow.Top = last.Top;
        }

        RollKeys.Wire(rollWindow, () => RollPreviewPlaying, ToggleRollPreview, StopRollPreview);
        rollWindow.Closing += (_, _) => rollPlace = rollWindow is { WindowState: WindowState.Normal } w ? new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight) : rollPlace;
        rollWindow.Closed += (_, _) =>
        {
            StopRollPreview();
            if (floatRoll is not null) UndressRoll(floatRoll);
            rollWindow = null;
            floatRoll = null;
            floatBake = null;
        };
        ShowRoll();
        rollWindow.Show();
    }

    /// <summary>The drums or guitar block at a line of the code (1 first), whose steps the patterns view edits, or null.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The block, or null.</returns>
    internal BlockNode? PatternsAt(int line)
    {
        int at = line - 1;
        BlockNode? node = Parsed?.Blocks.Where(b => b.Line <= at && (b.CloseLine >= at || b.Line == at)).OrderByDescending(b => b.Line).FirstOrDefault();
        return node is { Type: "drums" or "guitar" } ? node : null;
    }

    /// <summary>The block at a line (1 first) when it has notes for the piano roll, or null.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The block, or null.</returns>
    internal BlockNode? RollableAt(int line)
    {
        int at = line - 1;
        BlockNode? node = Parsed?.Blocks.Where(b => b.Line <= at && (b.CloseLine >= at || b.Line == at)).OrderByDescending(b => b.Line).FirstOrDefault();
        if (node is null) return null;
        RollTarget target = RollTarget.Resolve(Parsed, node.Name, node.Name);
        bool file = node is { Type: "midi" } && node.Parameters.Any(p => p.Name == "file");
        return target.Notes is null && target.WrittenNotes is null && !file ? null : node;
    }

    /// <summary>
    /// Opens the notes of the block at a line of the code in the piano roll window (Ctrl+Alt+P, or Open in Piano Roll in the menu of the code): the roll is pinned
    /// to that block, so it stays on it while the selection moves; a block without notes leaves the roll as it is and says so.
    /// </summary>
    /// <param name="line">The line (1 first).</param>
    public void OpenRollAt(int line)
    {
        if (PatternsAt(line) is { } drums)
        {
            OpenPatternsView(drums.Name);   // a drums or guitar block: its steps are edited in the patterns view
            return;
        }

        int at = line - 1;
        BlockNode? node = Parsed?.Blocks.Where(b => b.Line <= at && (b.CloseLine >= at || b.Line == at)).OrderByDescending(b => b.Line).FirstOrDefault();
        if (node is null)
        {
            StatusChanged?.Invoke("No block at this line.");
            return;
        }

        RollTarget target = RollTarget.Resolve(Parsed, node.Name, node.Name);
        bool file = node is { Type: "midi" } && node.Parameters.Any(p => p.Name == "file");
        if (target.Notes is null && target.WrittenNotes is null && !file)
        {
            StatusChanged?.Invoke($"{node.Name} has no notes for the piano roll.");
            return;
        }

        pinnedRoll = node.Name;
        if (Window.GetWindow(this) is { } owner) OpenRollWindow(owner);
        ShowRoll();
        rollWindow?.Activate();
        StatusChanged?.Invoke($"The piano roll shows {node.Name} until you unpin it.");
    }

    /// <summary>Gets the block the piano roll is pinned to, or null when it follows the selection.</summary>
    public string? PinnedRoll => pinnedRoll;

    /// <summary>Pins the piano roll to the block it shows (it then ignores the selection), or lets go of the pin.</summary>
    public void TogglePinRoll()
    {
        if (pinnedRoll is not null)
        {
            pinnedRoll = null;
            StatusChanged?.Invoke("The piano roll follows the selection again.");
        }
        else if ((rollBlock ?? rollWritten) is { } shownBlock)
        {
            pinnedRoll = shownBlock;
            StatusChanged?.Invoke($"The piano roll stays on {shownBlock} until you unpin it.");
        }
        else
        {
            StatusChanged?.Invoke("Select a block with notes first, then pin it.");
        }

        ShowRoll();
    }

    /// <summary>
    /// Lets a key or a note of the roll sound with the real General MIDI instrument of the block (the gm block that plays its notes): at once when that note was heard before,
    /// else as soon as it is rendered (the newest press wins; the notes of a chord share one press). When no gm instrument plays the block, or the first render
    /// of a soundfont takes longer than 400 ms, the simple tone plays.
    /// </summary>
    private async Task PreviewNoteAsync(int pitch, long? press = null, string? block = null)
    {
        long mine = press ?? rollPlayer.Press();
        if (GmVoice.For(Parsed, block ?? rollBlock) is not { } voice)
        {
            await PreviewTwinAsync(pitch, mine, block ?? rollBlock);
            return;
        }

        GmNoteSounds sounds = session.NoteSounds;
        if (sounds.Known(voice, pitch) is { } ready)
        {
            NotePreview.Shared.PlaySound(ready, pitch, 100);
            return;
        }

        Task<byte[]?> render = sounds.RenderAsync(voice, pitch);
        if (await Task.WhenAny(render, Task.Delay(400)) != render)
        {
            if (rollPlayer.Current(mine)) NotePreview.Shared.Play(pitch, 100);   // the soundfont is still loading: the tone now, the real sound next time
            return;
        }

        byte[]? wav = await render;
        if (!rollPlayer.Current(mine)) return;   // another key was pressed meanwhile
        if (wav is null) NotePreview.Shared.Play(pitch, 100);
        else NotePreview.Shared.PlaySound(wav, pitch, 100);
    }

    private void ShowRoll()
    {
        RollTarget target = RollTarget.ForSelection(Parsed, ChosenBlock, pinnedRoll);
        if (target.PinGone)
        {
            pinnedRoll = null;   // the pinned block was removed or renamed: back to the selection
            StatusChanged?.Invoke("The block the piano roll was pinned to is gone: it follows the selection again.");
        }

        BlockNode? node = target.Node;
        Parameter? notes = target.Notes;
        // the chosen instrument plays the clip; a pinned clip, or one that is chosen itself, has the colour of the first one that reads it
        string? player = pinnedRoll is null && ChosenBlock != node?.Name ? ChosenBlock
            : StudioMaterials.On && node is not null && Parsed is { } song ? RollAudition.RouteOf(song, node.Name, Spec)?.Instrument.Name : null;
        roll.Tint = StudioMaterials.On ? GroupColours.OfClip(node?.Name, player) ?? StudioMaterials.Pink : null;
        if (floatRoll is not null) floatRoll.Tint = roll.Tint;
        rollCopy.Visibility = Visibility.Collapsed;
        rollChoose.Visibility = Visibility.Collapsed;
        if (node is { Type: "midi" } && notes is null && node.Parameters.Any(p => p.Name == "file"))
        {
            ShowMidiFile(node);   // a MIDI file: read-only in the roll, with a copy into a midi-clip (spec piano-roll-midi-file)
            return;
        }

        rollFile = null;
        rollFileTicket++;
        rollTitle.Text = node is null ? "Piano roll" : node.Name + " · " + node.Type;
        rollNote.Text = target.Message;
        rollPin.IsChecked = pinnedRoll is not null;
        rollPin.IsEnabled = pinnedRoll is not null || notes is not null || target.WrittenNotes is not null;
        rollBlock = notes is null ? null : node!.Name;
        rollWritten = target.WrittenNotes is null ? null : node!.Name;
        string value = notes?.Value.Trim() ?? string.Empty;
        rollQuoted = value.StartsWith('"');
        int bars = ClipBarsShown(node);
        string shown = rollQuoted ? value.Trim('"') : value;
        RollBars meter = RollBars.Of(Parsed?.Project, node);
        int hidden = node is null || notes is null || NotePipeline.IsExpression(notes.Value) ? 0 : ClipWindow.Hidden(node);   // what a pipeline or a melody makes is without them
        if (node is not null && hidden == 0) bars -= ClipWindow.Hidden(node);
        rollSteps = null;
        if (node is { Type: "midi-clip" } && notes is not null && NotePipeline.IsExpression(notes.Value))
        {
            // NT18: a pipeline shows what it makes, read-only (nothing is written back), and a selected note says which step made it
            (string Text, IReadOnlyList<string> Steps)? made = NoteBake.Made(editor.Text, Parsed?.Spec ?? session.Spec, node.Name, session.NoteOptions());
            if (made is { } result)
            {
                shown = result.Text;
                rollMade = result.Text;
                rollBars = bars;
                rollSteps = result.Steps;
                rollBlock = null;
                rollNote.Text = NoteBake.WhyText(rollSteps, []);
            }
        }

        if (target.WrittenNotes is not null)
        {
            // a clip written with melody or chords: what it plays, read-only (nothing is written back; the message says where to change it)
            shown = target.WrittenNotes;
            rollQuoted = false;
            bars = Math.Max(bars, target.WrittenBars ?? 1);
        }

        roll.HiddenBars = hidden;
        roll.Show(shown, meter, bars);
        roll.Steps = rollSteps;
        roll.ReadOnly = rollSteps is not null || target.WrittenNotes is not null;   // what a pipeline or a melody makes: select, never edit
        if (askedForBlock && (rollBlock is not null || rollSteps is not null || rollWritten is not null))
        {
            askedForBlock = false;
            StatusChanged?.Invoke(TransportRules.Ready(KeyMap.PlayKeyOf(KeyMap.OwnKeys())));
        }
        ClipNotesSource source = rollSteps is not null ? ClipNotesSource.Pipeline : target.WrittenNotes is not null ? ClipNotesSource.Written : ClipNotesSource.None;
        string? bakeLine = target.Written;
        rollBake?.Show(node?.Name, source, bakeLine, editor.IsReadOnly);
        if (rollClip != node?.Name) StopRollPreview();   // another clip: its Play ends
        rollClip = node?.Name;
        floatBake?.Show(node?.Name, source, bakeLine, editor.IsReadOnly);
        if (floatRoll is not null)
        {
            floatRoll.HiddenBars = hidden;
            floatRoll.Show(shown, meter, bars);   // the same text, so the same notes in both views
            floatRoll.Steps = rollSteps;
            floatRoll.ReadOnly = roll.ReadOnly;
            if (rollWindow is not null) rollWindow.Title = "Piano roll · " + System.IO.Path.GetFileName(Path) + (node is null ? string.Empty : " · " + node.Name);
        }

        DressRolls(node?.Name, source);
        RefreshClipChooser(node?.Name);

        RefreshLanes();
    }

    // the lanes under the roll open or close
    private void ShowLanes(bool open)
    {
        rollLanesHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        rollLanesToggle.IsChecked = open;
        RefreshLanes();
    }

    // a narrow bar loses no button: Pin and Lanes go into the Tools menu, and the title gives room
    private void FitRollBar(double width)
    {
        bool narrow = width < 900;
        Visibility seen = narrow ? Visibility.Collapsed : Visibility.Visible;
        rollPin.Visibility = seen;
        rollLanesToggle.Visibility = seen;
        rollTitle.MaxWidth = narrow ? 120 : double.PositiveInfinity;
        rollTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        rollClips.MaxWidth = narrow ? 120 : 170;
    }

    // the clips of the song that the list of the bar offers: its midi-clip blocks
    private void RefreshClipChooser(string? shown)
    {
        List<string> names = [.. Parsed?.Blocks.Where(b => b.Type == "midi-clip").Select(b => b.Name) ?? []];
        updatingClips = true;
        try
        {
            if (!names.SequenceEqual(clipNames))
            {
                clipNames = names;
                rollClips.Items.Clear();
                foreach (string name in names) rollClips.Items.Add(name);
            }

            rollClips.SelectedItem = shown is not null && names.Contains(shown) ? shown : null;
            rollClips.IsEnabled = names.Count > 0;
            rollTitle.Visibility = rollClips.SelectedItem is null ? Visibility.Visible : Visibility.Collapsed;   // the list says the name already
            rollClips.Margin = new Thickness(rollClips.SelectedItem is null ? 0 : 8, 3, 8, 3);
        }
        finally
        {
            updatingClips = false;
        }
    }

    // a clip chosen in the list opens in the roll as a click on its block does; a pinned roll is pinned to the clip that was chosen
    private void OpenClipInRoll(string clip)
    {
        if (clip == rollShown) return;
        if (pinnedRoll is not null) pinnedRoll = clip;
        board.SelectBlock(clip);
        ShowRoll();
        StatusChanged?.Invoke($"The piano roll shows {clip}.");
    }

    // the lanes follow the clip of the roll and the waveforms of the last build; hidden lanes do no work
    private void RefreshLanes()
    {
        if (rollLanes is null || rollLanesToggle.IsChecked != true) return;
        rollLanes.Show(Parsed, session.Spec, rollBlock, blockPeaks);
    }

    // the tools of the roll (web jam-forms.js and roll-tools): each writes new notes as one edit of the clip
    // the roll that opened the menu: the one in the tab or the one in its window
    private PianoRollView? toolRoll;

    internal ContextMenu? RollToolsMenu { get; private set; }

    internal PianoRollView ToolRoll => toolRoll is not null && ReferenceEquals(toolRoll, floatRoll) ? toolRoll : roll;

    private void OpenRollTools(Button at, PianoRollView view)
    {
        toolRoll = view;
        ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string header, Action run)
        {
            MenuItem item = new() { Header = header, IsEnabled = rollBlock is not null };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
            return item;
        }

        MenuItem Keyed(string header, string command, Action run)
        {
            MenuItem item = Item(header, run);
            item.InputGestureText = KeyMap.Now(command) ?? string.Empty;
            return item;
        }

        Keyed("Quantize", "roll-quantize", () => view.RunCommand("roll-quantize"));
        Keyed("Legato", "roll-legato", () => view.RunCommand("roll-legato"));
        Keyed("Glue", "roll-glue", () => view.RunCommand("roll-glue"));
        RollScale? scale = RollScaleNow();
        Item(scale is null ? "Into the scale" : "Into " + scale.Name, () => { if (RollScaleNow() is { } tones) view.ApplyScale(tones); }).IsEnabled = scale is not null && rollBlock is not null;
        Keyed("Chop…", "roll-chop", () => AskNoteTool(view, "chop"));
        Keyed("Strum…", "roll-strum", () => AskNoteTool(view, "strum"));
        Keyed("Flam", "roll-flam", () => view.RunCommand("roll-flam"));
        Keyed("Slide", "roll-slide", () => view.RunCommand("roll-slide"));
        menu.Items.Add(new Separator());
        Item("Arpeggiate…", ArpeggiateSelection);
        Item("Riff machine…", GenerateRiff);
        Item("Chord progression…", AddProgression);
        if (stamp is null) Item("Chord stamp…", StartStamp);
        else Item("Stop stamping (Esc)", StopStamp).IsEnabled = true;
        menu.Items.Add(new Separator());
        MenuItem pin = new() { Header = "Keep the roll on this clip", IsCheckable = true, IsChecked = pinnedRoll is not null, IsEnabled = rollPin.IsEnabled };
        pin.Click += (_, _) => TogglePinRoll();
        menu.Items.Add(pin);
        MenuItem lanes = new() { Header = "Lanes under the roll", IsCheckable = true, IsChecked = rollLanesToggle.IsChecked == true };
        lanes.Click += (_, _) =>
        {
            ShowLanes(lanes.IsChecked);
            PianoRollView.ChooseLanes(lanes.IsChecked);
        };
        if (ReferenceEquals(view, roll)) menu.Items.Add(lanes);   // the window has no lanes under its roll
        AddLayerItems(menu);
        RollToolsMenu = menu;
        ThingMenu.Open(menu, "plain");
    }

    // the roll's own text: a note drawn a moment ago is in it before the next check of the song
    private string RollText => ToolRoll.CurrentText;

    private RollBars RollMeter => ToolRoll.Grid;

    private void GenerateRiff()
    {
        IReadOnlyList<ToolNote> chosen = [.. ToolRoll.SelectedNotes.OrderBy(n => n.Start)];
        double start = chosen.Count > 0 ? chosen[0].Start : 0;
        string about = chosen.Count > 0 ? "Starts at the first selected note." : "Starts at the first beat. New notes only; nothing is changed.";
        if (ToolForm.Ask(Window.GetWindow(ToolRoll), "Riff machine", about, "Generate",
        [
            new ToolField("bars", "Bars", "1"),
            new ToolField("density", "Density %", "60"),
            new ToolField("accent", "Accent every N steps", "4"),
            new ToolField("root", "Root pitch (MIDI)", (chosen.Count > 0 ? chosen[0].Pitch : 60).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new ToolField("spread", "Spread (semitones)", "7"),
            new ToolField("gate", "Gate %", "80"),
            new ToolField("seed", "Seed", "1"),
        ]) is not { } v) return;
        double barBeats = RollMeter.Beats(RollMeter.BarOf(start));
        IReadOnlyList<ToolNote> made = RollTools.Riff(start, barBeats, ToolForm.Int(v, "bars", 1, 1, 32), ToolForm.Int(v, "density", 60, 1, 100), ToolForm.Int(v, "accent", 4, 0, 16),
            ToolForm.Int(v, "root", 60, 0, 127), ToolForm.Int(v, "spread", 7, 0, 24), ToolForm.Int(v, "gate", 80, 1, 100), ToolForm.Int(v, "seed", 1, 1, int.MaxValue));
        if (made.Count == 0) { StatusChanged?.Invoke("Nothing generated at this density; raise it or try another seed."); return; }
        RollNotesChanged(RollTools.WithNotes(RollText, RollMeter, made));
        StatusChanged?.Invoke($"Generated a riff of {made.Count} notes.");
    }

    private void StartStamp()
    {
        if (ToolForm.Ask(Window.GetWindow(ToolRoll), "Stamp a chord", "Then click a row in the roll to plot the chord there. Esc stops stamping.", "Start stamping",
        [
            new ToolField("chord", "Chord", stamp?.Chord ?? "major", [.. RollTools.Chords.Select(c => (c.Id, c.Category + ": " + c.Name))]),
            new ToolField("inversion", "Inversion", "0", [("0", "0"), ("1", "1"), ("2", "2"), ("3", "3"), ("4", "4")]),
            new ToolField("spread", "Spread", "false", Check: true),
            new ToolField("drop2", "Drop 2", "false", Check: true),
            new ToolField("octave", "Double the root an octave up", "false", Check: true),
            new ToolField("bass", "Bass note (MIDI, empty = none)", string.Empty),
        ]) is not { } v) return;
        int? bass = v["bass"].Length == 0 ? null : ToolForm.Int(v, "bass", 36, 0, 127);
        stamp = (v["chord"], new ChordVoicing(ToolForm.Int(v, "inversion", 0, 0, 4), v["spread"] == "true", v["drop2"] == "true", v["octave"] == "true", bass));
        ToolRoll.StampAt = StampChord;
        StatusChanged?.Invoke("Click a row to stamp the chord. Esc stops.");
    }

    private bool StampChord(double beat, int root)
    {
        if (stamp is not { } chord || rollBlock is null) return false;
        IReadOnlyList<int> pitches = RollTools.ChordPitches(root, chord.Chord, chord.Voicing) ?? [];
        if (pitches.Count == 0) return true;
        RollNotesChanged(RollTools.WithNotes(RollText, RollMeter, [.. pitches.Select(p => new ToolNote(beat, 1, p, 96))]));
        long press = rollPlayer.Press();   // one press: every note of the chord sounds
        foreach (int pitch in pitches) _ = PreviewNoteAsync(pitch, press);
        return true;
    }

    private void StopStamp()
    {
        stamp = null;
        roll.StampAt = null;
        if (floatRoll is not null) floatRoll.StampAt = null;
        StatusChanged?.Invoke("Stopped stamping.");
    }

    // the notes of a MIDI file block, read off the UI thread (the newest request wins), shown read-only
    private async void ShowMidiFile(BlockNode node)
    {
        long mine = ++rollFileTicket;
        RollBars meter = RollBars.Of(Parsed?.Project, node);
        rollBlock = null;
        rollPin.IsChecked = pinnedRoll is not null;
        rollPin.IsEnabled = true;
        rollTitle.Text = node.Name + " · midi file";
        rollNote.Text = "Reading the MIDI file…";
        MidiFileNotes read;
        try
        {
            string root = session.ProjectRoot;
            read = await Task.Run(() => MidiFileNotes.Read(root, node));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (mine != rollFileTicket) return;
            rollFile = null;
            rollNote.Text = ex.Message;
            roll.Show(string.Empty, meter, 4);
            return;
        }

        if (mine != rollFileTicket || closed) return;   // another block was chosen meanwhile
        // the roll draws plain notes only: an entry with a channel, bank or program (most General MIDI files, drums always) would show nothing
        string text = read.ToNotesText(meter, plain: true);
        double lastBeat = read.Notes.Count == 0 ? 0 : read.Notes.Max(n => n.EndTick) / (double)read.Ppq;
        int bars = Math.Max(4, meter.Count(lastBeat));
        rollFile = (node.Name, text, meter, bars, read.ToNotesText(meter), read.ToTake());
        rollNote.Text = $"{read.Notes.Count} notes, read-only{(read.Truncated ? " (only the first " + MidiFileNotes.MaxNotes + ")" : string.Empty)}: make an editable copy to change them.";
        rollCopy.Visibility = Visibility.Visible;
        rollChoose.Visibility = Visibility.Visible;
        roll.Show(text, meter, bars);
        floatRoll?.Show(text, meter, bars);
        roll.ReadOnly = true;   // a click offers the editable copy
        if (floatRoll is not null) floatRoll.ReadOnly = true;
        DressRolls(node.Name, ClipNotesSource.None);
        RefreshClipChooser(null);
    }

    // the editable copy: a new midi-clip <block>-notes with the notes of the file (one change)
    private void CopyMidiFileToClip()
    {
        if (rollFile is not { } file) return;
        CopyIntoClip(file.Block, file.Copy, null, $"the notes of {file.Block}");
    }

    /// <summary>Shows the review of the MIDI file in the roll with bars 2 to 3 chosen, without waiting (the --shot pictures), or null when no file is shown.</summary>
    /// <param name="owner">The main window.</param>
    /// <returns>The window, or null.</returns>
    internal Window? ShowTakeReviewForShot(Window owner) =>
        rollFile is { } file ? TakeReviewWindow.ShowForShot(owner, "Choose the bars of " + file.Block, file.Take, file.Meter.First, 2, 3) : null;

    // the review of the file as a long take (web jam-take-review.js): the chosen bars become a new midi-clip, channels and programs kept
    private void ReviewMidiFile()
    {
        if (rollFile is not { } file) return;
        if (TakeReviewWindow.Ask(Window.GetWindow(this), "Choose the bars of " + file.Block, file.Take, file.Meter.First, Parsed?.Project?.Tempo ?? 120,
            pitch => _ = PreviewNoteAsync(pitch), "Make a clip") is not { } chosen) return;
        if (chosen.Notes.Count == 0) { StatusChanged?.Invoke("Nothing to keep in that part."); return; }
        // the review counts bars of the length of the first one; the new clip starts at bar 1 of the song and is written in the bars it has there
        RollBars written = RollBars.Of(Parsed?.Project, null);
        int bars = written.Changes ? Math.Max(1, written.Count(chosen.Bars * file.Meter.First)) : chosen.Bars;
        CopyIntoClip(file.Block, RollTools.WithNotes(string.Empty, written, chosen.Notes), bars, $"{chosen.Notes.Count} notes of {file.Block} ({bars} bar(s))");
    }

    /// <summary>Keeps notes played live (W38) as a new clip in the song, played-notes, to connect where it is needed.</summary>
    /// <param name="notes">The notes (beats from the song's start).</param>
    /// <param name="bars">The bars of the clip.</param>
    public void KeepPlayedNotes(IReadOnlyList<ToolNote> notes, int bars)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Count == 0) return;
        CopyIntoClip("played", RollTools.WithNotes(string.Empty, RollBars.Of(Parsed?.Project, null), notes), Math.Max(1, bars), $"{notes.Count} played notes");
    }

    /// <summary>V1: adds a midi-clip with the notes of a MIDI file (one change).</summary>
    internal void AddMidiClip(string name, string notesText, int bars) => CopyIntoClip(name, notesText, bars, "the notes of a MIDI file");

    private void CopyIntoClip(string source, string notesText, int? bars, string what)
    {
        string name = source + "-notes";
        HashSet<string> taken = [.. Parsed?.Blocks.Select(b => b.Name) ?? []];
        for (int i = 2; taken.Contains(name); i++) name = source + "-notes-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string clip = name;
        ApplyEdit(
            (doc, text) =>
            {
                EditResult added = Edits.AddBlock(doc, session.Spec, "midi-clip", clip);
                if (!added.Ok) return (null, added.Error);
                string withBlock = Edits.Apply(text, added.Edits);
                // D4: the notes and the length from one parse
                List<(string Name, string Value)> values = [("notes", "\"" + notesText + "\"")];
                if (bars is { } length) values.Add(("bars", length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                return Edits.WithParameters(session.Parse(withBlock), withBlock, clip, values, session.Parse);
            },
            $"Added {clip} with {what}; connect it where you need it.");
        board.SelectBlock(clip);
    }

    private void RollNotesChanged(string text)
    {
        if (rollFile is { } shownFile)
        {
            StatusChanged?.Invoke(shownFile.Block + " is a MIDI file: its notes are read-only. Make an editable copy to change them.");
            roll.Show(shownFile.Text, shownFile.Meter, shownFile.Bars);   // the drawn change is taken back
            floatRoll?.Show(shownFile.Text, shownFile.Meter, shownFile.Bars);
            return;
        }

        if (rollSteps is not null)
        {
            // a pipeline: the roll shows what it makes and keeps nothing; a click on a note is no change, a drag is taken back (it used to say "choose a block")
            if (text != rollMade)
            {
                StatusChanged?.Invoke("This roll shows what the pipeline makes and is read-only: change the pipeline in the code, or bake it into notes.");
                roll.Show(rollMade, roll.Grid, rollBars);
            }

            rollNote.Text = NoteBake.WhyText(rollSteps, roll.SelectedIndexes);
            return;
        }

        if (rollBlock is null)
        {
            if (text.Length > 0) ShowRoll();   // there is no block that keeps it: the drawn note is taken back
            StatusChanged?.Invoke("Choose a block with notes (a midi-clip) on the board first.");
            askedForBlock = true;
            return;
        }
        SetParameter(rollBlock, "notes", rollQuoted ? "\"" + text + "\"" : text);
    }

    /// <summary>Applies an edit of the song made from the text as it is now (the board, the properties and the source all edit this one text).</summary>
    private void ApplyEdit(Func<AmpleDocument, string, (string? Text, string? Error)> edit, string done)
    {
        System.Diagnostics.Debug.Assert(Dispatcher.CheckAccess(), "An edit of the song runs on the UI thread: the editor, undo and Redux are the UI thread's.");
        if (Refused(done)) return;
        string text = editor.Text;
        // the model of the last check is the model of this text when nothing was typed since: no parse on the UI thread then
        AmpleDocument model = Parsed is not null && checkedText == text ? Parsed : session.Parse(text);
        (string? next, string? error) = edit(model, text);
        if (next is not null && OlderGroupsFor(model, text, next) is { } adopted) (next, error) = edit(session.Parse(adopted), adopted);
        if (next is null) { StatusChanged?.Invoke(error ?? "The change was refused."); return; }
        next = WithClipTracks(model, text, next);
        if (string.Equals(next, text, StringComparison.Ordinal)) return;   // nothing changes: no step of Undo
        if (undo.Count == 0 || undo.Peek().Text != text) undo.Push(new UndoStep(text));
        redo.Clear();
        recorder.Edit(done, text, next, Revision + 1);   // one step for Redux, after the typing before it
        Replace(next);   // only the changed part: the caret, the foldings and the colouring of the rest stay (perf review #9)
        StatusChanged?.Invoke(done);
    }

    private static readonly TimeSpan EditCheckDelay = TimeSpan.FromMilliseconds(30);

    /// <summary>Gets how long after the last change its check starts (a test: short after an edit of the Studio, longer while the person types).</summary>
    internal TimeSpan CheckDelay => checkTimer.Interval;

    private void Restore(string text, string done)
    {
        recorder.Navigated(done, editor.Text, text, Revision + 1);   // an undo or a redo is a step of its own (kept at the level Everything)
        Replace(text);   // as every edit: only the changed part, so the caret and the foldings stay
        StatusChanged?.Invoke(done);
    }

    // writes a text the Studio made (an edit, an undo or a redo) into the editor; the typing that TextChanged records is not this. The flag comes down in a
    // finally: a TextChanged subscriber that throws (the App goes on after it) left it up, and undo and Redux stopped recording typing for good (D5, issue 2524)
    private void Replace(string text)
    {
        System.Diagnostics.Debug.Assert(Dispatcher.CheckAccess(), "The editor is the UI thread's.");
        // what the Studio writes is not typing: its check starts at once, off the UI thread, so the next edit (a knob turned again) finds the model of this text and does not parse it
        // on the UI thread (400 blocks: 60 to 100 ms per write), and every view shows the edit, the undo or the redo without the pause meant for keys (400 ms to 3 s)
        if (!closed) checkTimer.Interval = EditCheckDelay;
        restoring = true;
        try
        {
            editor.ReplaceChanged(text);
        }
        finally
        {
            restoring = false;
        }

        RethrowSubscriberFailure();
    }

    // a TextChanged subscriber that threw during a change of the editor (EditorTextChanged), thrown again once the editor's change has ended
    private System.Runtime.ExceptionServices.ExceptionDispatchInfo? subscriberFailure;

    private void RethrowSubscriberFailure()
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = subscriberFailure;
        subscriberFailure = null;
        failure?.Throw();
    }

    /// <summary>Gets or sets the clock the last build of this song read (what "bake clock values" writes), or null before a build.</summary>
    public DateTime? LastBuildClock { get; set; }

    private readonly Dictionary<string, MelodyEditorWindow> melodyEditors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LlamaWindow> llamaWindows = new(StringComparer.Ordinal);

    /// <summary>Gets the open project of the song (the windows of a block build and play it through it).</summary>
    internal StudioSession Session => session;

    /// <summary>Sets several parameters of a block as one change (one Undo step), as the pad of the Delay Llama writes vowel and mouth together.</summary>
    /// <param name="block">The block.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <param name="done">What changed.</param>
    public void SetParameters(string block, IReadOnlyList<(string Name, string Value)> values, string done)
    {
        if (values is null || values.Count == 0 || HoldsKnob(block, values)) return;
        ApplyEdit((doc, text) => Edits.WithParameters(doc, text, block, values, session.Parse, session.Spec), done);   // D4: no parse per value on the UI thread
        if (IsSettled) CurveTurns.Refused(block, values);
    }

    /// <summary>Draws the board again (after a switch that every board shares, such as the minimap).</summary>
    internal void RedrawBoard() => board.InvalidateVisual();

    // the card menu items of a plugin block (its editor, its avatar); a build without plugins has none
    private List<(string Header, string Gesture, Action Run)> PluginMenu(GraphNode node)
    {
        List<(string Header, string Gesture, Action Run)> items = [];
        AddPluginItems(node, items);
        return items;
    }

    partial void AddPluginItems(GraphNode node, List<(string Header, string Gesture, Action Run)> items);

    partial void WirePluginRescan();

    partial void UnwirePluginRescan();

    // plan S1: the Delay Llama window of a delay-llama block, from the menu of its card
    private IEnumerable<(string Header, string Gesture, Action Run)> LlamaItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "delay-llama" }) yield break;
        yield return ("Delay Llama window…", string.Empty, () => OpenLlamaWindow(node.Name));
        bool out_ = llamaLayer.Out.Contains(node.Name);
        yield return (out_ ? "Put the llama away" : "Call the llama out", string.Empty, () => llamaLayer.Toggle(node.Name));
        yield return ("Resize the llama…", string.Empty, () => llamaLayer.StartResize(node.Name));
    }

    /// <summary>Opens (or brings forward) the Delay Llama window of a block (plan S1).</summary>
    /// <param name="block">The delay-llama block.</param>
    /// <returns>The window.</returns>
    public LlamaWindow OpenLlamaWindow(string block)
    {
        if (llamaWindows.TryGetValue(block, out LlamaWindow? open))
        {
            open.Activate();
            return open;
        }

        LlamaWindow window = new(this, block) { Owner = Window.GetWindow(this) };
        llamaWindows[block] = window;
        window.Closed += (_, _) => llamaWindows.Remove(block);
        window.Show();
        return window;
    }

    // plan I3: the melody editor of a midi-clip with a melody or chords line, from the menu of its card
    private IEnumerable<(string Header, string Gesture, Action Run)> MelodyItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "midi-clip" } block) yield break;
        string? line = block.Parameters.FirstOrDefault(p => p.Name is "melody" or "chords")?.Name;
        if (line is not null) yield return ("Melody editor…", "Ctrl+click the line", () => OpenMelodyEditor(node.Name, line));
    }

    /// <summary>The melody editor for the melody or chords line at a line of the text (1-based), from a Ctrl+click in the source.</summary>
    /// <param name="line">The line.</param>
    private void OpenMelodyEditorAt(int line)
    {
        AmpleDocument model = Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);
        foreach (BlockNode block in model.Blocks)
        {
            if (block.Parameters.FirstOrDefault(p => line - 1 >= p.Line && line - 1 <= p.EndLine && Ample.Audio.Engine.Fades.Is(p.Value)) is { } fade)
            {
                EditFade(block.Name, fade.Name);   // plan I6: a value that is a fade opens the fade editor
                return;
            }

            if (block.Type != "midi-clip") continue;
            if (block.Parameters.FirstOrDefault(p => p.Name is "melody" or "chords" && line - 1 >= p.Line && line - 1 <= p.EndLine) is { } hit)
            {
                OpenMelodyEditor(block.Name, hit.Name);
                return;
            }
        }

        StatusChanged?.Invoke("The melody editor opens on the melody or chords line of a midi-clip.");
    }

    // plan I6: the fade editor of a volume gain or an effect mix, from the menu of its card
    /// <summary>The person asks to listen to one output port of a block (J3): the block, the port and whether it is the block's main audio output.</summary>
    public event Action<string, string, bool>? PortListenRequested;

    /// <summary>The person asks to hear a block through the live chain of Fuse (J2): the blocks before it that can run live do, the rest plays from takes.</summary>
    public event Action<string>? LiveListenRequested;

    // J3: one item per sound output of the block (audio, and the joins of a loop region)
    private IEnumerable<(string Header, string Gesture, Action Run)> ListenItems(GraphNode node)
    {
        if (!session.Spec.Templates.TryGetValue(node.Type, out Ample.Language.TemplateSpec? template)) yield break;
        string? main = template.Outputs.FirstOrDefault(o => o.Type == "audio")?.Name;
        if (main is not null) yield return ("Play on its own", string.Empty, () => PlayAlone(node.Name));
        if (main is not null) yield return ("Listen live (Fuse)", string.Empty, () => LiveListenRequested?.Invoke(node.Name));
        foreach (Ample.Language.PortSpec port in template.Outputs.Where(o => o.Type is "audio" or "region").DistinctBy(o => o.Name))
        {
            string name = port.Name;
            string header = port.Type == "region" ? $"Listen to the joins ({name})" : $"Listen to {name}";
            yield return (header, string.Empty, () => PortListenRequested?.Invoke(node.Name, name, name == main));
        }
    }

    private IEnumerable<(string Header, string Gesture, Action Run)> FadeItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { } block) yield break;
        string? name = FadeModel.FadeableParameter(block.Type)
            ?? block.Parameters.FirstOrDefault(p => Ample.Audio.Engine.Fades.Is(p.Value))?.Name;   // a fade written on another parameter can be edited too
        if (name is not null) yield return ($"Fade {name}…", string.Empty, () => EditFade(node.Name, name));
    }

    /// <summary>Opens the fade editor for a parameter of a block (plan I6) and writes its result as one change: a fade, or the default value back.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter (the gain of a volume block, the mix of an effect).</param>
    public void EditFade(string block, string parameter)
    {
        AmpleDocument model = Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);
        if (model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        string? now = node.Parameters.FirstOrDefault(p => p.Name == parameter)?.Value;
        int bars = Math.Max(16, model.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(16).Max());
        ProjectInfo? here = SongTime.Here(model, block);
        double tempo = here?.Tempo is { } t && t > 0 ? t : 120;
        string? result = FadeEditorWindow.Ask(Window.GetWindow(this), $"{block} {parameter}", now, bars, tempo, here?.BeatsPerBar ?? 4);
        if (result is null) return;
        if (result.Length > 0)
        {
            SetParameter(block, parameter, result);
            return;
        }

        // back to a plain value: the default of the template, or the parameter goes
        string plain = (model.Spec ?? session.Spec).Templates.TryGetValue(node.Type, out TemplateSpec? template) && template.Parameters.TryGetValue(parameter, out string? d)
            ? d : string.Empty;
        if (plain.Length > 0) SetParameter(block, parameter, plain);
        else RemoveParameter(block, parameter);
    }

    /// <summary>Opens (or brings forward) the melody editor of a midi-clip (plan I3).</summary>
    /// <param name="block">The midi-clip.</param>
    /// <param name="line">"melody" or "chords".</param>
    /// <returns>The window.</returns>
    public MelodyEditorWindow OpenMelodyEditor(string block, string line)
    {
        if (melodyEditors.TryGetValue(block, out MelodyEditorWindow? open))
        {
            open.Activate();
            return open;
        }

        MelodyEditorWindow window = new(this, block, line) { Owner = Window.GetWindow(this) };
        melodyEditors[block] = window;
        window.Closed += (_, _) => melodyEditors.Remove(block);
        window.Show();
        StatusChanged?.Invoke("Melody editor of " + block + ": every change is one step of the song" + (KeyMap.Now("undo") is { } keys ? $" ({keys} takes it back)." : "."));
        return window;
    }

    // the bake items of the menu of a block: bake or unbake a block that renders something new each time, and bake the clock values a block read in the last build
    private IEnumerable<(string Header, string Gesture, Action Run)> BakeItems(GraphNode node)
    {
        if (Parsed is not { } model || model.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { } block) yield break;
        bool dynamic = (model.Spec ?? session.Spec).Templates.TryGetValue(block.Type, out Ample.Language.TemplateSpec? template) && template.Dynamic;
        if (dynamic)
        {
            bool baked = block.Flags.Contains("bake");
            yield return (baked ? "Unbake (back to recipe only)" : "Bake (freeze the result into the project)", string.Empty, () => SetBaked(node.Name, !baked));
        }

        if (LastBuildClock is not null && ReadsClock(model, node.Name)) yield return ("Bake clock values of this block…", string.Empty, () => _ = BakeClockValuesAsync(node.Name));
    }

    /// <summary>
    /// Puts the fix a sound check suggests into the song (Z10, the web's sound check fix): a normalize or a volume block after the block, as one change that Undo
    /// takes back. Gives null when it was put in, else the reason.
    /// </summary>
    /// <param name="block">The block of the finding.</param>
    /// <param name="fix">The suggested fix (normalize, volume:-3).</param>
    public string? ApplySoundFix(string block, string fix)
    {
        string? refused = null;
        ApplyEdit(
            (doc, text) =>
            {
                (string? next, string? error) = SoundFixes.Apply(text, doc.Spec ?? session.Spec, block, fix);
                refused = error;
                return (next, error);
            },
            $"{SoundFixes.Label(fix)} after {block}. Build again to hear it.");
        return refused;
    }

    /// <summary>Checks the song again although its text did not change (a session switch of the song log changes what the check finds, Z10).</summary>
    public Task RecheckAsync()
    {
        checkedText = null;
        return CheckNowAsync();
    }

    /// <summary>Shows the hint of the badge of the first block that is not heard (a picture run of the badge, Z17).</summary>
    public void BadgeHintForPicture() => board.HoverBadgeForPicture();

    // the component menus of an instance, as the web: the internal graph of an Audio or Mixed one, and a migration to each other version (the impact is shown first)
    private IEnumerable<(string Header, string Gesture, Action Run)> ComponentItems(GraphNode node)
    {
        ComponentFamilyOf? family;
        try
        {
            family = session.ComponentFamily(editor.Text, node.Name);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            yield break;
        }

        if (family is null) yield break;
        if (family.Current.IsAudio) yield return ("Show internal graph…", string.Empty, () => _ = ShowInternalGraphAsync(node.Name));
        foreach (ComponentProperty jam in family.Current.Properties.Where(p => p.Editor == "jam" && p.Type.TrimEnd('?') == "Notes"))
        {
            string property = jam.Name;   // F5.1: the Jam of a Notes property straight from the card, as the web card's Jam button
            yield return ($"AMPLE Jam · {property}…", string.Empty, () => PropertiesPanel.JamWindowFor(this, node.Name, property, Window.GetWindow(board)).Show());
        }

        foreach (ComponentDefinition other in family.Versions.Where(v => !ReferenceEquals(v, family.Current)))
        {
            string target = other.Version.ToString();
            yield return ($"Migrate to version {ComponentMenus.VersionLabel(other)}…", string.Empty, () => _ = MigrateAsync(node.Name, target));
        }

        foreach ((string, string, Action) item in SourceItems(node.Name, family)) yield return item;   // B8
    }

    // the internal graph of an Audio instance in a dialog (read off the window's thread)
    private async Task ShowInternalGraphAsync(string block)
    {
        string text = editor.Text;
        try
        {
            (string title, IReadOnlyList<string> lines) = await Task.Run(() => session.InternalGraph(text, block));
            ChoiceDialog.Ask(Window.GetWindow(this), title, string.Join("\n", lines), ["Close"]);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            StatusChanged?.Invoke(ex.Message);
        }
    }

    // a migration: the preview first (impact, steps, changes, notes before and after); applied only on the person's word, as one change that Undo takes back
    private async Task MigrateAsync(string block, string target)
    {
        string text = editor.Text;
        MigrationPreview preview;
        try
        {
            preview = await Task.Run(() => session.PreviewMigration(text, block, target));
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            StatusChanged?.Invoke(ex.Message);
            return;
        }

        if (!preview.Plan.Ok)
        {
            StatusChanged?.Invoke(preview.Plan.Problem);
            return;
        }

        string go = preview.Plan.NeedsAcknowledgement ? "I have looked: migrate" : "Migrate";
        if (ChoiceDialog.Ask(Window.GetWindow(this), $"Migrate {block} to {target}", string.Join("\n", ComponentMenus.PreviewLines(preview)), ["Cancel", go]) != 1) return;
        MigrationImpact seen = preview.Plan.Impact;
        ApplyEdit(
            (_, now) =>
            {
                MigrationPlan plan = session.PreviewMigration(now, block, target).Plan;   // on the text of now: what was looked at must still be what happens
                if (!plan.Ok) return (null, plan.Problem);
                return plan.Impact == seen ? (plan.Text, null) : (null, $"The migration of {block} changed while the preview was open (impact {plan.Impact}): look again.");
            },
            $"Migrated {block} to {target} (impact {seen}).");
    }

    // a block reads the clock when the parse says one of its values follows the clock
    private static bool ReadsClock(Ample.Language.AmpleDocument model, string block) =>
        model.StabilityNotes.Any(line => line.StartsWith(block + ": ", StringComparison.Ordinal) || line.StartsWith(block + ".", StringComparison.Ordinal));

    // a baked import-amplet block gets its recipe, an unbaked one loses it (plan 4.7)
    internal string StampRecipes(string text) => Ample.Engine.Engine.ImportAmpletRecipes.Stamp(text, session.ProjectRoot, Spec);

    // bake keeps the take of the block in the project with its plan; unbake takes only the word away (the take stays recoverable)
    private void SetBaked(string block, bool on) => ApplyEdit(
        (doc, text) => (on ? Edits.AddFlag(doc, block, "bake") : Edits.RemoveFlag(doc, block, "bake")) is { Ok: true } r
            ? (StampRecipes(Edits.Apply(text, r.Edits)), null)
            : (null, on ? $"{block} could not be baked." : $"{block} could not be unbaked."),
        on ? $"Baked {block}: its result is kept in the project." : $"Unbaked {block}: back to the recipe (the take stays recoverable).");

    /// <summary>Whether something of this song reads the clock and the last build gave values to bake.</summary>
    public bool CanBakeClockValues => LastBuildClock is not null && Parsed is { StabilityNotes.Count: > 0 };

    /// <summary>
    /// Bakes the clock values the last build read into the source (the whole song, or one block), as the web does: in this song (one change, Undo takes it back) or in a new song
    /// next to it, so this one keeps following the clock.
    /// </summary>
    /// <param name="block">The block, or null for the whole song.</param>
    public async Task BakeClockValuesAsync(string? block)
    {
        if (Refused("Bake the clock values")) return;
        if (LastBuildClock is not { } at || Parsed is not { } model)
        {
            StatusChanged?.Invoke("Build the song first: the clock values of the last build are baked.");
            return;
        }

        if (block is null ? model.StabilityNotes.Count == 0 : !ReadsClock(model, block))
        {
            StatusChanged?.Invoke("There is nothing that reads the clock and can be baked.");
            return;
        }

        string scope = block is null ? "this song" : "the block " + block;
        string stem = System.IO.Path.GetFileNameWithoutExtension(Path) + "-baked";
        int answer = ChoiceDialog.Ask(
            Window.GetWindow(this),
            "Bake clock values",
            $"Writes the clock values the last build of {scope} used into the source, so it stops following the clock.\n\nIn this song: Undo takes it back. In a new song: "
                + $"{stem}.amplet next to it gets the baked values, and this song keeps following the clock.",
            ["In this song", "In a new song", "Cancel"]);
        if (answer == 0)
        {
            ApplyEdit(
                (doc, text) => Edits.BakeDynamicHelpers(doc, at, block) is { Ok: true } r ? (Edits.Apply(text, r.Edits), null) : (null, "There was nothing to bake."),
                $"Baked the clock values of the last build into {scope}.");
            return;
        }

        if (answer != 1) return;
        EditResult baked = Edits.BakeDynamicHelpers(model, at, block);
        if (!baked.Ok)
        {
            StatusChanged?.Invoke(baked.Error ?? "There was nothing to bake.");
            return;
        }

        string folder = System.IO.Path.GetDirectoryName(Path)!;
        string target = System.IO.Path.Combine(folder, stem + ".amplet");
        for (int n = 2; System.IO.File.Exists(target); n++) target = System.IO.Path.Combine(folder, $"{stem}-{n}.amplet");   // never over an existing song
        try
        {
            await session.SaveFileAsync(target, Edits.Apply(editor.Text, baked.Edits));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusChanged?.Invoke("The new song could not be written: " + ex.Message);
            return;
        }

        StatusChanged?.Invoke($"Baked into {System.IO.Path.GetFileName(target)}; this song keeps following the clock.");
        OpenRequested?.Invoke(target);
    }

    /// <summary>Raised when the document asks the window to open a file of the project (a song it made).</summary>
    public event Action<string>? OpenRequested;

    private bool fitAfterFormat;   // the board fits the view once the formatted song is shown

    // the Studio's own folder of this project for Auto format (the last kind chosen), named by a hash of the project folder
    private string ProjectViewFolder() => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(StudioSettings.DefaultPath)!, "auto-format",
        ReduxPatch.Hash(System.IO.Path.GetFullPath(session.ProjectRoot).ToUpperInvariant())[..24]);

    // Auto format of the chosen blocks: the chooser, then one change for all their places (one step of Undo); pinned blocks and group cards stay
    private void ArrangeBlocks(IReadOnlyList<string> blocks)
    {
        if (Refused("Auto format")) return;
        string folder = ProjectViewFolder();
        AutoFormatOption? choice = AutoFormatDialog.Ask(Window.GetWindow(this), AutoFormat.Load(folder), blocks.Count);
        if (choice is null) return;
        if (!AutoFormat.Save(folder, choice)) StatusChanged?.Invoke("The choice of Auto format could not be kept on disk.");
        _ = FormatBlocksAsync(blocks, choice);
    }

    // Auto format of the inside of a group (its card menu, or the empty board inside it): only its blocks move; its card and every block outside stay
    private void ArrangeGroup(string id)
    {
        if (Refused("Auto format")) return;
        if (LoadGroups().FirstOrDefault(g => g.Id == id) is not { } group) return;
        string folder = ProjectViewFolder();
        AutoFormatOption? choice = AutoFormatDialog.Ask(Window.GetWindow(this), AutoFormat.Load(folder), group.Members.Count);
        if (choice is null) return;
        if (!AutoFormat.Save(folder, choice)) StatusChanged?.Invoke("The choice of Auto format could not be kept on disk.");
        _ = FormatBlocksAsync(group.Members, choice, id);
    }

    // the empty board's Auto format: every block of the song level, or the inside of the open group
    private void ArrangeBoard()
    {
        if (Refused("Auto format")) return;
        if (openGroup is { } open) ArrangeGroup(open);
        else ArrangeBlocks(board.ArrangeAll());
    }

    /// <summary>Formats blocks of the board with one kind of Auto format; a big board is worked out off the UI thread.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <param name="choice">The kind.</param>
    /// <param name="group">The group whose blocks these are (formatted inside it: its card keeps its place), or null for blocks of the board.</param>
    /// <returns>The work.</returns>
    internal async Task FormatBlocksAsync(IReadOnlyList<string> blocks, AutoFormatOption choice, string? group = null)
    {
        if (formatting)
        {
            StatusChanged?.Invoke("Auto format is still running.");
            return;
        }

        formatting = true;
        try
        {
            string before = editor.Text;
            HashSet<string> pinned = Parsed is null ? [] : SongPins.Read(before);
            IReadOnlyList<ArrangeNode> nodes;
            IReadOnlyList<(string From, string To)> links;
            List<IReadOnlyList<string>> groupLists;
            BoardGroup? inside = null;
            List<ArrangeNode> cards = [];
            (double X, double Y) corner = (0, 0);
            IReadOnlyList<ArrangeNode> layoutNodes;
            IReadOnlyList<(string From, string To)> layoutLinks;
            if (group is null)
            {
                nodes = board.ArrangeNodes();
                links = board.ArrangeLinks();
                pinned.UnionWith(board.ArrangeCards());
                groupLists = [.. LoadGroups().Select(g => g.Members)];
                (layoutNodes, layoutLinks) = (nodes, links);
            }
            else
            {
                IReadOnlyList<BoardGroup> groups = lastShown is null ? [] : BlockGroups.Prune(LoadGroups(), lastShown.Nodes.Select(n => n.Name));
                inside = groups.FirstOrDefault(g => g.Id == group);
                if (inside is null || lastShown is null)
                {
                    StatusChanged?.Invoke("The group is not on the board.");
                    return;
                }

                (nodes, links) = GroupInside(BlockGroups.Shown(lastShown, groups, group), inside);
                groupLists = [];

                // the inputs and outputs cards are cleared afterwards, all blocks together; the layout sees the blocks from their own corner,
                // so the shape (snapped to the grid) does not depend on where the group lies and a second run gives the same places
                cards = [.. nodes.Where(n => IsGroupPart(n.Id))];
                List<ArrangeNode> own = [.. nodes.Where(n => !IsGroupPart(n.Id))];
                if (own.Count > 0) corner = (own.Min(n => n.X), own.Min(n => n.Y));
                layoutNodes = [.. own.Select(n => n with { X = n.X - corner.X, Y = n.Y - corner.Y })];
                HashSet<string> ownIds = new(own.Select(n => n.Id), StringComparer.Ordinal);
                layoutLinks = [.. links.Where(l => ownIds.Contains(l.From) && ownIds.Contains(l.To))];
            }

            double aspect = board.ActualWidth > 1 && board.ActualHeight > 1 ? board.ActualWidth / board.ActualHeight : 16.0 / 9;
            Dictionary<string, (double X, double Y)> Work() => AutoFormat.Layout(choice.Kind, layoutNodes, layoutLinks, blocks, pinned, groupLists, aspect);
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<string, (double X, double Y)> placed;
            if (nodes.Count > FormatOffThread)
            {
                StatusChanged?.Invoke($"Auto format: {choice.Label}…");
                placed = await Task.Run(Work);
            }
            else
            {
                placed = Work();
            }

            LastFormatMilliseconds = clock.Elapsed.TotalMilliseconds;
            BeforeFormatWrite?.Invoke();
            if (!string.Equals(editor.Text, before, StringComparison.Ordinal))
            {
                StatusChanged?.Invoke("The song changed during Auto format. Nothing was moved.");
                return;
            }

            if (placed.Count == 0)
            {
                StatusChanged?.Invoke(choice.Kind == AutoFormatKind.NewOnly ? "No new blocks to place." : "Select two or more blocks that are not pinned.");
                return;
            }

            if (inside is not null)
            {
                // the card stays; a card with a place of its own inside the group still wins: the blocks move down together past it, so the middle may move
                HashSet<string> moving = new(inside.Members.Where(m => placed.ContainsKey(m) && !pinned.Contains(m)), StringComparer.Ordinal);
                Dictionary<string, (double X, double Y)> back = placed.Where(p => moving.Contains(p.Key)).ToDictionary(p => p.Key, p => (p.Value.X + corner.X, p.Value.Y + corner.Y));
                placed = AutoFormat.KeepCentre(back, nodes, inside.Members, inside.X is null, inside.Y is null);
                placed = AutoArrange.ClearAsOne(placed, [.. nodes.Where(n => !moving.Contains(n.Id))], nodes);
            }

            Dictionary<string, ArrangeNode> now = [];
            foreach (ArrangeNode n in nodes) now.TryAdd(n.Id, n);
            List<(string Block, int X, int Y)> layout = [.. placed
                .Where(p => !(now.TryGetValue(p.Key, out ArrangeNode? n) && n.Placed && n.X == p.Value.X && n.Y == p.Value.Y))
                .Select(p => (p.Key, (int)Math.Round(p.Value.X), (int)Math.Round(p.Value.Y)))];
            if (layout.Count == 0)
            {
                StatusChanged?.Invoke($"Auto format: {choice.Label}. Nothing moved.");
                return;
            }

            ApplyEdit(
                (doc, text) => Edits.SetLayouts(doc, layout) is { Ok: true } r ? (Edits.Apply(text, r.Edits), null) : (null, "The blocks could not be arranged."),
                $"Auto format: {choice.Label}, {layout.Count} blocks.");
            fitAfterFormat = (group is null || group == openGroup) && !string.Equals(editor.Text, before, StringComparison.Ordinal);   // only when written and in view
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or OverflowException)
        {
            StatusChanged?.Invoke("Auto format failed: " + ex.Message);
        }
        finally
        {
            formatting = false;
        }
    }

    private bool formatting;   // one Auto format at a time: a second one is refused while the first runs

    // the inside of a group for Auto format: its blocks, and its inputs and outputs cards only where the song gives them a place (they then stay, as obstacles);
    // a card without a place is put next to the blocks when the group is shown, so it follows them and no line is written for it
    private static (IReadOnlyList<ArrangeNode> Nodes, IReadOnlyList<(string From, string To)> Links) GroupInside(BlockGraph shown, BoardGroup group)
    {
        bool Kept(GraphNode n) => n.Name switch
        {
            BlockGroups.InCard => group.ProxyIn is not null,
            BlockGroups.OutCard => group.ProxyOut is not null,
            _ => true,
        };
        List<ArrangeNode> nodes = [.. shown.Nodes.Where(Kept).Select(n => new ArrangeNode(n.Name, n.X, n.Y, BlockGraph.NodeWidth, n.Height, n.Type == "master", n.Placed))];
        HashSet<string> ids = new(nodes.Select(n => n.Id), StringComparer.Ordinal);
        List<(string From, string To)> links = [.. shown.Links.Where(l => ids.Contains(l.From) && ids.Contains(l.To)).Select(l => (l.From, l.To)).Distinct()];
        return (nodes, links);
    }

    /// <summary>For a test or a picture: formats the inside of a group with the kind of this id (no chooser).</summary>
    /// <param name="group">The group.</param>
    /// <param name="id">The id of the kind.</param>
    /// <returns>The work.</returns>
    internal Task FormatGroupAsync(string group, string id) =>
        LoadGroups().FirstOrDefault(g => g.Id == group) is { } g ? FormatBlocksAsync(g.Members, AutoFormat.Of(id), group) : Task.CompletedTask;

    /// <summary>Gets or sets a test hook: runs after the layout was worked out and before it is written (a change of the text there cancels the write).</summary>
    internal Action? BeforeFormatWrite { get; set; }

    /// <summary>Gets whether the views were made from the text as it is now (a picture waits for this after an edit).</summary>
    internal bool ViewsAreCurrent => !IsChecking && checkedText is not null && string.Equals(checkedText, editor.Text, StringComparison.Ordinal);

    /// <summary>More blocks than this are formatted off the UI thread.</summary>
    internal const int FormatOffThread = 120;

    /// <summary>Gets how long the last Auto format took to work out, in milliseconds (without the edit of the text).</summary>
    internal double LastFormatMilliseconds { get; private set; }

    /// <summary>For a picture: formats every block of the board with the kind of this id (no chooser).</summary>
    /// <param name="id">The id of the kind.</param>
    /// <returns>The work.</returns>
    internal Task FormatForPictureAsync(string id)
    {
        views.SelectedIndex = 0;
        return openGroup is { } open ? FormatGroupAsync(open, id) : FormatBlocksAsync(board.ArrangeAll(), AutoFormat.Of(id));   // as the menu of the empty board
    }

    /// <summary>For a picture: the menu of a group card, made but not opened, and its top left corner in the window.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The menu and its place, or null when the board shows no card of that group.</returns>
    internal (ContextMenu Menu, Point At)? GroupMenuForPicture(string group) =>
        board.CardMenuForPicture(group) is { } m && Window.GetWindow(this) is { } window ? (m.Menu, board.TranslatePoint(m.At, window)) : null;

    /// <summary>Gets the blocks and cards of the board with their places (for a test).</summary>
    internal IReadOnlyList<ArrangeNode> BoardNodes => board.ArrangeNodes();

    /// <summary>For a picture: the whole board in view, at any zoom.</summary>
    internal void FitBoardForPicture() => board.FitForPicture();

    /// <summary>For a picture: the chooser of Auto format, shown without waiting for it.</summary>
    /// <returns>The window.</returns>
    /// <param name="probe">Text added to every label and line (a check of cut letters).</param>
    internal Window AutoFormatChooserForPicture(string probe = "") =>
        AutoFormatDialog.ForPicture(Window.GetWindow(this), AutoFormat.Load(ProjectViewFolder()), board.ArrangeNodes().Count - board.ArrangeCards().Count, probe);

    private void MoveBlock(string block, double x, double y)
    {
        if (IsBoardCard(block))
        {
            MoveBlocks([(block, x, y)]);   // a group card or the inputs or outputs card inside a group: its place in the view block
            return;
        }

        ApplyEdit((doc, text) => (BlockGraph.Moved(doc, text, block, x, y), "The block could not be moved."), $"Moved {block}.");
    }

    /// <summary>Moves several blocks and group cards as one change that Undo takes back (a block's layout line, a card's place in the view block).</summary>
    /// <param name="places">The new place of each block or card.</param>
    public void MoveBlocks(IReadOnlyList<(string Name, double X, double Y)> places)
    {
        if (places.Count == 0) return;
        List<(string Name, double X, double Y)> blocks = [.. places.Where(p => !IsBoardCard(p.Name))];
        List<(string Name, double X, double Y)> cards = [.. places.Where(p => IsBoardCard(p.Name))];
        string done = places.Count == 1 ? $"Moved {Shown(places[0].Name)}." : $"Moved {places.Count} blocks.";
        (string, int, int)[] moved = [.. blocks.Select(p => (p.Name, (int)Math.Round(p.X), (int)Math.Round(p.Y)))];
        EditSong(
            (text, context) =>
            {
                SongEditResult Place(string t) => ViewEdits.Place(t, context.Parse, moved, MovedCards(cards));
                return cards.Count > 0 ? OnGroups(text, Place) : Place(text);
            },
            done);
        if (cards.Count > 0) ShowGrouped();
    }

    /// <summary>
    /// Lets the person choose the control that steers a parameter (plan C1, web control-choice.js): the controls of the song (not of the block itself), written as a connection
    /// from the control to the parameter as one change that Undo takes back; Disconnect takes it away. A song without a control says how to make one.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="owner">The window the chooser belongs to.</param>
    public void ChooseControl(string block, string parameter, Window? owner)
    {
        AmpleDocument model = Parsed ?? session.Parse(Text);
        SpecData spec = model.Spec ?? session.Spec;
        IReadOnlyList<SongControl> controls = ControlSteering.Controls(model, spec, except: block);
        (string Block, string Output)? current = ControlSteering.Current(model, block, parameter);
        if (controls.Count == 0 && current is null)
        {
            StatusChanged?.Invoke("No control yet: add a follow, curve or map block first; it makes the control that can steer " + parameter + ".");
            return;
        }

        ControlChoice choice = ControlChoiceDialog.Ask(owner, block, parameter, controls, current);
        if (choice.Steer is null && !choice.Disconnect) return;
        string done = choice.Steer is { } c ? $"{block} {parameter} is steered by {c.Block}.{c.Output}." : $"{block} {parameter} is no longer steered by a control.";
        ApplyEdit((_, text) => ControlSteering.Steer(text, spec, block, parameter, choice.Steer, session.Parse), done);
    }

    private void Connect(GraphLink link)
    {
        if (RefusesGroupLink(link)) return;
        string before = editor.Text;
        ApplyEdit((doc, text) => BlockGraph.Connected(doc, doc.Spec ?? session.Spec, text, link), $"Connected {link.From}.{link.Output} to {link.To}.{link.Input}.");
        if (!string.Equals(before, editor.Text, StringComparison.Ordinal)) ShowLinksNow(add: link, remove: null);
    }

    // a link made or removed on the board is drawn at once: the check of the new text (a pause, then two parses) brings the real graph a moment later and replaces this one
    private void ShowLinksNow(GraphLink? add, GraphLink? remove)
    {
        if (lastShown is not { } shown) return;
        List<GraphLink> links = [.. shown.Links.Where(l => l != remove && (add is null || l.To != add.To || l.Input != add.Input))];
        if (add is not null) links.Add(add);
        lastShown = shown.With(shown.Nodes, links);
        ShowGrouped();
    }

    private void Disconnect(GraphLink link)
    {
        if (shownBoard?.RealLinks.TryGetValue(link, out GraphLink? real) == true)
        {
            link = real;   // a link of a group card: the link of the song it stands for
        }
        else if (shownBoard is not null && (IsCard(link.From) || IsCard(link.To)))
        {
            StatusChanged?.Invoke("This line stands for several links. Open the group to delete one of them.");
            return;
        }

        if (RefusesGroupLink(link)) return;
        string before = editor.Text;
        ApplyEdit((doc, text) => BlockGraph.Disconnected(doc, text, link), $"Removed the link to {link.To}.{link.Input}.");
        if (!string.Equals(before, editor.Text, StringComparison.Ordinal)) ShowLinksNow(add: null, remove: link);
    }

    /// <summary>
    /// The name field of a block on the board: a small text box over the name of its card. Enter renames the block and every link and use of it in the song (one change that
    /// Undo takes back, through the same rename as the source editor's F2); Esc or a click elsewhere keeps the name.
    /// </summary>
    /// <summary>
    /// Renames a block as a refactor: the header and every link and use of it in the song change together, as one change that Undo takes back (the board's F2, the Properties
    /// window's (Name) and the source editor's F2 all come here or to the same <see cref="Edits.RenameBlock"/>).
    /// </summary>
    /// <param name="oldName">The block.</param>
    /// <param name="newName">The new name.</param>
    /// <returns>Null when it was renamed, else the reason it was not (a name that is taken).</returns>
    public string? RenameBlock(string oldName, string newName)
    {
        string? refused = null;
        ApplyEdit(
            (doc, text) =>
            {
                EditResult r = Edits.RenameBlock(doc, oldName, newName, Spec);
                refused = r.Ok ? null : r.Error;
                return r.Ok ? (Edits.Apply(text, r.Edits), null) : (null, r.Error);
            },
            $"Renamed {oldName} to {newName}.");
        if (refused is null)
        {
            BlockRenamed?.Invoke(oldName, newName);
            board.SelectBlock(newName);
        }

        return refused;
    }

    /// <summary>Makes the bars of the arrangement wider (positive steps) or narrower.</summary>
    /// <param name="steps">The steps.</param>
    public void ZoomArrangement(double steps) => timeline.ZoomBars(steps);

    /// <summary>Shows what is wrong with a problem in a box at its line in the Source view (a double click on it in the Error List).</summary>
    /// <param name="d">The problem.</param>
    public void ShowProblemTip(Diagnostic d)
    {
        ArgumentNullException.ThrowIfNull(d);
        views.SelectedIndex = 1;   // the Source view
        Dispatcher.BeginInvoke(() => editor.ShowProblemTip(d), System.Windows.Threading.DispatcherPriority.Loaded);   // after the view and the caret moved
    }

    /// <summary>Shows the box of the first problem at once and gives its content (a picture run).</summary>
    /// <returns>The content of the box, or null when the song has no problem.</returns>
    internal FrameworkElement? ShowFirstProblemTipForPicture()
    {
        if (Diagnostics.Count == 0) return null;
        views.SelectedIndex = 1;
        UpdateLayout();
        editor.ShowProblemTip(Diagnostics[0]);
        return editor.OpenPopupContent;
    }

    /// <summary>The help tooltip of a word, for a picture run.</summary>
    internal FrameworkElement? HelpForPicture() => editor.HelpForPicture();

    /// <summary>A line and the hover of the value at a piece of text in it, for a picture run.</summary>
    internal FrameworkElement? ValueTipForPicture(string needle) => editor.ValueTipForPicture(needle);

    /// <summary>Shows the Source view with the clickable names underlined (a picture run).</summary>
    internal void ShowLinksForPicture()
    {
        views.SelectedIndex = 1;
        UpdateLayout();
        editor.ShowLinksForPicture();
    }

    /// <summary>Shows the board at a zoom (a picture run).</summary>
    /// <param name="zoom">The zoom.</param>
    public void ZoomBoardForPicture(double zoom) => board.ShowAtZoom(zoom);

    /// <summary>Gets the build states of the blocks of this song (the engine writes them from its threads; the board reads a snapshot).</summary>
    public BlockBuildStates BuildStates { get; } = new();

    private DispatcherTimer? buildStateTimer;
    private long shownBuildStates = -1;

    /// <summary>A build of this text starts: the cards show the states of the engine, read at most ten times a second and drawn only when something changed.</summary>
    /// <param name="text">The text that is built.</param>
    /// <returns>The build: its reports go there, and <see cref="BuildEnded"/> takes it back.</returns>
    public BlockBuildRun BuildStarted(string text)
    {
        BlockBuildRun run = BuildStates.Start(text);
        buildStateTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => ShowBuildStates(), Dispatcher);
        buildStateTimer.Start();
        ShowBuildStates();
        return run;
    }

    /// <summary>
    /// Shows what is already built when the song opens (H8): the states of a dry run, as if a build of this text had just ended; a build that runs or ran since
    /// is never overwritten.
    /// </summary>
    /// <param name="text">The text the dry run read.</param>
    /// <param name="blocks">The status of each block.</param>
    public void ShowBuiltOnOpen(string text, IReadOnlyList<(string Block, string Status, string? Message)> blocks)
    {
        if (BuildStates.Running || BuildStates.Version > 0) return;
        BuildStates.Start(text).End(blocks);
        ShowBuildStates(always: true);
    }

    /// <summary>Files of the project changed on the disk (H9): the blocks that read them, and what reads those, show "out of date".</summary>
    /// <param name="projectPaths">The project paths of the changed files.</param>
    /// <returns>How many blocks became out of date.</returns>
    public int FilesChanged(IReadOnlyCollection<string> projectPaths)
    {
        if (Parsed is not { } model) return 0;
        // fire-and-forget-ok: as in the check of the song
        _ = ShowFileWavesAsync(model);
        IReadOnlyList<string> stale = StaleReaders.Of(model, projectPaths);
        if (stale.Count == 0) return 0;
        BuildStates.MarkFileChanged(stale);
        ShowBuildStates();
        return stale.Count;
    }

    /// <summary>A build ended or stopped: the cards show its results, or go on with the newer build that took its place.</summary>
    /// <param name="run">The build (<see cref="BuildStarted"/>).</param>
    public void BuildEnded(BlockBuildRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Running) run.End(null);
        if (!BuildStates.Shows(run)) return;
        buildStateTimer?.Stop();
        ShowBuildStates();
    }

    // one redraw of the board when the states changed since the last one
    private void ShowBuildStates(bool always = false)
    {
        long now = BuildStates.Version;
        if (now == shownBuildStates && !always) return;
        shownBuildStates = now;
        if (Parsed is not { } model) return;
        Dictionary<string, CardBuildState> states = BuildStates.Snapshot(model.Blocks.Select(b => b.Name), editor.Text);
        board.SetBuildStates(states);
        playlist.SetBuildStates(states);   // the state of each line of the Playlist (L1)
    }

    // the exact timing of a clip: start bar and length typed in (the arrangement's double click and Enter)
    private void AskClipTiming(string block, int part)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || part < 0 || part >= node.Parts.Count) return;
        Part now = node.Parts[part];
        if (ArrangementDialogs.AskTiming(Window.GetWindow(this), block, now.At, now.Length) is not { } chosen) return;   // cancelled

        if (chosen.At == now.At && chosen.Length == now.Length) return;
        MoveClip(block, part, chosen.At, chosen.Length, moved: true);   // another start moves the clip; its new length is cut or drawn out at the end
    }

    /// <summary>Raised when the person asks to play one block on its own: its name and where in it (0 to 1), or null for the play button (play, or stop when it plays).</summary>
    public event Action<string, double?>? BlockPlayRequested;

    /// <summary>The person clicked the red light of a failed card: the window shows the Build Log at the failed line of the block (BL4).</summary>
    public event Action<string>? BlockFailureRequested;

    /// <summary>Shows which block plays on its own and how far (null: none).</summary>
    /// <param name="block">The block, or null.</param>
    /// <param name="part">The part that has played (0 to 1).</param>
    /// <summary>Shows the marks of Live Preview in the source (J1.1).</summary>
    /// <param name="marks">The marks.</param>
    public void ShowListenMarks(IReadOnlyList<Ample.Serendipity.Playback.ListenMark> marks) => editor.SetListenMarks(marks);

    /// <summary>Shows which blocks run live in the Fuse playback and which play from their take (W64).</summary>
    /// <param name="states">The states by block (empty clears them).</param>
    public void ShowFuseStates(IReadOnlyDictionary<string, FuseKind> states) => board.SetFuseStates(states);

    public void ShowSoloPlay(string? block, double part)
    {
        board.SetSoloBlock(block);
        timeline.SetSoloBlock(block);
        playlist.SetSoloBlock(block);
        playhead.Show(block, part);
    }

    // the power ring of a card: off writes "enabled off", on takes it out again (and a "disabled" flag), as one change that Undo takes back
    private void SwitchBlock(string block, bool on) => ApplyEdit(
        (doc, text) => Edits.OnLines(doc, text, block, (d, t) => Switched(d, t, block, on)) ?? Switched(doc, text, block, on),
        on ? $"Switched {block} on." : $"Switched {block} off.");

    private static (string? Text, string? Error) Switched(AmpleDocument doc, string text, string block, bool on)
    {
        BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == block);
        if (node is null) return (null, $"There is no block named \"{block}\".");
        List<TextEdit> edits = [];
        if (on)
        {
            if (node.Flags.Contains("disabled") && Edits.RemoveFlag(doc, block, "disabled") is { Ok: true } flag) edits.AddRange(flag.Edits);
            if (node.Parameters.Any(p => p.Name == "enabled") && Edits.RemoveParameter(doc, block, "enabled") is { Ok: true } parameter) edits.AddRange(parameter.Edits);
            if (edits.Count == 0) return (null, block + " is already on.");
            return (Edits.Apply(text, edits), null);
        }

        EditResult off = Edits.SetParameter(doc, block, "enabled", "off");
        return off.Ok ? (Edits.Apply(text, off.Edits), null) : (null, off.Error);
    }

    private void AskBlockName(GraphNode node, Rect header)
    {
        if (node.Type == BlockGraph.GroupCardType)
        {
            AskGroupTitle(node, header);
            return;
        }

        if (node.IsGroupPart) return;
        TextBox box = new() { Text = node.Name, MinWidth = Math.Max(120, header.Width - 16), Padding = new Thickness(4, 2, 4, 2), FontSize = 13 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Block name");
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
            string next = box.Text.Trim();
            if (next.Length == 0 || next == node.Name) { popup.IsOpen = false; board.Focus(); return; }
            string? refused = RenameBlock(node.Name, next);
            if (refused is not null)
            {
                hint.Text = refused;   // the field stays open with the reason (a name that is taken)
                hint.Foreground = new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71));
                return;
            }

            popup.IsOpen = false;
            board.SelectBlock(next);
            board.Focus();
        };
        popup.IsOpen = true;
        box.Focus();
        box.SelectAll();
    }

    /// <summary>
    /// Runs a command of the board on the chosen blocks (plan/native-studio-gaps.md B1, B9): copy and cut put the blocks as song text on the clipboard (with their places) and keep the
    /// song beside it (<see cref="BlockClipboard"/>, SongDocument.Clipboard.cs), paste and duplicate add them with what
    /// they need, delete and disconnect takes the links to blocks that stay away first. Each is one change that Undo takes back.
    /// </summary>
    /// <param name="id">The command (board-copy, board-cut, board-paste, board-paste-special, board-duplicate, board-delete-disconnect, board-controls-window).</param>
    /// <returns>True when it was a board command.</returns>
    public bool RunBoardCommand(string id)
    {
        if (RunGroupCommand(id)) return true;
        IReadOnlyList<string> chosen = board.SelectedBlocks;
        switch (id)
        {
            case "board-copy":
            case "board-cut":
                if (chosen.Count == 0) StatusChanged?.Invoke("Choose the blocks to copy first.");
                else CopyBlocks(chosen, cut: id == "board-cut");
                return true;
            case "board-paste":
                StartPaste(special: false);
                return true;
            case "board-paste-special":
                StartPaste(special: true);
                return true;
            case "board-duplicate":
                if (chosen.Count == 0) StatusChanged?.Invoke("Choose the blocks to duplicate first.");
                else DuplicateBlocks(chosen);
                return true;

            case "board-deselect":
                board.SelectBlock(null);
                StatusChanged?.Invoke("Nothing is chosen.");
                return true;

            case "board-save-template":
                if (chosen.Count == 0) { StatusChanged?.Invoke("Choose the blocks first: a template is made from the chosen blocks."); return true; }
                _ = SaveTemplateAsync(chosen);
                return true;
            case "board-controls-window":
                if (chosen.Count == 0) { StatusChanged?.Invoke("Choose a block first: its controls open in a window of their own."); return true; }
                foreach (string block in chosen) ControlsWindowRequested?.Invoke(block);   // one window per chosen block
                StatusChanged?.Invoke($"Opened the controls of {string.Join(", ", chosen)} in a window.");
                return true;
            case "board-delete-disconnect":
                if (chosen.Count == 0) { StatusChanged?.Invoke("Choose the blocks to delete first."); return true; }
                DeleteChosen(chosen, $"Deleted {Count(chosen)} and their links.");
                return true;
            default:
                return false;
        }
    }

    // the template of the chosen blocks goes into templates/<id>.json of the project, through the journal like every file the Studio writes
    private async Task SaveTemplateAsync(IReadOnlyList<string> chosen)
    {
        if (Refused("Save a template")) return;
        AmpleDocument model = Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);
        SongEditResult taken = TemplateEdits.Extract(editor.Text, new SongEditContext(session.Spec, _ => model, session.NoteOptions), chosen);
        TemplateSaveDialog ask = new(chosen, TemplateEdits.LeftOut(model, chosen), taken.Text ?? string.Empty) { Owner = Window.GetWindow(this) };
        if (ask.ShowDialog() != true) return;
        (string? id, string? json, string? error) = ask.Make();
        if (id is null || json is null)
        {
            StatusChanged?.Invoke(error ?? "The template could not be made.");
            return;
        }

        string full = System.IO.Path.Combine(session.ProjectRoot, ProjectTemplates.Folder, id + ".json");
        if (System.IO.File.Exists(full)
            && ChoiceDialog.Ask(Window.GetWindow(this), "Save as template", $"The project has a template \"{id}\" already. Replace it?", ["Replace", "Cancel"]) != 0)
        {
            return;
        }

        try
        {
            await session.SaveFileAsync(full, json);
            StatusChanged?.Invoke($"Saved the template {ask.TemplateName} ({ProjectTemplates.PathOf(id)}).");
            RaiseProjectTemplatesChanged();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusChanged?.Invoke("The template could not be saved: " + ex.Message);
        }
    }

    private static string Count(IReadOnlyList<string> blocks) => blocks.Count == 1 ? blocks[0] : blocks.Count + " blocks";

    /// <summary>Deletes blocks and the links that leave them (Delete, Cut), as one change; each block leaves its group with it.</summary>
    /// <param name="chosen">The blocks.</param>
    /// <param name="done">What the person did.</param>
    internal void DeleteChosen(IReadOnlyList<string> chosen, string done) =>
        ApplyEdit((doc, text) => BlockCopy.DeleteAndDisconnect(doc, text, chosen, session.Parse), done);

    internal void RemoveBlock(string block)
    {
        if (IsCard(block)) Ungroup(block);   // Delete on a group card ungroups it, as on the web
        else if (!IsGroupPart(block)) ApplyEdit((doc, text) => BlockGraph.Removed(doc, text, block), $"Removed {block}.");
    }
}
