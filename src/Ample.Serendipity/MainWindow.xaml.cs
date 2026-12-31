using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using Microsoft.Win32;

namespace Ample.Serendipity;

/// <summary>
/// The native Studio window, laid out like Visual Studio: the Project panel and the Toolbox on the left, every open file as a document tab in the
/// middle (a song with its Blocks, Source, Arrangement and Piano roll views), the properties of the chosen block on the right and the problems below,
/// and Build and play (F5) of the active song with the engine in this process and WASAPI output with a position.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Saves every open file that has changes (Ctrl+Shift+S).</summary>
    public static readonly RoutedUICommand SaveAllCommand = new("Save all", "SaveAll", typeof(MainWindow));

    /// <summary>Opens AMPLE Redux as a tab (Ctrl+Alt+R).</summary>
    public static readonly RoutedUICommand ReduxCommand = new("AMPLE Redux", "Redux", typeof(MainWindow));

    private static readonly string[] ReservedNames =
    [
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    // UI-LAG: the play bar moves on every frame of the screen, the data updates of Pulse and Fuse run together at UiFrameLoop.DataHz (24 Hz) with a time budget
    private readonly UiFrameLoop frameLoop = new();
    private readonly PlayClock playTimer;
    private readonly PlayheadInterpolator playhead = new();

    // the build log and the progress in the status bar (plan/native-studio-build-log.md BL1-BL3): the builds write from their threads, this timer reads every 100 ms
    private readonly BuildLog buildLog = new();
    private readonly BuildLogClock buildLogClock;
    private SongDocument? buildLogSong;
    private readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly TakePlayer audio = new("song");   // the song, on the one output of the Studio (plan/native-studio-fuse.md, Z2)
    private StudioSession? session;
    private readonly BuildCoordinator builds = new();
    private bool windowClosed;
    private readonly VersionGate projectOpens = new();
    private readonly VersionGate fileOpens = new();
    private SongDocument? playingSong;   // the song of the last build: the transport plays it, Live builds it again, the play bar goes to it
    private PlayRegion? freeRegion;      // a region of the player strip that is not whole bars (the arrangement shows no loop range then)
    private SongDocument? lastSong;      // the song that was active last (F5 builds it while a text file is active)
    private string builtText = string.Empty;   // the text of the last build (Live builds again when the text differs)
    private long builtRevision = -1;   // the revision of the song text of that build: the play lights show only while the song is still that text
    private Stream? built;          // the seekable master of the last build
    private double tempo = 120, beatsPerBar = 4;   // of the last build, where it starts
    private ProjectInfo? soundingProject;           // its composition line: what a second is in bars, also over a change of tempo or meter
    private bool seeking;

    /// <summary>Gets a value indicating whether a drag on a position line goes (the sound waits for its release).</summary>
    internal bool SeekGoing => seeking;
    private bool closeConfirmed;    // the question about unsaved files was answered (or not needed): the window may close
    private string? shotPath;
    private string? shotProject;
    private string? shotBlock;
    private string? shotSong;
    private bool shotQueued;

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class behind the window of the start.</summary>
    /// <param name="stage">The start, or null for none.</param>
    internal MainWindow(Startup.StartStage? stage)
    {
        this.stage = stage;
        StartupTrace.Mark("MainWindow fields made (settings read)");
        using (StartupTrace.Phase("InitializeComponent (the XAML of the window)")) InitializeComponent();
        stage?.Done(Startup.StartStep.Window);
        DressBar();   // AMPLE Metal only (MainWindow.Studio.cs)
        // the mark of AMPLE Redux beside its name in the menu (docs/brand); the one of AMPLE Flux follows the system that is on (ShowSourceControlMark)
        ViewReduxItem.Icon = ReduxMark.SmallColour(15);
        AttachWorkflow();   // before the first view asks what it does (MainWindow.Workflow.cs)
        Serendipity.Tracker.TrackerEditorSettings.Use(settings.Tracker);
        UserFolderText.Use(settings.UserFolder);
        Serendipity.Tracker.TrackerExportWindow.Encoder = format => settings.Export.For(format);
        Title = Product.WindowTitle;   // the one place of the title: not in the XAML, so the stage cannot drift from the version
        BrandMark.Fill(TitleBrand, 14, withStage: true);   // the same name in two sizes in the title bar
        BrandMark.Fill(ProjectChipText, 13);   // until a project opens
        AddExtraMenuItems();
        AddPluginMenuItem();
        AddImportMenuItem(ImportProjectItem);
        if (ImportProjectItem.Parent is ItemsControl files && files.Items[files.Items.IndexOf(ImportProjectItem) + 1] is MenuItem added && Hint.GetText(added) is null)
        {
            Hint.SetText(added, "Make a song from the project file of another program");
        }

        playTimer = new PlayClock(frameLoop, Environment.GetEnvironmentVariable("AMPLE_STUDIO_UI_LEGACY") == "1" ? ShowPosition : null);   // the old timer only to measure the difference
        using IDisposable? ctorRest = StartupTrace.Phase("constructor after InitializeComponent");
#if DEBUG
        AddSlowDownMenu();
#endif
        EditFocus.Watch();
        // the docking panels' own colours, by the keys of their theme
        using (StartupTrace.Phase("retint the dock theme")) StudioTheme.RetintKeys(Dock, typeof(AvalonDock.Themes.VS2013.Themes.ResourceKeys));
        // a panel or file that floats gets a window of its own with the theme loaded again: the same colours for it (Z12)
        Dock.LayoutFloatingWindowControlCreated += (_, e) =>
        {
            StudioTheme.RetintWhenLoaded(e.LayoutFloatingWindowControl, typeof(AvalonDock.Themes.VS2013.Themes.ResourceKeys), StudioTheme.Current);
            WatchFloatingWindow(e.LayoutFloatingWindowControl);   // a song in a window of its own gets a header (MainWindow.FloatingHeader.cs)
        };
        SideTabs.Follow(Dock);   // the tabs left of the open files stand in a strip on the edge
        NoticeHost.Place = NoticePlace;   // the notices sit in the document area, not over Properties (Z15)
        TitleNeon.Height = StudioTheme.TitleLineHeight;
        TitleNeon.Effect = StudioTheme.TitleGlow();
        using (StartupTrace.Phase("audio device")) ApplyAudioDevice();
        ListenVolume.Value = settings.Playback.ListenVolume;
        ListeningVolume.Apply(settings.Playback.ListenVolume, audio);
        WireLevels();
        WaveStrip.SeekRequested += WaveSeek;
        WaveStrip.RegionChosen += region => WaveRegion(region);
        WaveStrip.RegionCleared += () => WaveRegion(null);
        Dock.ActiveContentChanged += ActiveContentChanged;
        Dock.PreviewMouseDown += DockMouseDown;
        using (StartupTrace.Phase("document menu + names")) { BuildDocumentMenu(); NameForScreenReaders(); }
        MakeMidiPorts();
        WirePanels();   // before the layout: it can hold them
        using (StartupTrace.Phase("dock layout restore")) ApplyStoredLayout();
        if (!PictureRun)
        {
            LiveToggle.IsChecked = settings.Playback.LiveRebuild;
            LoopToggle.IsChecked = loopSetting = settings.Playback.LoopSong;
        }

        BlockGraphView.LightsOn = settings.Appearance.PlayLights;   // the Lights button of the zoom bar and the setting are one
        BlockGraphView.LightsSwitched += SetPlayLights;
        BlockGraphView.WavesSwitched += SetBlockWaveforms;
        BlockGraphView.ZoomLimits = settings.Appearance.BoardZoomLimits();   // how far the boards zoom out and in
        BlockGraphView.MiniMapOn = settings.Appearance.BoardMiniMap;
        BlockGraphView.MiniMapSwitched += on =>
        {
            settings.Appearance.BoardMiniMap = on;   // the Map button and the setting are one
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
            foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.RedrawBoard();
        };

        Ample.Audio.Engine.ScratchPool.BudgetBytes = settings.Playback.BackgroundBuildMemoryMb * 1024L * 1024;   // the pool of scratch arrays of the engine
        Ample.Engine.Engine.BuildParallelism.ConfigureMemoryShare(Ample.Engine.Engine.BuildParallelism.StudioMemoryShare);
        Playback.FuseBranch.BackgroundMs = PlaybackSettings.RingMs(settings.Playback.StartBufferMs);   // the start buffer of Pulse: how far ahead a heavy branch renders
        Playback.FuseBranch.OutputMs = () => StudioAudioOutput.Shared.OutputLatency.TotalMilliseconds;   // a short ring holds what the output can ask at once
        Playback.FuseBranch.NormalOutputMs = () => StudioAudioOutput.Shared.LatencyMs;
        Playback.PulseProject.BackgroundParallelism = settings.Playback.EffectiveBackgroundThreads();   // the setting; changed in Settings it applies at the next start
        WireMemoryRelief();
        ConnectSeek(Lcd);
        frameLoop.OnFrame(ShowPlayBar);
        frameLoop.OnData(ShowPosition);
        soloTimer.Tick += (_, _) => SoloTick();
        soloFrames.OnFrame(SoloFrame);
        liveTimer.Tick += async (_, _) =>
        {
            liveTimer.Stop();
            if (audio.Playing && LiveToggle.IsChecked == true && playingSong is { } song && song.Text != builtText)
            {
                await BuildAsync(song, BuildKind.Live);
            }
        };
        WireTypingKeys();   // before the shortcuts: a letter that plays a note is no shortcut (MainWindow.TypingKeys.cs)
        PreviewKeyDown += GlobalKeys;
        SecondClick second = new(MidiNotice, HistoryNotice, LookBanner, SourceControlHint);
        PreviewMouseDown += (_, e) => e.Handled |= second.IsLost(e.OriginalSource, e.ClickCount);
        PreviewMouseDown += (_, e) => SideButton(e);
        if (RenderTrace.On)
        {
            RenderTrace.WatchDispatcher(Dispatcher);
            RenderTrace.ProbeInput(Dispatcher);
            RenderTrace.WatchAllocations();
            long lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();   // the time between two frames of the window (a measurement, off by default)
            CompositionTarget.Rendering += (_, _) =>
            {
                RenderTrace.Note("frame", lastFrame);
                lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
            };
        }

        CodeEditor.KeysText = id => KeyMap.KeysOf(settings.Shortcuts.Keys, id);
        CodeEditor.NoteHintsChosen = on =>
        {
            settings.Editor.NoteHints = on;   // the quick action switches the setting, for every open editor
            foreach (IStudioDocument doc in OpenDocuments()) doc.ApplyEditorSettings(settings.Editor);
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        // a sequence file that the rack of a song changes while it is open in a tab: the tab has the change too, with an Undo of its own
        TextFileDocument? Tab(string full) => OpenDocuments().OfType<TextFileDocument>().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
        SongDocument.OpenText = full => Tab(full)?.Text;
        SongDocument.ReplaceOpenText = (full, text, done) =>
        {
            Tab(full)?.RestoreText(text, done);
            (Tab(full) as TextFileDocument)?.SaveSequenceNow();   // the song plays it: not only after the short pause of typing
        };
        TimelineView.OwnKeys = () => settings.Shortcuts.Keys;   // the arrangement runs its clip keys (split, copy, move, timing) from the key map too
        if (settings.Layout.RollLaneHeight is { } savedLane) PianoRollView.LaneHeightDefault = savedLane;
        PianoRollView.LaneHeightChanged += height => { settings.Layout.RollLaneHeight = height; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        PlaylistView.LineHeightChoice = settings.Layout.PlaylistLineHeight;
        PlaylistView.LineHeightChosen += height => { settings.Layout.PlaylistLineHeight = height; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        SongRackView.RowHeightChoice = settings.Layout.RackRowHeight;
        SongRackView.BarsChoice = settings.Layout.RackBars;
        SongRackView.ZoomChosen += () =>
        {
            (settings.Layout.RackRowHeight, settings.Layout.RackBars) = (SongRackView.RowHeightChoice, SongRackView.BarsChoice);
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        PianoRollView.SnapDefault = settings.Roll.Snap;
        PianoRollView.ToolDefault = RollGesture.ToolOf(settings.Roll.Tool);
        PianoRollView.RowHeightDefault = settings.Roll.RowHeight is { } savedRow ? RollGesture.ClampRow(savedRow) : RollGesture.FirstRow;
        PianoRollView.LanesOpenDefault = settings.Roll.LanesOpen ?? false;
        PianoRollView.ToolChosen += chosen => { settings.Roll.Tool = RollGesture.Info(chosen).Id; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        PianoRollView.RowHeightChosen += height => { settings.Roll.RowHeight = height; PianoRollView.RowHeightDefault = height; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        PianoRollView.LanesChosen += open => { settings.Roll.LanesOpen = open; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        PianoRollView.OwnKeys = () => settings.Shortcuts.Keys;   // the piano rolls run their own keys (copy, paste, quantize)   // the right-click menu of the editor shows the person's own keys
        ShowMenuKeys();
        Loaded += async (_, _) =>
        {
            // for the performance goal: how long after the process started the window is up (written only for a picture run)
            Trace($"window loaded {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after the process started");
            StartupTrace.Mark("Loaded");
            await StartAsync();   // the first project (MainWindow.Start.cs)
        };
        Closing += WindowClosing;
        Loaded += (_, _) => StartWaitingNotes();
        if (stage is { IsOver: false }) stage.Finished += SayAtStart;
        else Loaded += (_, _) => SayAtStart();
        Closed += (_, _) =>
        {
            waitTimer?.Stop();
            windowClosed = true;
            visualiser?.Close();
            CancelWaveReads();
            RememberOpenTabs();   // before SaveLayout, which writes the settings
            SaveLayout();
            projectOpens.Next();
            fileOpens.Next();
            foreach (IStudioDocument doc in OpenDocuments()) doc.Close();
            StopSolo();
            ClosePanels();
            CloseLiveMidi();   // before the sound goes: a device gets its last lights and note offs
            Ample.Plugins.Standard.PluginLiveSessions.CloseAll();   // the plugin processes of every project end with the program
            soloAudio.Dispose();
            audio.Dispose();
            built?.Dispose();
            builds.CancelAll();
            sampleCheck?.Dispose();
            filesWatcher?.Dispose();
            session?.RecordProject("Closed the project");
            session?.FlushRedux(TimeSpan.FromSeconds(2));   // closing the window: the steps that are queued are written first (at most two seconds)
            session?.Dispose();
        };
        Explorer.OpenRequested += path => _ = OpenFileAsync(path);
        Explorer.GroupColoursOf = path => (ActiveSong ?? lastSong) is { } shown && string.Equals(shown.Path, path, StringComparison.OrdinalIgnoreCase) ? shown.GroupColours : null;
        Explorer.OutlineReader = path => session?.Spec is { } spec ? SongOutline.Read(File.ReadAllText(path), spec) : [];
        Explorer.BlockRequested += (path, block) => _ = GoToBlockAsync(path, block);
        Explorer.BlockActionRequested += (path, block, action) => _ = OnBlockAsync(path, block, action);
        OutlineView.BlockActionRequested += (path, block, action) => _ = OnBlockAsync(path, block, action);
        Explorer.PreviewRequested += path => { if (AuditionSound(path)) return; if (settings.Documents.PreviewTab) _ = OpenFileAsync(path, preview: true); };
        Explorer.NewSongRequested += folder => _ = NewSongAsync(folder);
        WireProject();   // the file actions of the Project panel (MainWindow.Project.cs)
        WireProjectFiles();   // G4, G7, G9 (MainWindow.ProjectFiles.cs)
        WireSourceControl();   // MainWindow.SourceControl.cs
        Properties.ParameterChanged += ApplyPropertyEdit;   // the same path as the controls windows (B12)
        Toolbox.AddRequested += type =>
        {
            if (ActiveSong is { } host && PluginDropped(host, type, null)) return;
            if (ActiveSong is { } song && components.TryGetValue(type, out ComponentEntry? component)) song.AddComponent(component);
            else if (ActiveSong is { } plain) plain.AddBlock(type);
            else Status.Text = "Open a song to add a block to it.";
        };
        ErrorList.GoToRequested += (line, col) => ActiveDocument?.GoToLine(line, col);
        ErrorList.HelpRequested += () => HelpForProblemClick(ErrorList, new RoutedEventArgs());
        Toolbox.LayerOf = type => ActiveSong?.LayerFor(type);
        Toolbox.LayerRequested += type => { if (ActiveSong is { ChosenBlock: { } block } song) song.AddLayer(block, type); };
        BuildLogView.Log = buildLog;
        SongLogView.LineRequested += line => (songLogSong ?? ActiveSong)?.GoToLine(line, 1);
        WireSongLog();   // the session switches and the CLI output of the song log (Z10)
        Activated += (_, _) => Dispatcher.BeginInvoke(CheckDiskConflicts, DispatcherPriority.ApplicationIdle);   // M13
        // the light of the chosen Fuse or Pulse segment (ModeFx); a minimised window moves nothing
        using IDisposable? fxPhase = StartupTrace.Phase("mode lights + rest of the constructor");
        // the parts of the bar: the position display keeps its format in the settings, the load meter reads the output, the hints follow the pointer
        Lcd.UseSetting(settings.Appearance, PictureRun ? null : () => _ = settings.Save(StudioSettings.DefaultPath));
        LoadMeter.Attach(StudioAudioOutput.Shared.Load);
        WireTransport();   // the mode at the start, pattern or song, the tempo, the metronome (MainWindow.Transport.cs)
        Hints.Watch(this);
        LoadMeter.HintChanged += Hints.Again;
        Lcd.HintElsewhere = () => !BarRow.Folded.Contains(Hints);
        ShowLabels(settings.Appearance.ShowLabels);
        MenuMirror.RouteAccessKeys(MainMenu, MenuMore, () => FindPanel<MenuFold>(MainMenu)?.Folded ?? []);   // Alt+H while Help is in »
        ModeFx.Attach(FuseModeButton, ModeFx.FuseColor, new OrbitLook(OrbitLook.Audio, audio: true));   // the owner's picks: B4 for Fuse, F4 for Pulse
        ModeFx.Attach(PulseModeButton, ModeFx.PulseColor, new ScopeLook());
        BuildFx.Attach(BuildModeButton);
        frameLoop.OnData(FxLevelTick);
        StateChanged += (_, _) =>
        {
            ModeFx.Suspend(FuseModeButton, WindowState == WindowState.Minimized);
            ModeFx.Suspend(PulseModeButton, WindowState == WindowState.Minimized);
        };
        ContentRendered += (_, _) => StartupTrace.Mark("first frame (ContentRendered)");
        // the code of a jump runs once, off the audio thread, not at the first seek: when the start has settled (the first song checked and the UI thread idle), so it never
        // takes the CPU from the start on a machine with few cores; a start without a song starts it when the project is open, and 30 s after the first frame at the latest
        ContentRendered += (_, _) => WarmUpAfter(TimeSpan.FromSeconds(30));
        BuildLogView.BlockRequested += block => (buildLogSong ?? ActiveSong)?.SelectBlock(block);
        BuildLogView.LineRequested += line => (buildLogSong ?? ActiveSong)?.GoToLine(line, 1);
        BuildLogView.HelpRequested += OpenHelp;   // the code of a line leads to its help (BL4, Q2)
        BuildLogView.BlockSourceRequested += block => (buildLogSong ?? ActiveSong)?.GoToBlockSource(block);   // H7: a failed block to its line
        buildLogClock = new BuildLogClock(PullBuildLog);
        AssistantView.CurrentFile = () => session is { } open && ActiveDocument is { } doc ? open.RelativePath(doc.Path) : string.Empty;
        AssistantView.StatusChanged += text => { if (text.Length > 0) Status.Text = text; };
        WireAssistantEditors();
        AssistantView.Accepted += AssistantAccepted;
        AssistantView.Reverted += LiveReverted;
        AssistantView.RiskRequested += ChooseRisk;
        AssistantView.WhoRequested += ChooseAssistant;
        AssistantView.ListWidth = settings.Assistant.ListWidth;
        AssistantView.ListSized += width =>
        {
            settings.Assistant.ListWidth = width;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        KodaHelper.OpenInAssistant += OpenKodaConversation;
        AssistantView.SettingsRequested += () => OpenSettings(string.Empty, "Assistant");
        KodaHelper.Applied += AssistantAccepted;
        KodaHelper.DraftShown += ShowKodaDraft;   // R3: ghosts on the board and the bar of the source
        KodaHelper.Reverted += LiveReverted;
        KodaHelper.RiskRequested += ChooseRisk;
        AssistantSettingsLists.AcknowledgeLive = AcknowledgeLive;   // the settings window asks the same, once
        AssistantSettingsLists.AcknowledgeClaude = AcknowledgeClaude;
        AssistantSettingsLists.AcknowledgeBrowser = AcknowledgeBrowser;
        AssistantView.ModelsKnown += AssistantModelsKnown;
        KodaHelper.Subject = KodaSubjectNow;
        KodaHelper.Knowledge = () => (ActiveSong?.Parsed, session?.Spec);
        KodaHelper.Problems = () => ActiveSong?.Diagnostics;
        KodaLines.Head = () => KodaHelper.HeadIn(KodaLines);
        KodaHelper.LookAt += KodaLookAt;
        KodaHelper.Aimed += KodaAimed;
        KodaHelper.LetGo += KodaLetGo;   // the cross on a chip of the bubble
        KodaHelper.BubbleSized += (width, height) =>
        {
            settings.Assistant.KodaBubbleWidth = width;
            settings.Assistant.KodaBubbleHeight = height;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        KodaInMenus();
        WireMidiDrop();
        KodaHelper.Aiming += KodaAiming;   // Ctrl and drag from Koda (or a quick tap, then drag) points Koda at a block or a line
        KodaHelper.WorkLine += KodaGlance;
        KodaHelper.AssistantBusy = () => AssistantView.Busy;
        KodaHelper.MuteChanged += on => { settings.Assistant.KodaMuted = on; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };   // R3
        KodaHelper.EdgeChanged += on => { settings.Assistant.KodaAtEdge = on; if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        KodaHelper.Moved += (_, _) => OfferTip("koda-moved");   // Q3: the tip that Koda can also aim
        KodaHelper.Moved += (x, y) =>
        {
            settings.Assistant.KodaX = x;
            settings.Assistant.KodaY = y;
            settings.Assistant.Normalize();
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        KodaHelper.Loaded += (_, _) => KodaHelper.MoveTo(settings.Assistant.KodaX, settings.Assistant.KodaY);
        ApplyKodaSetting();
        WireLiveMidi();   // M25: the ports, the router and what they play (MainWindow.MidiIn.cs)
        RestoreMidiIn();   // K2: the channel menu, and MIDI in back on when it was on
        AssistantSettingsLists.Known = settings.Assistant.KnownModels;
        ErrorList.DetailsRequested += d => (ActiveDocument as SongDocument)?.ShowProblemTip(d);
        stage?.Done(Startup.StartStep.AudioAndLayout);
    }

    /// <summary>Gets the song of the selected tab, or null when no song is active.</summary>
    private SongDocument? ActiveSong => ActiveDocument as SongDocument;

    /// <summary>Draws the window into a PNG after the first board is shown, then closes (the --shot option). A block name selects it first.</summary>
    public void ShotWhenReady(string path, string? project, string? block = null)
    {
        shotPath = path;
        shotProject = project;
        shotBlock = block;
    }

    private int shotWaits;

    /// <summary>Draws the settings window (with default settings) into its own PNG, for a picture of it.</summary>
    private void ShotSettingsWindow(string path, string search)
    {
        SettingsWindow window = new(new StudioSettings()) { Owner = this, SearchText = search };
        window.Show();
        ShotWindow(window, path);
        window.Close();
    }

    private static void ShotElement(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        if (element.ActualWidth < 1)   // not in a window: measure it on its own
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)element.ActualWidth), Math.Max(1, (int)element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path)) png.Save(file);
    }

    /// <summary>A picture of a panel floating in its own window (Z12: AMPLE_STUDIO_SHOT_FLOAT=properties); the panel is docked again afterwards.</summary>
    private void ShotFloatingPanel(string id, string path)
    {
        AddLaterPanels();
        ShowPanel(id);
        if (Panel(id) is not { } panel) return;
        panel.FloatingWidth = 360;
        panel.FloatingHeight = 420;
        panel.Float();
        // the docking manager shows the floating window on a later turn of the dispatcher: let it run until it is idle (picture mode only)
        System.Windows.Threading.DispatcherFrame frame = new();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if (Dock.FloatingWindows.FirstOrDefault() is not { } floating) return;
        floating.UpdateLayout();
        // not ShotWindow: a docking window keeps its own title bar; its content lives in a window of its own inside it (an HwndHost), drawn on top
        int width = Math.Max(1, (int)floating.ActualWidth), height = Math.Max(1, (int)floating.ActualHeight);
        DrawingVisual picture = new();
        using (DrawingContext dc = picture.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(floating), null, new Rect(0, 0, width, height));
            foreach (System.Windows.Interop.HwndHost host in Descendants<System.Windows.Interop.HwndHost>(floating))
            {
                if (System.Windows.Interop.HwndSource.FromHwnd(host.Handle)?.RootVisual is not FrameworkElement inner || inner.ActualWidth < 1) continue;
                Point at = host.TransformToAncestor(floating).Transform(new Point(0, 0));
                dc.DrawRectangle(new VisualBrush(inner), null, new Rect(at.X, at.Y, inner.ActualWidth, inner.ActualHeight));
            }
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path)) png.Save(file);
        panel.Dock();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (T deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    // where the notices go: the bottom right of the visible document area (asked when a notice is shown, so no work while nothing is said)
    private Thickness? NoticePlace() => DocumentArea() is var (area, parent) ? ToastLook.Margin(area, parent) : null;

    private (Rect Area, Size Parent)? DocumentArea()
    {
        if (NoticeHost.Parent is not FrameworkElement parent) return null;
        foreach (AvalonDock.Controls.LayoutDocumentPaneControl pane in Descendants<AvalonDock.Controls.LayoutDocumentPaneControl>(Dock))
        {
            if (!pane.IsVisible || pane.ActualWidth < 1 || !pane.IsDescendantOf(parent)) continue;
            return (pane.TransformToAncestor(parent).TransformBounds(new Rect(pane.RenderSize)), parent.RenderSize);
        }

        return null;
    }

    // a picture of a window with a menu drawn over it where it would open (the menu is not opened: no window of its own comes up)
    private static void ShotWithMenu(Window window, ContextMenu menu, Point at, string path)
    {
        ThemedChrome.Dress(window);
        window.UpdateLayout();
        int w = (int)window.ActualWidth, h = (int)window.ActualHeight;
        var under = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        under.Render(window);
        menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        int menuWidth = Math.Max(1, (int)Math.Ceiling(menu.ActualWidth));
        int menuHeight = Math.Max(1, (int)Math.Ceiling(menu.ActualHeight));
        var top = new System.Windows.Media.Imaging.RenderTargetBitmap(menuWidth, menuHeight, 96, 96, PixelFormats.Pbgra32);
        top.Render(menu);
        DrawingVisual both = new();
        using (DrawingContext dc = both.RenderOpen())
        {
            dc.DrawImage(under, new Rect(0, 0, w, h));
            dc.DrawImage(top, new Rect(at, new Size(top.PixelWidth, top.PixelHeight)));
        }

        var all = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        all.Render(both);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(all));
        using (FileStream file = File.Create(path)) png.Save(file);
    }

    private static void ShotWindow(Window window, string path)
    {
        ThemedChrome.Dress(window);   // (nothing when it has its title bar already)
        window.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path)) png.Save(file);
    }

    private void TakeShot()
    {
        if (shotWaits < 100 && ActiveSong?.NoteArtsBusy == true)
        {
            shotWaits++;   // the small drawings of the notes are still being made
            DispatcherTimer again = new() { Interval = TimeSpan.FromMilliseconds(200) };
            again.Tick += (_, _) =>
            {
                again.Stop();
                TakeShot();
            };
            again.Start();
            return;
        }

        if (shotPath is null) return;
        Trace("shot");
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MELODY")?.Split(':') is [var melodyBlock, var melodyLine] && ActiveSong is { } melodySong)
        {
            // a picture of the melody editor (I3): AMPLE_STUDIO_SHOT_MELODY=block:melody or block:chords
            MelodyEditorWindow melodyWindow = melodySong.OpenMelodyEditor(melodyBlock, melodyLine);
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MELODY_ADD") is { Length: > 0 } added && melodyWindow.Melody.Ok)
            {
                // a note drawn through the editor's own write path: pitch:beat:length
                string[] p = added.Split(':');
                MelodyNote note = new(int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture),
                    double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture), null);
                melodyWindow.WriteMelody([.. melodyWindow.Melody.Notes, note], "A note for the picture.");
                Status.Text = "melody now: " + melodySong.Text.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("melody", StringComparison.Ordinal))?.Trim();
            }

            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MELODY_LIST") == "1") melodyWindow.ShowList(true);
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MELODY_NOTATION") == "1") melodyWindow.ShowNotation(true);
            melodyWindow.UpdateLayout();
            ShotWindow(melodyWindow, shotPath + ".melody.png");
            melodyWindow.Close();
        }

        ExtraShots(shotPath);

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LLAMA")?.Split(':') is [var llamaBlock, .. var llamaRest] && ActiveSong is { } llamaSong)
        {
            // a picture of the Delay Llama window (S1): AMPLE_STUDIO_SHOT_LLAMA=block, block:set (a Set at u and an open mouth) or block:rec (a recorded sweep)
            LlamaWindow llamaWindow = llamaSong.OpenLlamaWindow(llamaBlock);
            string llamaMode = llamaRest.FirstOrDefault() ?? string.Empty;
            if (llamaMode == "play") llamaWindow.SetModeForPicture("play");   // S3: the Play mode and the keys (nothing sounds in a picture)
            if (llamaMode == "set")
            {
                llamaWindow.SetModeForPicture("set");
                llamaWindow.PadReleased(0.95, 0.9);
            }
            else if (llamaMode == "rec")
            {
                llamaWindow.RecordForPicture(0, Enumerable.Range(0, 12).Select(i => new PadPoint(i * 0.25, 0.05 + (i * 0.08), 0.15 + (i * 0.07))));
                llamaWindow.WriteRecording();
            }

            llamaWindow.UpdateLayout();
            ShotWindow(llamaWindow, shotPath + ".llama.png");
            Status.Text = string.Join("  |  ", llamaSong.Text.Split('\n').Where(l => l.TrimStart().StartsWith("vowel", StringComparison.Ordinal)
                || l.TrimStart().StartsWith("mouth", StringComparison.Ordinal)).Select(l => l.Trim()));
            File.WriteAllText(shotPath + ".llama.txt", llamaSong.Text);
            llamaWindow.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_AVATAR") is { Length: > 0 } avatarList && ActiveSong is { } avatarSong)
        {
            // a picture of avatars on the board (S2): AMPLE_STUDIO_SHOT_AVATAR=block[:resize], several with commas; AMPLE_STUDIO_SHOT_AVATAR_AT=x:y;x:y
            string[] places = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_AVATAR_AT")?.Split(';') ?? [];
            foreach ((string entry, int i) in avatarList.Split(',').Select((e, i) => (e, i)))
            {
                string[] parts = entry.Split(':');
                double[] at = i < places.Length ? [.. places[i].Split(':').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))] : [420, 40];
                avatarSong.Llamas.PlaceForPicture(parts[0], new Point(at[0], at[1]), new LlamaState(60 + (i * 5), 0.3, i % 2 == 0 ? 0.9 : 0.35, 0.9));
                if (parts.Length > 1 && parts[1] == "resize") avatarSong.Llamas.StartResize(parts[0]);
            }

            avatarSong.Llamas.UpdateLayout();
        }

        ShotPluginWindows(shotPath);

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_FADE") is { Length: > 0 } fadeText)
        {
            // a picture of the fade editor (I6) with a fade text, e.g. AMPLE_STUDIO_SHOT_FADE="fadeout(9, 4, equal)"
            FadeEditorWindow fadeWindow = new("fx mix", fadeText, 16, 110) { Owner = this };
            fadeWindow.Show();
            fadeWindow.UpdateLayout();
            ShotWindow(fadeWindow, shotPath + ".fade.png");
            fadeWindow.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SONGLOG") == "1")
        {
            // a picture of the song log with a few events (the engine's own events need a song that logs)
            AddLaterPanels();
            ShowPanel("songlog");
            SourceSite site = new("song", 12, 3, 9);
            SongLogView.Show(
            [
                new LogEvent(1, EventLevel.Warning, "k1", site, "AMP6001", "assert failed: tempo is below 60", "Raise the tempo", null, []),
                new LogEvent(2, EventLevel.Info, "k2", site, null, "bar 1 reached", null, null, []),
                new LogEvent(3, EventLevel.Info, "k2", site, null, "bar 1 reached", null, null, []),
                new LogEvent(4, EventLevel.Debug, "k3", site, null, "gain = 0.8", null, null, []),
            ]);
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_FLOAT") is { Length: > 0 } floatId) ShotFloatingPanel(floatId, shotPath + ".float.png");
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SOUNDCHECK") == "1")
        {
            SoundCheckWindow check = new("shot", _ => { }, (_, _) => null) { Owner = this };
            check.Show();
            check.ShowResult(new SoundCheckResult(
                true,
                string.Empty,
                [
                    new Ample.Engine.Engine.SoundFinding("warning", "sound.clips", "lead", "clips: the loudest sample is at full scale", "volume:-3"),
                    new Ample.Engine.Engine.SoundFinding("warning", "sound.silent", "pad", "silent: no sound in the take", null),
                ],
                new Ample.Engine.Engine.MasterLevels(-0.4, -14.2, -12.8),
                1));
            check.UpdateLayout();
            ShotWindow(check, shotPath + ".soundcheck.png");
            check.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_TOAST") == "1")
        {
            ToastHost.Immediate = true;
            ToastHost.Show("Saved 2 files.");
            ToastHost.Show("Built, with 2 warnings.", ToastKind.Warning);
            ToastHost.Show("Could not save second.amplet: the file is in use.", ToastKind.Error);
            NoticeHost.UpdateLayout();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_GROUP") == "1") ActiveSong?.GroupForPicture();   // a picture of a group card on the board
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_GROUP_TITLE") is { Length: > 0 } groupTitle) ActiveSong?.RenameGroupForPicture(groupTitle);   // after the group is made
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_GROUP_EXPAND") == "1") ActiveSong?.ExpandAllForPicture();   // every card shows its contents
        // the hint of a card's badge (Z17), after the group of the picture is made, so a group card can be the one hovered
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BADGE") == "1") ActiveSong?.BadgeHintForPicture();
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BOARDPERF") is { Length: > 0 } perfFile && ActiveSong is { } perfSong)
        {
            File.WriteAllLines(perfFile, perfSong.MeasureBoardForPicture());   // a measurement of the board with and without groups
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_GROUP_OPEN") is { Length: > 0 } openGroup) ActiveSong?.OpenGroupForPicture(openGroup);   // inside a group
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CARD") is { Length: > 0 } cardTitle && ActiveSong is { } cardSong)
        {
            // pictures of one group card: AMPLE_STUDIO_SHOT_CARD_ZOOMS=1,0.5; AMPLE_STUDIO_SHOT_CARD_PORTS=collapsed; AMPLE_STUDIO_SHOT_CARD_TEST=1 for the test text
            List<double> zooms = [.. (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CARD_ZOOMS") ?? "1").Split(',')
                .Select(z => double.TryParse(z, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : 1)];
            cardSong.CardPictureForShot(
                cardTitle,
                shotPath + ".card",
                zooms,
                Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CARD_PORTS") == "collapsed",
                Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CARD_TEST") == "1");
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_HOVERPERF") is { Length: > 0 } hoverFile && ActiveSong is { } hoverSong)
        {
            File.WriteAllLines(hoverFile, hoverSong.MeasureHoverForPicture(400));   // the cost of a mouse move over the board
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LIGHTSPERF") is { Length: > 0 } lightsFile && ActiveSong is { } lightsSong
            && double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LIGHTSPERF_BAR"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double lightsBar))
        {
            File.WriteAllLines(lightsFile, lightsSong.MeasureLightsForPicture(lightsBar));   // the cost of the play lights with and without the group cards
        }
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CONTROLS") == "1" && ActiveSong is { Parsed: { } controlsModel } controlsSong && controlsModel.Blocks.Count > 0)
        {
            // a picture of the controls window of the first block (B12)
            OpenControlsWindow(controlsSong, controlsModel.Blocks[0].Name);
            if (controlsWindows.LastOrDefault().Window is { } controlsWindow)
            {
                controlsWindow.UpdateLayout();
                ShotWindow(controlsWindow, shotPath + ".controls.png");
                controlsWindow.Close();
            }
        }

        string? zoomText = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_ZOOM");
        if (double.TryParse(zoomText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double shotZoom))
        {
            ActiveSong?.ZoomBoardForPicture(shotZoom);   // a closer picture of the cards
        }

        UpdateLayout();
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CARD_SHOW") is { Length: > 0 } showTitle) ActiveSong?.ShowCardForShot(showTitle);
        if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LIGHTS_NOW"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double nowBar) && ActiveSong is { } nowSong)
        {
            // the play lights at a bar without a build (blocks whose level is not known glow at half)
            double nowTempo = nowSong.Parsed?.Project?.Tempo ?? 120, nowBeats = nowSong.Parsed?.Project?.BeatsPerBar ?? 4;
            nowSong.SetLights(nowBar, SongPlaces.SecondsAt(nowSong.Parsed?.Project, nowBar), nowTempo, nowBeats);
            UpdateLayout();
        }

        UpdateLayout();
        // AMPLE_STUDIO_SHOT_SETTINGS=1 draws the settings window; any other text is put in its search box first
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_NEWPROJECT") == "1")
        {
            // a picture of the New project window with its Browse button (M1), drawn from its own window
            NewProjectDialog form = new(string.Empty) { Owner = this };
            form.Show();
            ShotWindow(form, shotPath + ".newproject.png");
            form.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DISK") == "1" && ActiveDocument is { } diskDoc)
        {
            // a picture of the question about a file that another program changed (M13): the file text is made up
            string other = diskDoc.Text.Replace("tempo 100", "tempo 140", StringComparison.Ordinal) + "# changed by another program\n";
            ChoiceDialog ask = new(
                Product.Title,
                Path.GetFileName(diskDoc.Path) + " was changed by another program, and it has changes here too. Which text stays?",
                ["Load the text of the file (Undo brings mine back)", "Keep my text (the next save replaces the file)"],
                ("Open here", diskDoc.Text),
                ("In the file", other))
            { Owner = this };
            ask.Show();
            ask.UpdateLayout();
            ShotWindow(ask, shotPath + ".disk.png");
            ask.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PROJSETTINGS") == "1" && session is { } settingsSession)
        {
            // a picture of the project settings window (M2)
            ProjectSettingsWindow projectSettings = new(settingsSession) { Owner = this };
            projectSettings.Show();
            projectSettings.Show(Task.Run(() => settingsSession.ReadProjectSettingsAsync()).GetAwaiter().GetResult());
            ShotWindow(projectSettings, shotPath + ".projsettings.png");
            projectSettings.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_STORAGE") == "1" && session is { } storageSession)
        {
            // a picture of the storage window (M5)
            StorageWindow storage = new(storageSession, () => { }) { Owner = this };
            storage.Show();
            storage.Load(Task.Run(() => storageSession.StorageOverviewAsync(CancellationToken.None)).GetAwaiter().GetResult());
            ShotWindow(storage, shotPath + ".storage.png");
            storage.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MODE") is { Length: > 0 } shotMode)
        {
            // a picture of the play mode buttons: AMPLE_STUDIO_SHOT_MODE=build, fuse or pulse (Pulse is greyed while Fuse is off)
            SetPlayMode(shotMode == "pulse" ? PlayMode.Pulse : shotMode == "fuse" ? PlayMode.Fuse : PlayMode.Build);
            UpdateLayout();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PACKS") == "1")
        {
            PacksWindow packs = new(session?.ProjectRoot ?? Directory.GetCurrentDirectory()) { Owner = this };
            packs.Show();
            ShotWindow(packs, shotPath + ".packs.png");
            packs.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DOCTOR") == "1")
        {
            // a picture of the Doctor window (M9)
            DoctorWindow doctor = ShowDoctor(this);
            string[] devices = [.. AudioDevices.List().Select(d => d.Name)];
            doctor.Fill(DoctorChecks.Machine(ExportEngines.Here(), SongExport.FindFfmpeg(), CodexLocator.Find(null) is not null, devices));
            ShotWindow(doctor, shotPath + ".doctor.png");
            doctor.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_EXPORT") is { Length: > 0 } exportShot)
        {
            // a picture of the export settings window: AMPLE_STUDIO_SHOT_EXPORT=wav, flac, flacmissing, mp3, mp3:lame, mp3:mf or mp3:ffmpeg
            string[] shotParts = exportShot.Split(':');
            ExportFormat shotFormat = ExportOptions.FormatOf("." + shotParts[0].Replace("missing", string.Empty)) ?? ExportFormat.Wav;
            ExportFormatOptions shotOptions = new();
            if (shotParts.Length > 1) shotOptions.Engine = shotParts[1] switch { "mf" => Mp3Engine.MediaFoundation, "ffmpeg" => Mp3Engine.Ffmpeg, _ => Mp3Engine.Lame };
            ExportDialog shotDialog = new(shotFormat, shotOptions, ExportEngines.Here(), !shotParts[0].EndsWith("missing", StringComparison.Ordinal)) { Owner = this };
            shotDialog.Show();
            ShotWindow(shotDialog, shotPath + ".export.png");
            shotDialog.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SETTINGS") is { Length: > 0 } settingsShot)
        {
            ShotSettingsWindow(shotPath + ".settings.png", settingsShot == "1" ? string.Empty : settingsShot);
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_STEER") == "1")
        {
            // a picture of the control chooser of a parameter (plan C1), with made-up controls
            SongControl[] made = [new("sweep", "level", "control", "sweep.level"), new("hz", "level", "control<Hz>", "hz.level (Hz)")];
            ControlChoiceDialog chooser = new("lp", "cutoff", made, ("hz", "level")) { Owner = this };
            chooser.Show();
            ShotWindow(chooser, shotPath + ".steer.png");
            chooser.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_COPYCONFLICT") == "1")
        {
            // a picture of the question of the file picker when the name of a file from outside is taken (Z7)
            CopyPlan taken = new("assets/audio/kick.wav", Path.Combine(Path.GetTempPath(), "none", "kick.wav"), true);
            ChoiceDialog question = new("File already exists", FilePickerCopy.Question(taken, 96_312, 182_044), FilePickerCopy.Answers, null, null) { Owner = this };
            question.Show();
            ShotWindow(question, shotPath + ".copyconflict.png");
            question.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CLEANUP") == "1")
        {
            // a picture of the cleanup question with a made-up preview that has work to do
            Ample.Storage.Projects.BlackBoxSettings rules = new(10L * 1024 * 1024 * 1024, 90, 365);
            Ample.Storage.BlackBox.CompactionPreview made = new(14, 48_210, 3, 2_400L * 1024 * 1024, 610L * 1024 * 1024, rules.BudgetBytes, 52_000);
            ChoiceDialog question = new("Clean up AMPLE Redux", ReduxCleanup.Describe(made, rules), ["Clean up", "Cancel"], null, null) { Owner = this };
            question.Show();
            ShotWindow(question, shotPath + ".cleanup.png");
            question.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_KODAEXPLAIN") == "1" && ActiveSong?.Parsed is { } explainSong)
        {
            // Koda tells about an effect and about the song from the documentation alone (no assistant asked): one picture each
            string file = ActiveDocument is { } open && session is { } current ? current.RelativePath(open.Path) : "song.amplet";
            string effect = explainSong.Blocks.FirstOrDefault(b => b.Type is "reverb" or "delay" or "eq" or "compressor")?.Name ?? explainSong.Blocks.First().Name;
            KodaSubject onEffect = new(file, effect, string.Empty);
            KodaHelper.ExplainForPicture(onEffect);
            UpdateLayout();
            KodaLookAt(onEffect);
            for (int i = 0; i < 90; i++) KodaLines.Advance(16);
            KodaLines.InvalidateVisual();
            UpdateLayout();
            ShotWindow(this, shotPath + ".koda-effect.png");
            KodaLines.Clear();
            for (int i = 0; i < 60; i++) KodaLines.Advance(16);
            KodaHelper.ExplainForPicture(new KodaSubject(file, string.Empty, string.Empty));
            KodaLines.Clear();   // about the whole song: no line to a block
            for (int i = 0; i < 60; i++) KodaLines.Advance(16);
            KodaLines.InvalidateVisual();
            UpdateLayout();
            ShotWindow(this, shotPath + ".koda-file.png");
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_KODAFILM") is { Length: > 0 } filmFolder)
        {
            KodaLayer.FilmForPicture(filmFolder, (Brush)FindResource("Back"));
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_KODA") == "1")
        {
            // Koda with an open bubble in the window, and a row of every emotion on its own
            string block = ActiveSong?.Parsed?.Blocks.FirstOrDefault()?.Name ?? string.Empty;
            string file = ActiveDocument is { } open && session is { } current ? current.RelativePath(open.Path) : "song.amplet";
            const string said = "That block makes a sound of its own and feeds the mixer. Change its gain there to make it louder or softer.";
            KodaHelper.ShowForPicture(new KodaSubject(file, block, string.Empty), said, KodaEmotion.Happy);
            UpdateLayout();
            KodaLookAt(new KodaSubject(file, block, string.Empty));   // the line to the block Koda looks at, with a second and a half of its spring
            for (int i = 0; i < 90; i++) KodaLines.Advance(16);
            KodaLines.InvalidateVisual();
            UpdateLayout();
            ShotWindow(this, shotPath + ".koda.png");
            ShotElement(KodaLayer.EmotionStripForPicture(), shotPath + ".koda-emotions.png");
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DOCTIP") == "1" && ActiveSong?.HelpForPicture() is { } helpTip)
        {
            ShotElement(helpTip, shotPath + ".doctip.png");   // the help of a word as the tooltip draws it
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_VALUETIP") is { Length: > 0 } valueNeedles && ActiveSong is { } valueSong)
        {
            int shot = 0;   // the hover of a value: each piece of text (separated by |) gives a picture of its line and its tip
            foreach (string needle in valueNeedles.Split('|'))
            {
                if (valueSong.ValueTipForPicture(needle) is { } valueTip) ShotElement(valueTip, shotPath + $".valuetip{++shot}.png");
            }
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LINKS") == "1" && ActiveSong is { } linkSong)
        {
            linkSong.ShowLinksForPicture();   // the names a Ctrl+click follows, underlined
            UpdateLayout();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PROBLEMTIP") == "1" && ActiveSong?.ShowFirstProblemTipForPicture() is { } tip)
        {
            ShotElement(tip, shotPath + ".problemtip.png");   // the box of the first problem (a popup is not part of the window picture)
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CHECK") == "1" && ActiveSong is { } checkSong)
        {
            // a picture of "What ample check would print" for the open song
            string output = SourceDiagnostics.CheckOutput(Path.GetFileName(checkSong.Path), checkSong.AllProblems);
            TextDialog check = new("ample check", "This is what the command line tool prints for this text.", output) { Owner = this };
            check.Show();
            ShotWindow(check, shotPath + ".check.png");
            check.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_TEMPLATE") == "1" && ActiveSong?.Parsed is { } templateSong)
        {
            ShotTemplates(templateSong, shotPath);
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_RECOVERY") == "1" && ActiveSong is { } recoverySong)
        {
            // a picture of the recovery question, with the saved song and a made-up draft of it
            string saved = recoverySong.Text;
            string draft = saved.Replace("mix 25", "mix 40", StringComparison.Ordinal)
                .Replace("reverb space {", "reverb space {" + Environment.NewLine + "  # a line typed before the crash", StringComparison.Ordinal);
            DiffView.PreferUnified = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_UNIFIED") == "1";
            string[] answers = ["Restore the draft", "Discard the draft", "Keep the draft for later"];
            string message = "song.amplet has a recovery draft from today 14:02 with changes that were never saved.";
            ChoiceDialog question = new("Recovery draft", message, answers, ("The file as saved", saved), ("The recovery draft", draft)) { Owner = this };
            question.Show();
            ShotWindow(question, shotPath + ".recovery.png");
            question.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_ROLLWINDOW") == "1" && ActiveSong is { } rollSong)
        {
            rollSong.OpenRollWindow(this);
            if (rollSong.RollWindow is { } rollWindow) ShotWindow(rollWindow, shotPath + ".roll.png");
        }

        // a picture of the review of a MIDI file as a take (D8): the roll must show a midi block with a file
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_TAKEREVIEW") == "1" && ActiveSong?.ShowTakeReviewForShot(this) is { } review)
        {
            ShotWindow(review, shotPath + ".review.png");
            review.Close();
        }
        // AMPLE_STUDIO_SHOT_MENU=Play opens that menu of the menu bar and draws its dropdown into <out.png>.menu.png (a popup is not in the window's picture);
        // "Project>HistoryMenu" draws the submenu with that name (its text, or its x:Name) inside the menu
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MENU") is { Length: > 0 } menuName)
        {
            static string? NameOf(MenuItem m) => (m.Header as string ?? System.Windows.Automation.AutomationProperties.GetName(m))?.Replace("_", string.Empty, StringComparison.Ordinal);
            ItemsControl owner = MainMenu;
            MenuItem? menu = null;
            foreach (string part in menuName.Split('>', StringSplitOptions.TrimEntries))
            {
                menu = owner.Items.OfType<MenuItem>().FirstOrDefault(m => NameOf(m) == part || m.Name == part);
                if (menu is null) break;
                menu.IsSubmenuOpen = true;
                menu.UpdateLayout();
                owner = menu;
            }

            if (menu?.Template.FindName("PART_Popup", menu) is System.Windows.Controls.Primitives.Popup { Child: FrameworkElement drop })
            {
                drop.UpdateLayout();
                ShotElement(drop, shotPath + ".menu.png");
            }

            foreach (MenuItem top in MainMenu.Items.OfType<MenuItem>()) top.IsSubmenuOpen = false;
        }

        // AMPLE_STUDIO_SHOT_FXCOST=5 measures what the mode light costs the UI thread: the time of every dispatcher operation (layout, render, the
        // animation clock) over 5 s with the light off, then 5 s per lit state (Fuse armed, starting, playing; Pulse playing; the Build band); written to <out.png>.fxcost.txt
        if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_FXCOST"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double costSeconds) && costSeconds > 0)
        {
            File.WriteAllText(shotPath + ".fxcost.txt", MeasureFxCost(costSeconds));
        }

        // AMPLE_STUDIO_SHOT_SCALE=1.25 or 1.5 draws the window as a display at 125 % or 150 % would (more pixels per unit)
        double shotScale = double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SCALE"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double asked) ? Math.Clamp(asked, 1, 3) : 1;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ActualWidth * shotScale), (int)(ActualHeight * shotScale), 96 * shotScale, 96 * shotScale, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(shotPath)) png.Save(file);
        shotPath = null;
        closeConfirmed = true;
        Close();
    }

    private bool warmUpQueued;

    // starts the Fuse warm-up once, at the next idle moment of the UI thread after the delay
    private void WarmUpAfter(TimeSpan delay)
    {
        if (warmUpQueued) return;
        if (delay > TimeSpan.Zero)
        {
            DispatcherTimer wait = new() { Interval = delay };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                WarmUpAfter(TimeSpan.Zero);
            };
            wait.Start();
            return;
        }

        warmUpQueued = true;
        Dispatcher.BeginInvoke(Playback.FuseWarmUp.StartInBackground, DispatcherPriority.ApplicationIdle);
    }

    private void Trace(string step) { if (shotPath is not null) File.AppendAllText(shotPath + ".trace.txt", DateTime.Now.ToString("HH:mm:ss.fff ") + step + Environment.NewLine); }

    // AMPLE_STUDIO_PROJECT is a test hook: the UI tests open a scratch project instead of the person's own
    private static string DefaultProject() => Environment.GetEnvironmentVariable("AMPLE_STUDIO_PROJECT") is { Length: > 0 } test ? test :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "AMPLE native", "first-song");

    /// <summary>Opens a project folder (made when it is not a project yet): the explorer shows it and its first song opens.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="atStart">Whether it is the first project, whose tabs come back.</param>
    /// <param name="load">Hears the steps, and why it did not open; null: that is said in this window.</param>
    /// <returns>A task.</returns>
    internal async Task OpenProjectAsync(string folder, bool atStart = false, ProjectLoad? load = null)
    {
        long mine = projectOpens.Next();
        fileOpens.Next();
        if (!await SettleEditsAsync([.. OpenDocuments()]) || !await SettleFilesAsync() || !projectOpens.Owns(mine)) return;
        if (!takes.CanStore && !SettleLastTake()) return;   // with a project that can be written the take goes to its Takes (UseProject)
        if (!AskAboutUnsaved(out bool save)) return;
        if (save && !await SaveAllAsync()) return;
        if (!projectOpens.Owns(mine)) return;
        try
        {
            Trace("open " + folder);
            Status.Text = "Opening " + folder + "…";
            // the window of the question needs its owner on the screen; without an answer the open below says what is wrong and what to do
            if (!PictureRun && IsVisible && Ample.Storage.Takes.StorageFolders.HasOwnToAccept(folder)
                && !AskOwnFolders(folder)) Trace("the links of the project were not accepted");
            StudioSession next;
            using CancellationTokenSource cancelOpen = new();
            using (StartupTrace.Phase("project open (StudioSession.OpenAsync, await)"))
            using (BeginBusy("Opening the project…", cancelOpen.Cancel))
            {
                load?.CancelWith(cancelOpen.Cancel);
                next = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot(), cancelOpen.Token, StudioBehaviour.Of("song.template"));
                load?.CancelWith(null);
            }

            if (load is not null && cancelOpen.IsCancellationRequested)
            {
                next.Dispose();   // the folder was read before Cancel was heard: nothing of it is shown
                throw new OperationCanceledException(cancelOpen.Token);
            }

            load?.Reach(Startup.LoadStep.Panels);
            using IDisposable? afterOpen = StartupTrace.Phase("project shown (explorer, watchers, assistant, toolbox)");
            if (!projectOpens.Owns(mine)) { next.Dispose(); return; }
            StopDebugging();   // a Debug build of the old project ends (MainWindow.Debug.cs)
            builds.CancelAll();
            CancelWaveReads();
            StopAudio();
            CloseAllDocuments();
            closedDocuments.Clear();   // Ctrl+Shift+T reopens files of this project only
            playingSong = null;
            freeRegion = null;
            masterPeaks = null;
            playingWaves = null;
            WaveStrip.Show(null, 120, 4);
            WaveStrip.Caption = null;
            lastSong = null;
            built?.Dispose();
            built = null;
            builtText = string.Empty;
            CloseRedux();   // it reads the black box of the project that is closed
            sampleCheck?.Dispose();
            session?.RecordProject("Closed the project");
            if (session is { } closing)
            {
                Ample.Plugins.Standard.PluginLiveSessions.Forget(closing.ProjectRoot);   // the plugin processes of the closed project end
                PluginKeysChoice.Forget(closing.ProjectRoot);
            }

            MidiLive.LiveInstruments.Shared.EndBuilds(session);
            session?.Dispose();   // Redux writes what is queued in the background (a project switch must not wait for it)
            MemoryMayBeFreed();
            session = next;
            UseProjectWorkflow(next.ProjectRoot);   // the workflow the project prefers, when the person lets projects choose
            NewSampleCheck(next);   // a song's sample files are checked when the person goes to it (MainWindow.SampleCheck.cs)
            next.AskKoda = AskKodaAbout;
            next.BlockBuilt += (path, waves) => FuseWavesIn.Add((next, path, waves));   // UI-LAG: gathered, one load a second at most
            if (remote is { } connected && !string.Equals(connected.ProjectRoot, next.ProjectRoot, StringComparison.OrdinalIgnoreCase)) DisconnectServer();   // W41
            SongLogView.ShowSession(next.ObservationSession);   // a new project starts with the song's own values
            next.Redux.Level = settings.Redux.ParsedLevel;   // before the first step of this project
            next.RecordProject("Opened the project");
            if (!PictureRun)   // a picture run does not touch the person's recent list
            {
                settings.AddRecent(next.ProjectRoot);
                _ = settings.Save(StudioSettings.DefaultPath);   // a failed save only means the recent list is not kept
            }
            await DropUntouchedOfBeforeAsync();   // before the tabs of last time come back (MainWindow.SongCommands.cs)
            UseProjectBreakpoints(next);   // before the first file opens, so its gutter shows them (MainWindow.Debug.cs)
            Explorer.Show(next.ProjectRoot);
            WatchSamples(next);   // H9: a replaced sample makes only its readers out of date
            UseMidiLearn(next.ProjectRoot);   // K3: the controllers of this project
            soundSets?.Close();   // a set belongs to the project it was chosen in
            UseAssistant(next.ProjectRoot);
            EditorButtons.ApplyApp(Ample.Engine.Modules.ModuleService.ProjectLookAt(next.ProjectRoot));   // the project is the workspace: its look
            AskStorageFolders(next);   // SA-05: folders outside the project need a yes first (MainWindow.Approvals.cs)
            AskPluginApprovals(next);   // finding 81: programs a project names need a yes (MainWindow.Approvals.cs)
            AskStoppedImports(next);   // MainWindow.TxExchange.cs
            ShowProjectChip(next.ProjectRoot);   // the project in the title bar, as in Visual Studio
            FillToolbox();
            ShowActive();
            Status.Text = TransportRules.Ready(KeyMap.PlayKeyOf(settings.Shortcuts.Keys));
            Trace("opened");
            await StartSourceControlAsync(next);   // only a project that was made just now (MainWindow.SourceControlActs.cs)
            if (!projectOpens.Owns(mine)) return;
            afterOpen?.Dispose();
            if (shotPath is not null) shotSong = next.FirstSong;
            using IDisposable? tabsPhase = StartupTrace.Phase("tabs restore / first song open (await)");
            IStudioDocument? first = atStart && StartTabs(next.ProjectRoot) is { } tabs ? await RestoreTabsAsync(next, tabs, load) : null;
            if (first is null) load?.Reach(Startup.LoadStep.Tabs, 1, 1);
            first ??= ReferenceEquals(next, session) ? await OpenFileAsync(next.FirstSong) : null;
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_REDUX") is { Length: > 0 } reduxShot)   // a picture of the Redux tab (history: with a change and its preview)
            {
                if (reduxShot == "history" && first is SongDocument shotSongDoc)
                {
                    shotSongDoc.RestoreText(shotSongDoc.Text.Replace("mix 25", "mix 40", StringComparison.Ordinal), "A change for the picture.");
                    shotSongDoc.FlushRedux();
                }

                ShowRedux(onlyActiveFile: reduxShot == "history");
                if (reduxShot == "history") reduxView?.SelectFirstWhenRead();
            }
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_HISTORY") is { Length: > 0 } historyShot) await HistoryForPictureAsync(historyShot);
            if (!projectOpens.Owns(mine) || !ReferenceEquals(next, session)) return;
            if (first is null && shotPath is not null) Close();   // a picture of a song that does not open would wait for ever
        }
        catch (OperationCanceledException)
        {
            if (load is not null) load.Cancelled = true;
            Status.Text = "Opening the project was cancelled.";   // the person pressed Cancel on the busy screen: what was open stays open
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or DirectoryNotFoundException)
        {
            if (!projectOpens.Owns(mine)) return;
            Trace("open failed " + ex.Message);
            if (load is not null)
            {
                load.Failure = ex.Message;   // the window of the start says it, and offers another project
                return;
            }

            if (shotPath is not null) { Close(); return; }
            Say("Could not open the project: " + ex.Message, ToastKind.Error);
        }
    }

    // a block under a song file in the Project panel: open the song and go to the block's line
    private async Task GoToBlockAsync(string path, string block)
    {
        if (await OpenFileAsync(path) is SongDocument song) song.GoToBlockSource(block);
    }

    // an action of the menu of a block in the Project panel: the song opens first
    private async Task OnBlockAsync(string path, string block, string action)
    {
        if (await OpenFileAsync(path) is not SongDocument song) return;
        if (action == "open") song.OpenBlock(block);
        else if (action == "rack") song.ShowBlockInRack(block);
        else if (action == "play") song.PlayAlone(block);
        else if (song.ShowItems(block, null).FirstOrDefault(i => i.Header == action).Run is { } show) show();
        else if (song.IsReadOnly) return;
        else if (action == "duplicate") song.DuplicateBlock(block);
        else if (action == "delete") song.RemoveBlock(block);
    }

    /// <summary>Opens a file of the project as a document tab, or shows its tab when it is open already. Returns the document, or null.</summary>
    internal async Task<IStudioDocument?> OpenFileAsync(string path, bool preview = false)
    {
        if (session is null || RefusedInLook("Open a file")) return null;
        long mine = fileOpens.Next();
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Say("Cannot open " + path + ": " + ex.Message, ToastKind.Error);
            return null;
        }

        if (ShowOpen(full) is { } open) return preview ? open : KeepPreview(open);
        if (MigrationWindow.IsForeignProject(full))
        {
            bool taken = false;
            TakeProject([full], ref taken);
            if (taken) return null;
        }

        if (OpenSoundPreview(full)) return null;   // a sound file opens in its preview window (J4)
        if (SoundFontDocument.Is(full)) return await OpenSoundFontAsync(session, full);   // V5: a SoundFont opens in its read-only viewer
        if (TxPackageDocument.Is(full)) return await OpenTxPackageAsync(session, full);   // V4: an .ampletx package opens in its read-only viewer
        if (MidiImport.IsMidi(full)) return await OpenMidiAsync(session, full);   // V1: a MIDI file opens read-only in its viewer
        if (Tracker.TrackerModuleDocument.Is(full)) return await OpenTrackerModuleAsync(session, full);   // a module opens read-only, with its patterns and its sound
        string extension = Path.GetExtension(full);
        bool song = string.Equals(extension, ".amplet", StringComparison.OrdinalIgnoreCase);
        if (!song && !FileSwitcher.CanOpen(session.RelativePath(full)))   // a text file, or the generated lock (read-only)
        {
            Say(Path.GetFileName(full) + " cannot be opened here.", ToastKind.Error);
            return null;
        }

        string text;
        StudioSession current = session;
        try
        {
            using CancellationTokenSource cancelRead = new();
            // a change of this file from a song is on the disk first, or a draft that the tab offers
            if ((await current.LeaveFilesAsync(full)).Said is { } kept) Say(kept, ToastKind.Error);
            using (BeginBusy("Opening " + Path.GetFileName(full) + "…", cancelRead.Cancel)) text = await File.ReadAllTextAsync(full, cancelRead.Token);
        }
        catch (OperationCanceledException)
        {
            if (fileOpens.Owns(mine)) Status.Text = "Opening " + Path.GetFileName(full) + " was cancelled.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!fileOpens.Owns(mine) || current != session) return null;
            Say("Could not open " + Path.GetFileName(full) + ": " + ex.Message, ToastKind.Error);
            return null;
        }

        if (current != session || !fileOpens.Owns(mine)) return null;   // a newer request owns the selection
        if (ShowOpen(full) is { } again) return preview ? again : KeepPreview(again);   // opened twice quickly: the first one wins

        IStudioDocument doc;
        if (song)
        {
            SongDocument songDoc;
            using (StartupTrace.Phase("SongDocument constructor " + Path.GetFileName(full))) songDoc = new(current, full, text);
            songDoc.ApplyControls(settings.Controls);
            songDoc.ShowWaveforms(settings.Appearance.BlockWaveforms);
            songDoc.ShowClipWaveforms(settings.Appearance.ClipWaveforms);
            songDoc.ShowPlaylistTab(settings.Appearance.PlaylistTab);
            WireSong(songDoc);
            if (songDoc.IsChecking) ShowCheckBusy(songDoc);
            doc = songDoc;
        }
        else
        {
            TextFileDocument textDoc = new(current, full, text);
            textDoc.Checked += found => { if (ReferenceEquals(ActiveDocument, textDoc)) ErrorList.Show(found); };   // the problems of a component file
            if (textDoc.Sequencer is { } sequencer)
            {
                sequencer.OutputDeviceId = settings.Playback.OutputDeviceId;   // the loop player of a sequence (plan I1)
                sequencer.ChannelChosen += MidiLive.LiveInstruments.Shared.UseSequencerChannel;   // the keys play the channel that was clicked
                sequencer.LanesEdited += WriteLanes;   // the lanes strip changes the sequencer block of the song
            }
            doc = textDoc;
        }

        doc.StatusChanged += line => Status.Text = line;
        doc.ApplyEditorSettings(settings.Editor);
        doc.ApplyReduxSettings(settings.Redux);
        if (preview) ReplacePreview();   // the next single click replaces the preview tab (H1)
        using (StartupTrace.Phase("AddDocument " + Path.GetFileName(full))) AddDocument(doc, preview);
        StartupTrace.Mark("first tab added");
        OfferDraft(doc, current, text);
        NoteRecentFile(current, full);
        Explorer.Reveal(full);
        return doc;
    }

    /// <summary>
    /// The first check of a song that is opened: the busy screen shows (after its short delay) until the check has ended, so a big song never looks like a window that
    /// hangs. It ends on the check ending, not on its result, so a check that is replaced, fails or finds the document closed cannot leave the screen up.
    /// </summary>
    private void ShowCheckBusy(SongDocument doc)
    {
        IDisposable scope = BeginBusy("Checking " + Path.GetFileName(doc.Path) + "…");
        void Ended()
        {
            if (doc.IsChecking) return;
            doc.CheckEnded -= Ended;
            scope.Dispose();
        }

        doc.CheckEnded += Ended;
        if (!doc.IsChecking) Ended();   // it ended before we subscribed
    }

    /// <summary>
    /// A file that is opened and has a recovery draft (changes that were never saved): the person sees the saved file and the draft side by side and chooses to restore the draft
    /// (one change that can be undone), to discard it (its text goes to Redux first) or to keep it for later. A draft that equals the file is removed without a question.
    /// </summary>
    private void OfferDraft(IStudioDocument doc, StudioSession current, string fileText)
    {
        if (PictureRun) return;
        string relative = current.RelativePath(doc.Path);
        if (current.Drafts.Load(relative) is not { } draft) return;
        if (string.Equals(draft.Text, fileText, StringComparison.Ordinal))
        {
            current.Drafts.Delete(relative);
            return;
        }

        string changed = draft.BaseHash == ReduxPatch.Hash(fileText) ? string.Empty : " The file changed after the draft was made (saved or changed elsewhere): compare before you restore.";
        string when = draft.At.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
        stage?.Finish();   // the question belongs to this window
        int answer = ChoiceDialog.Ask(
            this,
            "Recovery draft",
            $"{Path.GetFileName(doc.Path)} has a recovery draft from {when} with changes that were never saved.{changed}",
            ["Restore the draft", "Discard the draft", "Keep the draft for later"],
            ("The file as saved", fileText),
            ("The recovery draft", draft.Text));
        if (answer == 0)
        {
            doc.RestoreDraft(draft.Text);
            Say("Restored the recovery draft of " + Path.GetFileName(doc.Path) + " (Undo takes it back).");
        }
        else if (answer == 1)
        {
            doc.DiscardDraft(draft);
            Status.Text = "Discarded the recovery draft (its text is kept in AMPLE Redux).";
        }
    }

    private void WireSong(SongDocument doc)
    {
        _ = ShowBuiltOnOpenAsync(doc);   // H8: the cards say what is in the cache before anything is built
        WireTips(doc);   // Q3
        WirePlaces(doc);
        doc.ViewShown += _ => { if (ReferenceEquals(doc, ActiveDocument)) SyncViewButtons(); else SyncFloatingHeaders(); };   // the lit view button of the bar
        doc.Checked += found => SongChecked(doc, found);
        doc.Checked += _ => { if (ReferenceEquals(doc, ActiveDocument)) ShowLcdSong(doc); };   // the 120 BPM of an unparsed song gives way to its own
        doc.Checked += _ => { if (ReferenceEquals(doc, ActiveDocument)) Explorer.FollowColours(doc.Path); };
        doc.Checked += _ => RefreshControlsWindows(doc);   // B12: a controls window follows its block, and closes when the block is gone
        doc.Closed += () => CloseControlsWindows(doc);
        doc.ControlsWindowRequested += block => OpenControlsWindow(doc, block);
        doc.PortListenRequested += (block, port, main) => _ = ListenToPortAsync(doc, block, port, main);   // J3
        WireListen(doc);   // J1
        doc.BlockHelpRequested += type => { if (HelpAnchors.ForBlock(type) is { } anchor) OpenHelp(anchor); };
        doc.TypeDropped += (key, at) => DropOnSong(doc, key, at);
        doc.AddMenu = at => doc.IsReadOnly ? null : AddBlockMenu(doc, at);
        doc.PropertiesRequested += _ => ShowPropertiesOfChosen();   // a block without a window of its own was opened
        doc.ChosenAgain += () => { if (ReferenceEquals(doc, ActiveDocument)) soundSets?.Close(); };   // a set ends at any click on a block of the song (plan/sound-sets, rule 1)
        doc.SelectionChanged += block =>
        {
            if (ReferenceEquals(doc, ActiveDocument)) ShowPatternSwitch();
            if (ReferenceEquals(doc, ActiveDocument)) FollowStrum(doc);
            if (ReferenceEquals(doc, ActiveDocument)) ShowProperties();
            if (ReferenceEquals(doc, ActiveDocument) && block is not null) Explorer.FollowSong(doc.Path, block);
            if (ReferenceEquals(doc, ActiveDocument)) RefreshLiveSounds();   // the keys play the chosen block
            if (ReferenceEquals(doc, playingSong)) _ = ShowStripForAsync(block);
        };
        doc.SeekRequested += bar =>
        {
            bool onFuse = FuseChainHost.Shared is { Playing: true } running && ReferenceEquals(running.PlayingSong, doc);
            if (!TransportLoaded)
            {
                SetStartBar(doc, bar);   // it stands still: the next Play starts here (issue 46)
                return;
            }

            if (!onFuse && !ReferenceEquals(doc, playingSong))
            {
                doc.SetPlayBar(null);   // another song plays: a line that was dragged here does not stay
                return;
            }

            SeekTo(SongPlaces.SecondsAt(soundingProject, bar));   // Build, Fuse and Pulse alike
        };
        doc.PauseRequested += () =>
        {
            if (PatternLoops || ActNow() == TransportAct.Pause) PlayPauseClick(this, new RoutedEventArgs());   // never starts anything
        };
        doc.LoopChanged += range => LoopRangeChanged(doc, range);
        WireLlamas(doc);
        doc.OpenFileAt += target => _ = OpenFileAtAsync(target);
        doc.AskKodaRequested += AskKodaNow;
        doc.OpenRequested += path => _ = OpenFileAsync(path);
        doc.BlockPlayRequested += (block, part) => _ = PlayBlockAsync(doc, block, part);
        doc.RecordRequested += (track, bar) => RecordOnTrack(doc, track, bar);
        doc.BlockRenamed += KitRenamed;
        doc.BlockRenamed += (from, to) => takes.Renamed(doc, from, to);   // a block that came along with a take is still that block
        doc.BlockFailureRequested += block =>
        {
            ShowBuildLog();
            BuildLogView.Reveal(block);
        };
        doc.TextChanged += RefreshTransport;   // a paused sound of the text before is not played on: the button says so
        doc.TrackerPlayRequested += () => _ = BuildAndPlayAsync();
        doc.TrackerImportRequested += path => _ = ImportTrackerAsync(path, doc);
        doc.TrackerExportRequested += block => _ = ExportTrackerBlockAsync(doc, block);
        doc.TrackerNotesRequested += block => _ = SendNotesToTrackerAsync(doc, block);
        WireStepLoop(doc);   // F7: the Loop of a step editor
        WireHear(doc);
        doc.PreviewPlayRequested += (block, text) => _ = PlayBlockAsync(doc, block, null, text);
        doc.LineMarksChanged += byHand => HearLineMarks(doc, byHand);
        doc.LiveLinesRequested = (lines, muted, solo) => TryLiveLines(doc, lines, muted, solo);   // L1.6: live from the last build   // the Playlist preview (L1): a text that is never saved
        doc.TextChanged += () =>
        {
            if (ReferenceEquals(doc, playingSong) && audio.Playing && LiveToggle.IsChecked == true) { liveTimer.Stop(); liveTimer.Start(); }
        };
    }

    private async Task<bool> TrySaveAsync(IStudioDocument doc)
    {
        try
        {
            await doc.SaveAsync();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say("Could not save " + Path.GetFileName(doc.Path) + ": " + ex.Message, ToastKind.Error);
            return false;
        }
    }

    private async Task<bool> TrySaveCurrentAsync(IStudioDocument doc)
    {
        SaveResult result = await SaveGuard.SaveAsync(() => TrySaveAsync(doc), () => doc.Dirty);
        if (result == SaveResult.Changed) Status.Text = "The document changed while saving; save it again before closing.";
        return result == SaveResult.Saved;
    }
    /// <summary>Saves every open file with changes; false when one of them could not be saved.</summary>
    private async Task<bool> SaveAllAsync()
    {
        List<IStudioDocument> dirty = OpenDocuments().Where(d => d.Dirty).ToList();
        foreach (IStudioDocument doc in dirty)
        {
            if (!await TrySaveCurrentAsync(doc)) return false;
        }

        if (OpenDocuments().Any(d => d.Dirty))
        {
            Status.Text = "A document changed while saving; save it again before closing.";
            return false;
        }
        if (dirty.Count > 0) Status.Text = dirty.Count == 1 ? "Saved 1 file." : $"Saved {dirty.Count} files.";
        return true;
    }

    /// <summary>
    /// Asks once what to do with the open files that have changes (Save all, Don't save, Cancel). Returns false on Cancel; <paramref name="save"/> says
    /// whether they should be saved. Nothing is asked when no file has changes.
    /// </summary>
    private bool AskAboutUnsaved(out bool save)
    {
        save = false;
        List<IStudioDocument> dirty = OpenDocuments().Where(d => d.Dirty).ToList();
        if (dirty.Count == 0) return true;
        string names = string.Join(Environment.NewLine, dirty.Select(d => "  " + Path.GetFileName(d.Path)));
        int answer = StudioMessage.Ask(
            this,
            Product.Title,
            "Save the changes to these files?" + Environment.NewLine + Environment.NewLine + names + Environment.NewLine + Environment.NewLine
                + "Save all saves them, Keep drafts keeps a recovery draft of each one (it is offered again when the file is opened).",
            ["Save all", "Keep drafts", "Cancel"]);
        if (answer == 2) return false;
        save = answer == 0;
        if (save) return true;
        // nothing is thrown away: the drafts are offered again. Z43: when a draft cannot be written, the close or the switch stops and says which files
        List<string> failed = [.. dirty.Where(d => !d.KeepDraft()).Select(d => "  " + Path.GetFileName(d.Path))];
        if (failed.Count == 0) return true;
        StudioMessage.Tell(
            this,
            Product.Title,
            "A recovery draft could not be written for these files, so they stay open:" + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine, failed) + Environment.NewLine + Environment.NewLine
                + "Save them, or free space in the Studio's settings folder, and close again.",
            StudioMessageKind.Warning);
        return false;
    }

    private bool settling;   // the window waits for a tracker before it closes
    private bool editsSettled;

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (closeConfirmed || shotPath is not null) return;
        LandKnobs();   // before the question: what a knob of a device turned is part of the song
        // an edit of a tracker needs a moment: the window closes again once the text has it
        bool settled = editsSettled;
        editsSettled = false;
        if (!settled && (TrackersOf(OpenDocuments()).Exists(t => t.HasWork) || session is { Sequences.Any: true }))
        {
            e.Cancel = true;
            if (settling) return;
            settling = true;
            try
            {
                editsSettled = await SettleEditsAsync([.. OpenDocuments()]) && await SettleFilesAsync();
            }
            finally
            {
                settling = false;
            }

            if (editsSettled) _ = Dispatcher.BeginInvoke(Close, DispatcherPriority.Background);
            return;
        }

        if (!SettleLastTake()) { e.Cancel = true; return; }   // a take that is kept is a change too
        if (!AskAboutUnsaved(out bool save)) { e.Cancel = true; return; }
        if (!save) return;
        e.Cancel = true;   // saving takes a moment: the window closes again once it is done
        if (!await SaveAllAsync()) return;
        closeConfirmed = true;
        _ = Dispatcher.BeginInvoke(Close, DispatcherPriority.Background);
    }

    /// <summary>Shows the active document in the tool windows: its problems, its chosen block, its path, and its place in the explorer.</summary>
    private void ShowActive()
    {
        NotePlaceSoon();
        FollowHistory();
        IStudioDocument? doc = ActiveDocument;
        if (doc is SongDocument song && !LookOnly) lastSong = song;   // a song that is only looked at is never the one to build or play
        // the name of the file inside the project, never the path on this computer (it holds the name of the person's profile folder)
        Hints.SongName = doc is null ? string.Empty : session is { } open ? open.RelativePath(doc.Path) : Path.GetFileName(doc.Path);
        ErrorList.Show(doc?.Diagnostics ?? Array.Empty<Diagnostic>());
        CountProblems(doc?.Diagnostics);
        ShowProperties();
        ShowPulseModeSoon();
        if (!LookOnly) CheckActiveSongSamples();
        ShowSongPanels(doc as SongDocument);   // the Templates panel (agent OS)
        RefreshLiveSounds();
        SyncViewButtons();
        if (doc is not null && !LookOnly) Explorer.Reveal(doc.Path);
        if (doc is SongDocument opened && !LookOnly) Explorer.FollowSong(opened.Path, opened.SelectedNode?.Name);
        if (reduxView is not null && session is { } current) reduxView.SetCurrentFile(doc is null ? null : current.RelativePath(doc.Path));
    }

    private void SongChecked(SongDocument doc, IReadOnlyList<Diagnostic> found)
    {
        WarmUpAfter(TimeSpan.Zero);
        Trace($"checked (the UI thread needed {doc.ApplyMilliseconds:0.0} ms to show it: {doc.ApplyParts})");
        if (ReferenceEquals(doc, ActiveDocument))
        {
            ErrorList.Show(found);
            CountProblems(found);
            if (session is not null) Properties.ShowChecked(doc.SelectedNode, doc.Parsed?.Spec ?? session.Spec, doc);   // kept when nothing it shows changed
            RefreshComponents(doc);
            RefreshLiveSounds();
        }
        else if (doc is { IsSettled: true, Parsed: { } read })
        {
            CurveTurns.Seen(doc.Path, read, CurveTurns.Mark);
        }

        UseMidiOut();
        Trace("listed");
        if (shotPath is null || shotQueued || !string.Equals(doc.Path, shotSong, StringComparison.OrdinalIgnoreCase)) return;
        shotQueued = true;
        if (shotBlock is not null) doc.SelectBlock(shotBlock);
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_TOOLBOX") == "1") ShowPanel("toolbox");   // a picture of the Toolbox instead of the Project panel
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PANEL") is { Length: > 0 } shotPanel) ShowPanel(shotPanel);   // or of another panel, by its id
        if (int.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_TAB"), out int shotTab)) doc.ViewIndex = shotTab;
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_KEYS") is { Length: > 0 } shotKeys)
        {
            // a picture of keyboard control: AMPLE_STUDIO_SHOT_KEYS=Tab,Tab,L presses those keys in the view that is shown
            Key[] pressed = [.. shotKeys.Split(',').Select(k => Enum.TryParse(k.Trim(), out Key key) ? key : Key.None).Where(k => k != Key.None)];
            Dispatcher.BeginInvoke(() => doc.PressForPicture(pressed), DispatcherPriority.ApplicationIdle);
        }
        string shotMixer = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MIXER") ?? string.Empty;
        if (shotMixer == "1") Dispatcher.BeginInvoke(doc.MixerForPicture, DispatcherPriority.ApplicationIdle);
        else if (shotMixer.Length > 0) Dispatcher.BeginInvoke(() => doc.OpenMixerForPicture(shotMixer), DispatcherPriority.ApplicationIdle);
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLAYLIST") is { Length: > 0 } shotPlaylist)
        {
            Dispatcher.BeginInvoke(() => doc.PlaylistForPicture(shotPlaylist), DispatcherPriority.ApplicationIdle);   // a picture of the Playlist (L1)
        }
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BUSY") == "export")
        {
            // a picture of the export modal with its progress and Stop (H5)
            BusyGate.BusyWork shotWork = busy.BeginWork("Exporting song.ample…", () => { });
            shotWork.Report(0.4);
            BusyOverlay.Visibility = Visibility.Visible;
            BusyText.Text = busy.Message;
            BusyBar.IsIndeterminate = false;
            BusyBar.Value = 0.4;
            BusyCancel.Visibility = Visibility.Visible;
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BUSY") == "1")
        {
            busy.Begin("Opening the project…", () => { });   // a picture of the grey busy screen (never ended: the picture run closes the window)
            BusyOverlay.Visibility = Visibility.Visible;
            BusyText.Text = busy.Message;
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_NOTABICONS") == "1")
        {
            settings.Appearance.TabIcons = false;   // a picture with the tab icons off (the settings file is not saved in a picture run)
            ApplyTabIcons();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_REPLACE") == "1") doc.ShowReplace();   // a picture of the find and replace bar

        // a picture with a loop range: AMPLE_STUDIO_SHOT_LOOP=2-3
        string[]? shotLoop = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LOOP")?.Split('-');
        if (shotLoop is [var loopFrom, var loopTo] && int.TryParse(loopFrom, out int shotFrom) && int.TryParse(loopTo, out int shotTo))
        {
            doc.SetLoop(LoopRange.Of(shotFrom, shotTo));
        }
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_MIGRATE") is { Length: > 0 } migrate && session is { } previewing && migrate.Split('@') is [var mBlock, var mTo])
        {
            // a picture of what the migration menu would show first: the preview in the status bar (the dialog is a window of its own)
            Status.Text = string.Join("  |  ", ComponentMenus.PreviewLines(previewing.PreviewMigration(doc.Text, mBlock, mTo)));
        }

        if (ShotSoundPreview()) return;   // a picture of the preview of a sound file (J4)
        if (ShotVisualiserDemo() || ShotVisualiser()) return;   // a picture of the Visualiser
        if (ShotListen()) return;   // a picture of listening while editing (J1)

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_AUTOFORMAT") is { Length: > 0 } formatKind)
        {
            _ = ShotAfterFormatAsync(doc, formatKind);   // a picture of the board after Auto format of one kind, or of the chooser ("chooser")
            return;
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DROP") is { Length: > 0 } dropped)
        {
            _ = ShotAfterDropAsync(doc, dropped);   // a picture after a file was dropped on the board
            return;
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_OPEN") is { Length: > 0 } opened && session is { } openIn)
        {
            _ = ShotAfterOpenAsync(openIn, opened);   // a picture of another file of the project in its editor (a sequence in the sequencer)
            return;
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BUILD") == "1" && session is { } built)
        {
            _ = ShotAfterBuildAsync(doc, built);   // a picture after a build (nothing is played)
            return;
        }

        // the components of the Toolbox are read after the check: a picture of the Toolbox waits a moment for them
        if (Panel("toolbox")?.IsSelected == true) { DispatcherTimer wait = new() { Interval = TimeSpan.FromSeconds(2) }; wait.Tick += (_, _) => { wait.Stop(); TakeShot(); }; wait.Start(); return; }
        _ = Dispatcher.BeginInvoke(TakeShot, DispatcherPriority.ApplicationIdle);
    }

    private void ShowProperties()
    {
        if (session is null) return;
        SongDocument? song = ActiveSong;
        Properties.Show(song?.SelectedNode, song?.Parsed?.Spec ?? session.Spec, song);
        ShowLcdSong(song);
    }

    // what the display says of the playback: the blocks Fuse and Pulse still make, a recording, live (LcdStateRules)
    private readonly BehindLight behindLight = new();
    private readonly SlowTakeWatch slowWatch = new();

    // the setting "When the PC is too slow" is take: a ring that stuttered makes the heaviest block play its take from here on
    private void TakeSlowRings()
    {
        FuseChainHost? host = FuseChainHost.Shared;
        FuseWorkers? workers = FuseWorkers.ForStudio;
        bool on = settings.Playback.WhenTooSlow == SlowChoices.Take && playModeNow == PlayMode.Pulse && host is { Playing: true } && workers is not null;
        if (!slowWatch.Check(on, workers?.Stutters ?? 0)) return;
        if (SlowPick.Heaviest([.. workers!.All.Select(r => (r.Block, r.CostPerSecond, r.Leaf))]) is { } block && host!.TakeSlow(block)) slowWatch.Restart();
    }

    private readonly System.Diagnostics.Stopwatch behindClock = System.Diagnostics.Stopwatch.StartNew();

    private void ShowLcdState(bool playing, bool starting)
    {
        List<BlockCell> cells = [];
        bool onlyMeasures = false;
        if (FuseChainHost.Shared is { Playing: true } or { SegmentOpening: true })
        {
            IReadOnlyDictionary<string, string> measuring = FuseChainHost.Shared!.Measuring;
            onlyMeasures = measuring.Count > 0;
            foreach ((string block, FuseKind kind) in FuseChainHost.Shared!.States)
            {
                cells.Add(kind == FuseKind.Rendering ? BlockCell.Building : kind == FuseKind.Stale ? BlockCell.Pending : BlockCell.Built);
                if (kind is FuseKind.Rendering or FuseKind.Stale && !measuring.ContainsKey(block)) onlyMeasures = false;
            }
        }

        long misses = FuseWorkers.ForStudio?.Misses ?? 0;
        bool behind = behindLight.Update(misses, behindClock.Elapsed);
        LogRingGaps(misses, playing);
        FuseWorkers.Pressed = behind && playing;   // the background builds make room while the time is red
        TakeSlowRings();
        LcdInfo info = new(playModeNow, starting, playing, cells.Count, cells.Count(c => c == BlockCell.Built), FuseChainHost.Shared is { Recording: true }, behind, onlyMeasures);
        LcdVisual visual = LcdStateRules.Map(info);
        Lcd.ShowState(visual, cells);
        Hint.SetText(LcdFace(), LcdStateRules.Hint(info, visual, Lcd.PositionText));
    }

    // which block was not there in time, and when: live-gaps.log beside errors.log
    private void LogRingGaps(long misses, bool playing)
    {
        if (FuseWorkers.ForStudio is not { } workers || (misses == gapsLookedAt && !ringGaps.Waits && !workers.AnyGone)) return;
        gapsLookedAt = misses;
        IReadOnlyList<RingGapRow> gone = workers.TakeGone();   // before the list of those that play
        double outputMs = StudioAudioOutput.Shared.OutputLatency.TotalMilliseconds;
        _ = gapFile.Add(ringGaps.Look(gone, [.. workers.All.Select(RingGaps.RowOf)], DateTime.Now, outputMs, last: !playing));
    }

    private readonly RingGaps ringGaps = new();
    private readonly RingGapFile gapFile = new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(StudioSettings.DefaultPath)!, "live-gaps.log"));
    private long gapsLookedAt;

    private UIElement LcdFace() => (UIElement)Lcd.Content;

    // the display counts in the tempo and meter of this song (also when its parse lands after the song was shown, or it plays while another is shown)
    private void ShowLcdSong(SongDocument? song)
    {
        if (song?.Parsed?.Project is { } project) Lcd.SetSong(project);
        if (ReferenceEquals(song, ActiveSong)) ShowTempoOf(song);
    }

    private static readonly HashSet<string> MixingTypes = new(StringComparer.OrdinalIgnoreCase) { "mixer", "bus", "send", "master" };

    /// <summary>A loop range was set or cleared on a song's arrangement: setting one turns Loop on, and a song that plays jumps into it.</summary>
    private void LoopRangeChanged(SongDocument doc, LoopRange? range)
    {
        if (ReferenceEquals(doc, playingSong))
        {
            freeRegion = null;   // a range of bars replaces a free region
            WaveStrip.SetLoop(range);
        }

        if (range is not { } r)
        {
            Status.Text = "Loop range cleared.";
            return;
        }

        LoopToggle.IsChecked = true;
        Status.Text = $"Loop range: bars {r.Start} to {r.End} (right click the ruler to clear it).";
        if (ReferenceEquals(doc, playingSong) && audio.Playing && SongTime.Region(r, soundingProject) is var span && (audio.Position < span.Start || span.ShouldWrap(audio.Position)))
        {
            audio.Position = span.Start;
        }
    }

    /// <summary>For a picture: drops a file on the empty board below the cards (as a drop from the desktop would), waits for the song check, then takes the picture.</summary>
    /// <summary>
    /// For a picture: opens a file of the project (AMPLE_STUDIO_SHOT_OPEN, a path in the project) and takes the picture of it. A sequence can show a playhead without
    /// playing (AMPLE_STUDIO_SHOT_SEQ_PLAYHEAD, a song bar) and a pattern (AMPLE_STUDIO_SHOT_SEQ_PATTERN).
    /// </summary>
    private async Task ShotAfterOpenAsync(StudioSession current, string relative)
    {
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, relative);
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException)
        {
            Close();   // a picture of a file outside the project is never taken
            return;
        }

        IStudioDocument? doc = await OpenFileAsync(full);
        if (doc is TextFileDocument { Sequencer: { } sequencer })
        {
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SEQ_PATTERN") is { Length: > 0 } pattern) sequencer.ChoosePattern(pattern);
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SEQ_STEP")?.Split(':') is [var channel, var stepBar, var step]
                && int.TryParse(stepBar, out int clickedBar) && int.TryParse(step, out int clickedStep))
                sequencer.ClickStep(channel, clickedBar, clickedStep);   // a click on a step, as the mouse does it (the change is written to the file after a short pause)
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SEQ_ROLL") is { Length: > 0 } rollChannel && sequencer.OpenRoll(rollChannel) is { } rollWindow)
            {
                // a picture of the roll of a notes row (I1)
                await Task.Delay(500);
                ShotWindow(rollWindow, shotPath + ".roll.png");
                rollWindow.Close();
            }

            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SEQ_LANES") == "1") sequencer.ShowLanesForPicture();
            string? playhead = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_SEQ_PLAYHEAD");
            if (double.TryParse(playhead, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double bar))
                sequencer.ShowPlayheadForPicture(bar);
        }

        await Task.Delay(800);
        TakeShot();
    }

    /// <summary>For a picture: formats the board with one kind of Auto format (or shows its chooser), then takes the picture; the time is in the status line.</summary>
    private async Task ShotAfterFormatAsync(SongDocument doc, string kind)
    {
        doc.Fit();
        await Task.Delay(1000);
        if (kind.Split(':') is ["group", var group, var what])
        {
            // group:<id>:menu, the menu of its card; group:<id>:<kind>, the song level after Auto format of the group (.song.png) and the inside of the group
            if (what == "menu")
            {
                if (doc.GroupMenuForPicture(group) is { } m) ShotWithMenu(this, m.Menu, m.At, shotPath + ".menu.png");
            }
            else
            {
                if (what != "none")
                {
                    await doc.FormatGroupAsync(group, what);
                    for (int wait = 0; wait < 100 && !doc.ViewsAreCurrent; wait++) await Task.Delay(200);
                }

                await Task.Delay(500);
                ShotWindow(this, shotPath + ".song.png");
                doc.OpenGroupForPicture(group);
                await Task.Delay(800);
            }

            TakeShot();
            return;
        }

        if (kind == "chooser")
        {
            Window chooser = doc.AutoFormatChooserForPicture();
            chooser.Show();
            ShotWindow(chooser, shotPath + ".chooser.png");
            chooser.Close();
            // the same with a probe text, at 100, 125 and 150 % (a scale of the content stands in for the display scaling): no letter may be cut
            foreach (double scale in new[] { 1.0, 1.25, 1.5 })
            {
                Window probed = doc.AutoFormatChooserForPicture(" Agjpqy ÉÅ");
                if (probed.Content is FrameworkElement body) body.LayoutTransform = new ScaleTransform(scale, scale);
                probed.Show();
                ShotWindow(probed, shotPath + string.Create(System.Globalization.CultureInfo.InvariantCulture, $".chooser-probe-{scale * 100:0}.png"));
                probed.Close();
            }
            TakeShot();
            return;
        }

        if (kind != "none")
        {
            await doc.FormatForPictureAsync(kind);
            string done = Status.Text;
            for (int wait = 0; wait < 100 && !doc.ViewsAreCurrent; wait++) await Task.Delay(200);   // the check of the changed song redraws the board
            await Task.Delay(800);   // then it fits the view
            Status.Text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{done} ({doc.LastFormatMilliseconds:0} ms)");
        }

        doc.FitBoardForPicture();   // a second picture with the whole board, below the smallest zoom of the board
        await Task.Delay(300);
        ShotWindow(this, shotPath + ".whole.png");
        doc.Fit();
        await Task.Delay(300);
        TakeShot();
    }

    private async Task ShotAfterDropAsync(SongDocument doc, string file)
    {
        await doc.DropFileAsync(file, new Point(420, 330), null);
        await Task.Delay(1500);   // the check of the changed song redraws the board
        TakeShot();
    }

    /// <summary>For a picture: builds the song without playing it, gives the board the waveforms, then takes the picture.</summary>
    private async Task ShotAfterBuildAsync(SongDocument doc, StudioSession built)
    {
        string path = doc.Path, text = doc.Text;   // read here: a window control is only for the UI thread
        try
        {
            BlockBuildRun shotStates = doc.BuildStarted(text);   // the picture shows the build states of the cards
            bool logShot = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BUILDLOG") == "1";
            if (logShot)
            {
                // first a picture of the whole window with a made-up progress in the status bar (12 blocks, 3 done, one at 60 %), then the log is cleared for the real build
                BuildRun staged = buildLog.Begin(Path.GetFileName(path), "Picture of the progress", DateTimeOffset.Now);
                for (int i = 1; i <= 12; i++) staged.Report("block" + i, "queued", 0);
                for (int i = 1; i <= 3; i++) staged.Finish("block" + i, "cached");
                staged.Report("block4", "rendering", 0.6);
                PullBuildLog();
                UpdateLayout();
                ShotWindow(this, shotPath + ".progress.png");
                staged.Fail("Picture only: no build ran.", stopped: true);
                buildLog.Clear();
                PullBuildLog();
            }

            BuildRun? shotRun = logShot ? BeginBuildLog(doc, Path.GetFileName(path), "Build and play") : null;
            BuildOutcome outcome = await Task.Run(() => built.BuildAsync(path, text, CancellationToken.None, shotStates, shotRun));
            if (logShot)
            {
                // the Build Log after this build is in the picture
                ShowBuildLog();
                PullBuildLog();
                if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_REVEAL") is { Length: > 0 } revealBlock) BuildLogView.Reveal(revealBlock);   // the click on a red light (BL4)
            }

            if (logShot && Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DEBUGWATCH") == "1")
            {
                // a picture of the Debug panel at a made-up stop, with two watches and one that is not in scope (BL6)
                DebugPanel debugView = ShowDebugPanel();
                debugView.AddWatch("i");
                debugView.AddWatch("kind");
                debugView.AddWatch("missing");
                NotePipeline.DebugVariable[] vars = [new("i", "3", "number"), new("kind", "\"minor\"", "text")];
                debugView.ShowPause(new DebugPause("breakpoint", path, 12, [new DebugFrame(0, "chords", path, 12, 3, vars)]));
                UpdateLayout();
                ShotWindow(this, shotPath + ".debugwatch.png");
            }

            doc.BuildEnded(shotStates);
            outcome.Audio?.Dispose();
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_ANALYSE") is { Length: > 0 } analyseKind && built.LastMasterTakeId is not null)
            {
                // a picture of the analysis window with the result of one analyser (M10)
                AnalysisWindow analysis = new(kind => built.AnalyseMasterAsync(kind)) { Owner = this };
                analysis.Show();
                await analysis.AnalyseAsync(analyseKind);
                ShotWindow(analysis, shotPath + ".analysis.png");
                analysis.Close();
            }

            if (outcome.Waves is { } sources)
            {
                Dictionary<string, WavePeaks> peaks = await Task.Run(() => built.WavePeaksFor(sources, CancellationToken.None));
                doc.SetWaveforms(peaks);
                doc.SetControlCurves(await Task.Run(() => built.ControlCurvesFor(sources, CancellationToken.None)));
                doc.SetReductionCurves(await Task.Run(() => built.ReductionCurves()));
                if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LIGHTS") is { Length: > 0 } litBar
                    && double.TryParse(litBar, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double shotBar))
                {
                    // a picture of the play lights at a bar of the song, as if it played there
                    double shotTempo = doc.Parsed?.Project?.Tempo ?? 120, shotBeats = doc.Parsed?.Project?.BeatsPerBar ?? 4;
                    doc.SetLights(shotBar, SongPlaces.SecondsAt(doc.Parsed?.Project, shotBar), shotTempo, shotBeats);
                    Trace("lit: " + string.Join(",", doc.LitBlocks));
                }
                if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLAYER") == "1")
                {
                    // a picture of the player strip: shown, with a region of two bars and the position a third of the way in
                    settings.Appearance.PlayerWaveform = true;
                    ApplyPlayerWave();
                    WaveStrip.Show(peaks.GetValueOrDefault(string.Empty), doc.Parsed?.Project);
                    WaveStrip.SetLoop(LoopRange.Of(3, 4));
                    if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLAYERMODE") == "free")
                    {
                        WaveStrip.SetRegion(new PlayRegion(WaveStrip.Seconds * 0.27, WaveStrip.Seconds * 0.43));   // a region off the bar lines
                    }

                    if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLAYERMODE") == "block" && sources.FirstOrDefault(s => s.Block == "sq") is { } sq
                        && await Task.Run(() => built.FinePeaksFor(sq, CancellationToken.None)) is { } blockPeaks)
                    {
                        WaveStrip.Show(blockPeaks, doc.Parsed?.Project);   // the fine read, as a selection does
                        WaveStrip.Caption = "Block sq (select nothing for the whole song)";
                    }

                    if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLAYERMODE") == "zoom")
                    {
                        WaveStrip.ZoomTo(new WaveZoom(WaveStrip.Seconds * 0.25, WaveStrip.Seconds * 0.2));   // zoomed in: the minimap shows along the bottom
                    }

                    WaveStrip.SetPosition(WaveStrip.Seconds / 3);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            Trace("build for the picture failed: " + ex.Message);   // the picture is still taken
        }

        await Dispatcher.InvokeAsync(TakeShot, DispatcherPriority.ApplicationIdle);
    }

    private int waveGeneration;
    private int stripGeneration;
    private readonly WaveformRead stripRead = new();   // the newest selection
    private readonly WaveformRead waveRead = new();    // the newest build
    private WavePeaks? masterPeaks;                    // the waveform of the song that plays
    private IReadOnlyList<WaveSource>? playingWaves;   // the sound of each block of that build
    private string? wavesText;                         // the text of the build of those waves: it can be another one than that of the song in the player

    /// <summary>
    /// The player strip follows the selection of the song that plays (a setting): a selected block with sound shows its own waveform (read finely off the UI thread),
    /// nothing selected shows the whole song. Scrubbing still moves the song: a block's sound runs on the song's time.
    /// </summary>
    private Task ShowStripForAsync(string? block)
    {
        int mine = ++stripGeneration;
        StudioSession? current = session;
        WaveSource? source = settings.Appearance.PlayerFollowsSelection && block is not null
            ? playingWaves?.FirstOrDefault(w => w.Block == block)
            : null;
        if (source is null || current is null)
        {
            stripRead.Cancel();
            WaveStrip.Show(masterPeaks, soundingProject);
            WaveStrip.Caption = null;
            return Task.CompletedTask;
        }

        return stripRead.ReadFineAsync(stop => current.FinePeaksFor(source, stop), peaks =>
        {
            if (mine != stripGeneration || current != session) return;
            WaveStrip.Show(peaks ?? masterPeaks, soundingProject);
            WaveStrip.Caption = peaks is null ? null : "Block " + block + " (select nothing for the whole song)";
        });
    }

    private void CancelWaveReads()
    {
        waveRead.Cancel();
        stripRead.Cancel();
    }

    // the Lights button of the board's zoom bar and View > Play lights: one setting for every board
    private void SetPlayLights(bool on)
    {
        BlockGraphView.LightsOn = on;
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.RedrawBoard();
        if (settings is null || settings.Appearance.PlayLights == on) return;
        settings.Appearance.PlayLights = on;
        if (!on) playingSong?.SetLights(null, 0, tempo, beatsPerBar);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    // the waveform button of the zoom bar, the key and View > Waveforms on the blocks: one setting for every board
    private void SetBlockWaveforms(bool on)
    {
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.ShowWaveforms(on);
        if (settings is null || settings.Appearance.BlockWaveforms == on) return;
        settings.Appearance.BlockWaveforms = on;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void WaveformsMenuClick(object sender, RoutedEventArgs e) => SetBlockWaveforms(!settings.Appearance.BlockWaveforms);

    private void PlayLightsMenuClick(object sender, RoutedEventArgs e) => SetPlayLights(!settings.Appearance.PlayLights);

    private void WaveToggleClick(object sender, RoutedEventArgs e)
    {
        settings.Appearance.PlayerWaveform = WaveToggle.IsChecked == true;
        ApplyPlayerWave();
        _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>Shows or hides the player strip as the settings say, and keeps the Wave button in step.</summary>
    private void ApplyPlayerWave()
    {
        bool shown = settings.Appearance.PlayerWaveform;
        WaveToggle.IsChecked = shown;
        WavePanel.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Scrubbing on the strip: play from that moment (nothing happens before a song was built).</summary>
    private void WaveSeek(double seconds)
    {
        SeekTo(seconds);
    }

    /// <summary>Jumps to a place: the Fuse or Pulse playback (the tree is made again there), else the built song in the player.</summary>
    /// <param name="seconds">The place.</param>
    internal void SeekTo(double seconds)
    {
        hearJumped = true;   // the bars of a block that is heard alone do not pull this jump back
        CurveTurns.Release();   // a jump: a knob that was turned on a curve follows the curve again
        switch (SeekPolicy.RouteOf(FuseChainHost.Shared is { Playing: true } or { Making: true }, audio.Playing, built is not null))
        {
            case SeekPolicy.Route.Fuse:
                FuseChainHost.Shared?.SeekSeconds(seconds);   // W13: plays on from there
                break;
            case SeekPolicy.Route.Audio:
                audio.Position = TimeSpan.FromSeconds(seconds);
                ShowPosition();
                break;
        }

        liveTransport?.Moved();
    }

    /// <summary>
    /// A region chosen on the strip turns Loop on. When it covers whole bars it becomes the loop range of the song (the arrangement shows it too); a free region
    /// (not on bar lines) is kept by the window, and the arrangement shows no range while it is set.
    /// </summary>
    private void WaveRegion(PlayRegion? region)
    {
        if (playingSong is not { } song) return;
        LoopRange? bars = region is { } chosen ? SongTime.Bars(chosen, soundingProject) : null;
        if (region is null || bars is not null)
        {
            song.SetLoop(bars);
            LoopRangeChanged(song, bars);
            return;
        }

        PlayRegion free = region.Value;
        song.SetLoop(null);
        freeRegion = free;
        WaveStrip.SetRegion(free);
        LoopToggle.IsChecked = true;
        Status.Text = $"Loop region: {free.From:0.00} s to {free.To:0.00} s (drag its edges to move them, Alt for no snapping; right click clears it).";
        if (audio.Playing && (audio.Position < free.Start || free.ShouldWrap(audio.Position))) audio.Position = free.Start;
    }

    /// <summary>Gets the region the playback loops in: a free region of the strip, or the loop range of the song that plays.</summary>
    private PlayRegion? ActiveRegion() =>
        freeRegion ?? (playingSong?.Loop is { } bars ? SongTime.Region(bars, soundingProject) : null);


    private SampleWatcher? sampleWatcher;

    // H9: one watcher per open project; a change marks the readers in every open song of that project
    private void WatchSamples(StudioSession next)
    {
        sampleWatcher?.Dispose();
        sampleWatcher = new SampleWatcher(next.ProjectRoot, Dispatcher);
        sampleWatcher.Changed += paths =>
        {
            if (!ReferenceEquals(session, next)) return;
            // Pulse keeps a pass, a parse and controls per text: a changed file under the same text needs them again (what this Studio wrote was told then)
            string[] untold = [.. paths.Where(p => !next.KnowsWrite(p))];
            if (untold.Any(p => !p.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase))) next.FilesTouched();
            FuseChainHost.Shared?.FilesChanged(paths, untold);
            int stale = 0;
            foreach (SongDocument song in OpenDocuments().OfType<SongDocument>())
            {
                string[] read = [.. paths.Where(p => !string.Equals(p, next.RelativePath(song.Path), StringComparison.OrdinalIgnoreCase))];
                if (read.Length > 0) stale += song.FilesChanged(read);
            }

            if (stale > 0) Status.Text = $"{paths[0]}{(paths.Count > 1 ? $" and {paths.Count - 1} more" : "")} changed: {stale} block{(stale == 1 ? "" : "s")} out of date.";
        };
    }

    // H8: one dry run off the UI thread when a song opens; the result lands only on the song it was made for, and only if its text is still the one that was read
    private async Task ShowBuiltOnOpenAsync(SongDocument doc)
    {
        if (session is not { } current) return;
        string text = doc.Text;
        IReadOnlyList<(string Block, string Status, string? Message)>? states;
        try
        {
            states = await Task.Run(() => current.BuiltStatesAsync(doc.Path, text));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return;   // only a hint: the first build shows the real states
        }

        if (states is null || !ReferenceEquals(session, current) || !string.Equals(doc.Text, text, StringComparison.Ordinal)) return;
        doc.ShowBuiltOnOpen(text, states);
    }

    /// <summary>Reads the waveforms of the blocks of the built song off the UI thread and gives them to the board, if that song and project still play.</summary>
    private Task LoadWavesAsync(SongDocument song, StudioSession current, IReadOnlyList<WaveSource> sources, string? text) =>
        waveRead.RunAsync(stop => LoadWavesAsync(song, current, sources, text, stop));

    private async Task LoadWavesAsync(
        SongDocument song, StudioSession current, IReadOnlyList<WaveSource> sources, string? text, CancellationToken stop)
    {
        int mine = ++waveGeneration;
        Dictionary<string, WavePeaks> peaks;
        Dictionary<string, ControlLine> curves, reductionCurves;
        MasterMeasure? measured;
        try
        {
            // the master line grows in the Playlist and the strip while it is read (a long take took a while to show at all)
            void SoFar(WavePeaks part) => Dispatcher.BeginInvoke(() =>
            {
                if (stop.IsCancellationRequested || mine != waveGeneration || current != session) return;
                song.ShowMasterSoFar(part);
                WaveStrip.Show(part, soundingProject);
            });
            peaks = await Task.Run(() => current.WavePeaksFor(sources, stop, SoFar));
            curves = await Task.Run(() => current.ControlCurvesFor(sources, stop));   // plan C1: the control lanes
            reductionCurves = await Task.Run(() => current.ReductionCurves());   // compressor 2.0: the panel shows it at the play position
            measured = await Task.Run(() => current.MasterMeasureFor(sources, stop));   // plan E5: the loudness of the master
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or FormatException
            or InvalidDataException or AmpleException)
        {
            return;
        }

        bool owns = ReferenceEquals(song, playingSong) || ReferenceEquals(song, FuseChainHost.Shared?.Song);   // a built song, or the song Fuse plays
        if (stop.IsCancellationRequested || mine != waveGeneration || current != session || !owns) return;
        song.SetWaveforms(peaks);
        song.SetControlCurves(curves);
        song.SetReductionCurves(reductionCurves);
        song.SetMasterMeasure(measured);
        masterPeaks = peaks.GetValueOrDefault(string.Empty);   // the master (the empty name) is the player strip
        playingWaves = sources;
        wavesText = text;
        WaveStrip.Show(masterPeaks, soundingProject);
        WaveStrip.Caption = null;
        if (song.SelectedNode?.Name is { } selected) await ShowStripForAsync(selected);   // a new build of a selected block shows its new sound
    }

    private int laneGeneration;

    /// <summary>Reads the level envelopes of the lanes of the built song off the UI thread and gives them to the mixer, if that song and project still play.</summary>
    private async Task LoadLaneLevelsAsync(SongDocument song, StudioSession current, IReadOnlyList<LaneSource> lanes)
    {
        int mine = ++laneGeneration;
        Dictionary<(string Mixer, int Index), float[]> envelopes;
        bool Mine() => mine == laneGeneration && current == session && ReferenceEquals(song, playingSong);   // else another build, project or song owns the meters now

        // the mixer in view first, and each meter starts when its lane is read: all of them together took half a minute on a long song
        string? inView = song.OpenedMixer;
        LaneSource[] order = [.. lanes.OrderBy(l => l.Mixer == inView ? 0 : 1)];
        void Give(LaneSource lane, float[] envelope) => Dispatcher.BeginInvoke(() => { if (Mine()) song.SetLaneEnvelope(lane, envelope); });
        try { envelopes = await Task.Run(() => current.LaneEnvelopes(order, CancellationToken.None, Give)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException) { return; }
        if (!Mine()) return;
        song.SetLaneEnvelopes(envelopes);
        KeepVisualiserStems(song, lanes, envelopes);
    }

    // adds the block of an installed plugin for a Toolbox key; false when the key names no plugin (a build without plugins has none)
    private bool PluginDropped(SongDocument doc, string key, Point? at)
    {
        bool done = false;
        DropPlugin(doc, key, at, ref done);
        return done;
    }

    partial void DropPlugin(SongDocument doc, string key, Point? at, ref bool done);

    // the plugins installed on this computer, each as a Toolbox item of its own
    partial void AddInstalledPlugins(List<ToolboxItem> items);

    // pictures of the windows of plugin blocks (the picture mode); a build without plugins has none
    partial void ShotPluginWindows(string path);

    private void DropOnSong(SongDocument doc, string key, Point at)
    {
        if (PluginDropped(doc, key, at)) return;

        if (TemplatesPanel.Dropped(doc, key, this)) return;   // a project template card (agent OS): its insert form
        if (components.TryGetValue(key, out ComponentEntry? component)) doc.AddComponent(component, at);
        else doc.AddBlock(key, null, at);
    }

    private IReadOnlyList<ToolboxItem> toolboxItems = [];

    // the Toolbox as a menu: a block comes where the menu was opened
    private MenuItem AddBlockMenu(SongDocument doc, Point at)
    {
        MenuItem add = new() { Header = "Add block" };
        foreach (IGrouping<string, ToolboxItem> group in toolboxItems.GroupBy(i => i.Category).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            MenuItem part = new() { Header = group.Key };
            foreach (ToolboxItem item in group.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                MenuItem one = new() { Header = item.Title, ToolTip = item.Description.Length > 0 ? item.Description : null };
                one.Click += (_, _) => DropOnSong(doc, item.Type, at);
                part.Items.Add(one);
            }

            add.Items.Add(part);
        }

        add.IsEnabled = add.Items.Count > 0;
        return add;
    }

    // the components the Toolbox offers for the active song, by the key its items carry
    private Dictionary<string, ComponentEntry> components = new(StringComparer.Ordinal);
    private string componentsKey = string.Empty;
    private int componentsGeneration;

    /// <summary>Fills the toolbox with the block types of the catalogue and the components of the active song, grouped by category.</summary>
    private void FillToolbox()
    {
        if (session is null) return;
        List<ToolboxItem> items = [.. session.Spec.Templates.Values
            .Where(t => !t.Component && !StudioPlugins.HiddenFromToolbox(t.Id))
            .OrderBy(t => t.Id, StringComparer.Ordinal)
            .Select(t => new ToolboxItem(t.Id, string.IsNullOrWhiteSpace(t.Title) ? t.Id : t.Title, CategoryOf(t), t.Description ?? string.Empty))];
        foreach ((string key, ComponentEntry c) in components.OrderBy(p => p.Value.Source, StringComparer.Ordinal).ThenBy(p => p.Value.Name, StringComparer.Ordinal))
        {
            string where = c.ImportPath is { } file && !c.BuiltIn ? $" (adds import \"{file}\")" : string.Empty;
            items.Add(new ToolboxItem(key, c.Title, "Components: " + c.Source, (c.Description + where).Trim()));
        }

        AddInstalledPlugins(items);
        toolboxItems = items;
        Toolbox.Show(items);
    }

    /// <summary>Reads the components the active song can add (off the UI thread) and shows them in the Toolbox when the list changed.</summary>
    private async void RefreshComponents(SongDocument doc)
    {
        if (session is null) return;
        int mine = ++componentsGeneration;
        StudioSession current = session;
        string text = doc.Text;
        IReadOnlyList<ComponentEntry> found;
        try { found = await Task.Run(() => current.ComponentCatalog(text)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return; }
        if (mine != componentsGeneration || current != session || !ReferenceEquals(doc, ActiveSong)) return;
        string key = string.Join("|", found.Select(c => c.Source + ":" + c.Name + "@" + c.Version + ":" + c.ImportPath));
        if (key == componentsKey) return;
        componentsKey = key;
        components = found.ToDictionary(c => "component:" + c.Source + ":" + c.Name + (c.Version is null ? string.Empty : "@" + c.Version), StringComparer.Ordinal);
        FillToolbox();
    }

    /// <summary>The toolbox category of a block type, read from its ports (mixing types by their id).</summary>
    private static string CategoryOf(TemplateSpec t)
    {
        if (MixingTypes.Contains(t.Id)) return "Mixing";
        bool audioIn = t.Inputs.Any(p => IsType(p, "audio"));
        bool audioOut = t.Outputs.Any(p => IsType(p, "audio"));
        if (audioOut && !audioIn) return "Instruments and sources";
        if (audioIn && audioOut) return "Effects";
        if (t.Outputs.Any(p => IsType(p, "midi") || IsType(p, "notes"))) return "MIDI and notes";
        return "Other";

        static bool IsType(PortSpec port, string type) => string.Equals(port.Type, type, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Asks for the name of a new song in a folder of the project, makes the file with a starter text and opens it.</summary>
    private Task NewSongAsync(string folder) => StudioBehaviour.Is("song.new", "at-once") ? NewSongAtOnceAsync(folder) : NewSongByFormAsync(folder);

    private async Task NewSongByFormAsync(string folder)
    {
        if (session is null) return;
        // the workflow says which template stands first; the one the person picked last goes before it
        string first = StudioBehaviour.Of("song.template"), last = settings.Documents.NewSongTemplate;
        string opens = last == Ample.Storage.Projects.SongTemplates.DefaultId ? first : last;
        if (NewSongDialog.Ask(this, SongNameError, session.Spec, opens, first == Ample.Storage.Projects.SongTemplates.DefaultId ? null : first) is not { } choice) return;
        string name = choice.Name;
        if (choice.TemplateId != settings.Documents.NewSongTemplate)
        {
            settings.Documents.NewSongTemplate = choice.TemplateId;   // the next new song starts from the same
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        }

        string? place = folder;
        try
        {
            place = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            place = null;
        }

        string? path = place is null ? null : session.InProject(Path.Combine(place, name + ".amplet"));
        if (path is null || !string.Equals(Path.GetDirectoryName(path), place, StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = "A new song goes into a folder of the project.";
            return;
        }

        if (File.Exists(path))
        {
            Status.Text = Path.GetFileName(path) + " exists already: it is opened.";
            await OpenFileAsync(path);
            return;
        }

        try
        {
            Directory.CreateDirectory(place!);
            string starter = Ample.Storage.Projects.SongTemplates.Text(choice.TemplateId, choice.Title, choice.Tempo, 1);
            if (File.Exists(path)) throw new IOException($"{Path.GetFileName(path)} exists already.");
            await session!.SaveFileAsync(path, starter);   // a new song goes through the black box journal like every save
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say("Could not make " + Path.GetFileName(path) + ": " + ex.Message, ToastKind.Error);
            return;
        }

        Say("Made " + Path.GetFileName(path) + ".");
        if (await OpenFileAsync(path) is SongDocument song) ShowNewSong(song, choice.TemplateId);   // only a new song takes the view from the settings
    }

    /// <summary>The song name without ".amplet", trimmed.</summary>
    private static string CleanSongName(string text)
    {
        string name = text.Trim();
        if (name.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) name = name[..^".amplet".Length].TrimEnd();
        return name;
    }

    /// <summary>Why a song name cannot be a file name, or null when it can.</summary>
    private static string? SongNameError(string text)
    {
        string name = CleanSongName(text);
        if (name.Length == 0) return "Type a name.";
        if (name.Length > 100) return "The name is too long (100 characters at most).";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "A name cannot contain \\ / : * ? \" < > | or control characters.";
        if (name.EndsWith('.') || name.StartsWith('.')) return "A name cannot begin or end with a dot.";
        string stem = name.Split('.')[0].Trim();
        if (ReservedNames.Contains(stem, StringComparer.OrdinalIgnoreCase)) return "Windows reserves that name.";
        return null;
    }

    private bool transportLoaded;   // a playback of the song is loaded (playing or paused); the Fuse playback counts too (TransportLoaded)
    private bool transportPaused;
    private (TransportAct Act, PlayMode Mode, bool Rec, bool Starting, double Tempo, bool Look)? transportShown;

    internal bool TransportLoaded => transportLoaded || FuseChainHost.Shared is { Playing: true };

    private readonly LoadedSound loaded = new();   // the text of the built song in the player

    /// <summary>A built sound went into the player.</summary>
    /// <param name="song">The song.</param>
    /// <param name="text">The text it was made from.</param>
    /// <param name="revision">The revision of that text.</param>
    internal void SoundLoaded(SongDocument song, string text, long revision)
    {
        playingSong = song;
        builtText = text;
        loaded.Made(text);
        builtRevision = revision;
        transportLoaded = true;
    }

    // the text is looked at only for a pause: while a song plays, the button pauses it
    private TransportAct ActNow() => TransportRules.Act(TransportLoaded, transportPaused, !transportPaused || SoundIsNow());

    private bool SoundIsNow() => FuseChainHost.Shared is { Playing: true } fuse
        ? fuse.PlaysTheSongAsItIs
        : playingSong is { } song && loaded.IsNow(song.Revision, () => song.Text);

    /// <summary>Notes whether the playback plays (true) or is paused, and shows it on the Play/Pause button.</summary>
    internal void ShowPauseLabel(bool pause)
    {
        transportPaused = !pause;
        RefreshTransport();
    }

    /// <summary>Makes the Play/Pause button and Rec show the state of the transport (cheap: only a change touches the controls).</summary>
    private void RefreshTransport()
    {
        liveTransport?.Refresh();   // the buttons and lights of a MIDI device
        TransportAct act = PatternLoops ? TransportAct.Pause : ActNow();   // a pattern that goes round: the button stops it
        bool rec = !LookOnly;
        bool starting = act == TransportAct.Play && (builds.ManualBusy || waiting == Wait.Start || FuseChainHost.Shared is { SegmentOpening: true });
        PlayButton.IsChecked = act == TransportAct.Pause || starting;   // lit while a build or a playback runs (a click flips it; this puts it right)
        ShowLcdState(act == TransportAct.Pause, starting);
        if (transportShown == (act, playModeNow, rec, starting, tempo, LookOnly)) return;
        transportShown = (act, playModeNow, rec, starting, tempo, LookOnly);
        bool playing = act == TransportAct.Pause;
        ModeFx.Set(FuseModeButton, ModeFx.StateOf(playModeNow == PlayMode.Fuse, lit: true, starting, playing), tempo);
        ModeFx.Set(PulseModeButton, ModeFx.StateOf(playModeNow == PlayMode.Pulse, lit: true, starting, playing), tempo);
        // Build: the fill of the build (PullBuildLog moves it), then the band until the sound starts, then the plain chosen segment
        if (playModeNow != PlayMode.Build || !starting) BuildFx.Show(BuildModeButton, double.NaN);
        else if (!builds.ManualBusy) BuildFx.Show(BuildModeButton, null);
        else if (BuildFx.Shown(BuildModeButton) is { } shown && double.IsNaN(shown)) BuildFx.Show(BuildModeButton, 0);
        PlayIcon.Data = (System.Windows.Media.Geometry)FindResource(TransportRules.Icon(act));
        PlayLabel.Text = TransportRules.Label(act, playModeNow);
        Hints.Mode = playModeNow;
        Hints.RestText = StudioMaterials.On && !starting && !LookOnly ? string.Empty   // the button, the key of the mode and the time say it there
            : LookOnly && act == TransportAct.Play ? TransportRules.LookRest
            : TransportRules.Rest(act, playModeNow, starting, KeyMap.PlayKeyOf(settings.Shortcuts.Keys));   // the second line of the hint panel at rest
        PlayButton.ToolTip = TransportRules.Tip(act, playModeNow, KeyMap.PlayKeyOf(settings.Shortcuts.Keys), KeyMap.Now("play-pause"));
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, PlayLabel.Text);
        RecordButton.IsEnabled = rec;
        RecIcon.SetResourceReference(BarGlyph.FillProperty, rec ? "BarRecLive" : "BarRecIdle");   // the dot lights when Rec can record
        RecordButton.ToolTip = TransportRules.RecordTip(rec);
        SyncFloatingHeaders();
        Hint.SetText(RecordHintHost, TransportRules.RecordHint(rec));   // the wrapper has the hint: the hint panel shows it also while Rec is disabled
    }

    // the UI thread time per second of wall time over a span: the sum of every dispatcher operation (layout, render pass, animation clock, the level feed),
    // measured by the dispatcher hooks; in the running states a made-up drum loop feeds the level at every frame, as the meter does while a song plays
    private string MeasureFxCost(double seconds)
    {
        long feedTicks = 0, feeds = 0;
        double Busy(Action set, ToggleButton? fed)
        {
            set();
            long busy = 0, started = 0, last = System.Diagnostics.Stopwatch.GetTimestamp();
            double t = 0;
            void Start(object? s, DispatcherHookEventArgs e) => started = System.Diagnostics.Stopwatch.GetTimestamp();
            void End(object? s, DispatcherHookEventArgs e) => busy += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            void Frame(object? s, EventArgs e)
            {
                if (fed is null) return;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                double dt = (now - last) / (double)System.Diagnostics.Stopwatch.Frequency;
                last = now;
                t += dt;
                double beat = t % 0.5, level = Math.Min(1, (0.95 * Math.Exp(-beat * 11)) + (0.18 * Math.Exp(-(t % 0.125) * 28)));
                long before = System.Diagnostics.Stopwatch.GetTimestamp();
                if (ModeFx.WantsLevel(fed)) ModeFx.Level(fed, level, dt);
                feedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - before;
                feeds++;
            }

            Dispatcher.Hooks.OperationStarted += Start;
            Dispatcher.Hooks.OperationCompleted += End;
            CompositionTarget.Rendering += Frame;
            System.Diagnostics.Stopwatch wall = System.Diagnostics.Stopwatch.StartNew();
            DispatcherFrame frame = new();
            DispatcherTimer stop = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(seconds) };
            stop.Tick += (_, _) =>
            {
                stop.Stop();
                frame.Continue = false;
            };
            stop.Start();
            Dispatcher.PushFrame(frame);
            CompositionTarget.Rendering -= Frame;
            Dispatcher.Hooks.OperationStarted -= Start;
            Dispatcher.Hooks.OperationCompleted -= End;
            return busy * 1000.0 / System.Diagnostics.Stopwatch.Frequency / wall.Elapsed.TotalSeconds;
        }

        void All(ModeFxState fuse, ModeFxState pulse, double? build)
        {
            ModeFx.Set(FuseModeButton, fuse, 120);
            ModeFx.Set(PulseModeButton, pulse, 120);
            BuildFx.Show(BuildModeButton, build);
        }

        bool? was = ModeFx.ReducedMotionOverride;
        ModeFx.ReducedMotionOverride = false;
        double empty = Busy(() => All(ModeFxState.Off, ModeFxState.Off, double.NaN), FuseModeButton); // the frame hook alone, nothing lit
        double off = Busy(() => All(ModeFxState.Off, ModeFxState.Off, double.NaN), null);
        double armed = Busy(() => All(ModeFxState.Armed, ModeFxState.Off, double.NaN), null);
        double starting = Busy(() => All(ModeFxState.Starting, ModeFxState.Off, double.NaN), null);
        feedTicks = feeds = 0;
        double fuse = Busy(() => All(ModeFxState.Running, ModeFxState.Off, double.NaN), FuseModeButton);
        double fuseFeed = feeds == 0 ? 0 : feedTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / feeds;
        feedTicks = feeds = 0;
        double pulse = Busy(() => All(ModeFxState.Off, ModeFxState.Running, double.NaN), PulseModeButton);
        double pulseFeed = feeds == 0 ? 0 : feedTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / feeds;
        double band = Busy(() => All(ModeFxState.Off, ModeFxState.Off, null), null);
        All(ModeFxState.Off, ModeFxState.Off, double.NaN);
        ModeFx.ReducedMotionOverride = was;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"UI thread busy, ms per second of wall time, {seconds:0} s each: nothing lit {off:0.00} (with the frame hook {empty:0.00}), Fuse armed {armed:0.00}, "
            + $"Fuse starting {starting:0.00}, Fuse playing {fuse:0.00} (feed {fuseFeed:0.0} us a frame), Pulse playing {pulse:0.00} (feed {pulseFeed:0.0} us a frame), "
            + $"Build band {band:0.00}\n");
    }

    private long fxLevelAt;

    // a mode look that follows the sound gets the peak of the meter at each UI frame (nothing else is computed for it)
    private void FxLevelTick()
    {
        bool fuse = ModeFx.WantsLevel(FuseModeButton), pulse = ModeFx.WantsLevel(PulseModeButton);
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double seconds = fxLevelAt == 0 ? 0 : Math.Min(0.1, (now - fxLevelAt) / (double)System.Diagnostics.Stopwatch.Frequency);
        fxLevelAt = fuse || pulse ? now : 0;
        if (!fuse && !pulse) return;
        double level = audio.Playing ? audio.CurrentPeak : StudioAudioOutput.Shared.Peak;
        if (fuse) ModeFx.Level(FuseModeButton, level, seconds);
        if (pulse) ModeFx.Level(PulseModeButton, level, seconds);
    }

    // a manual build starts or ends: Play is greyed while it runs, and the mode light shows it starting
    private void ShowBuildBusy()
    {
        PlayButton.IsEnabled = !builds.ManualBusy;
        RefreshTransport();
    }

    // the one Play/Pause button: Play when nothing is loaded, else pause or play on (Space does the same with a built song)
    private async void PlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (PatternLoops)
        {
            blockBuild?.Cancel();   // it may still be made
            pendingBlock = null;
            EndStepLoop();
            StopAudio();   // Space, Play and Stop end a pattern that goes round
            Status.Text = "Stopped the pattern.";
            return;
        }

        if (ActNow() != TransportAct.Play)
        {
            PauseClick(sender, e);
            return;
        }

        StudioAudioOutput.Shared.Load.Reset(StudioAudioOutput.Shared.LatencyMs);   // the load meter counts the dropouts of this playback
        await BuildAndPlayAsync();
    }

    // Show labels (Appearance): Play, Stop, Rec and the view buttons get their names; the toggles stay icons (their names are in the tips and the » menu)
    private void ShowLabels(bool on)
    {
        BarRow.SetShown(PlayLabel, on);
        BarRow.SetShown(StopLabel, on);
        BarRow.SetShown(RecLabel, on);
        foreach (TextBlock name in ViewLabels()) BarRow.SetShown(name, on);
    }

    // the names on the view buttons (the second text of each button of the views zone)
    private IEnumerable<TextBlock> ViewLabels() =>
        ((Panel)((Border)ViewsZone.Child).Child).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>()
            .Select(b => ((Panel)b.Content).Children.OfType<TextBlock>().Last());

    // the » button: a menu with the buttons of the zones that do not fit, in the order they folded (the same commands, one click away)
    private void OverflowClick(object sender, RoutedEventArgs e)
    {
        OverflowMenu(BarRow, OverflowButton).IsOpen = true;
    }

    /// <summary>The » menu of a bar: the buttons of its folded zones.</summary>
    internal static ContextMenu OverflowMenu(BarFold bar, UIElement button)
    {
        ContextMenu menu = new() { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (UIElement zone in bar.Folded)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (MenuItem item in BarOverflow.Items(zone)) menu.Items.Add(item);
        }

        return menu;
    }

    // Loop and Live: a click is kept in the settings (a loop region that turns Loop on is not a click and is not kept)
    private void PlaybackToggleClick(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, LoopToggle)) settings.Playback.LoopSong = loopSetting = LoopToggle.IsChecked == true;
        else if (ReferenceEquals(sender, LiveToggle)) settings.Playback.LiveRebuild = LiveToggle.IsChecked == true;
        else return;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    // the same as its key: a Debug build that waits goes on
    private void BuildAndPlayClick(object sender, RoutedEventArgs e) => Run("build-play");

    // the mode switch: one of Build, Fuse, Pulse (Pulse turns Fuse on with it); the rules are in PlayModes, this only applies them
    private void ModeClick(object sender, RoutedEventArgs e) =>
        ChoosePlayMode(PlayModes.OfTag((sender as FrameworkElement)?.Tag as string));

    private async void BuildAndPlay(object sender, ExecutedRoutedEventArgs e) => await BuildAndPlayAsync();

    /// <summary>Builds and plays the active song, or the song that was active last when a text file is active.</summary>
    private Task BuildAndPlayAsync()
    {
        if (LookOnly) return PlayLookAsync(LookHears);
        CurveTurns.Release();
        modeSettled = true;
        ForgetHearAsked();   // Play counts, not a press of Hear that still waits
        EndHearing(stop: hearing is { Started: true } mine && HearOwnsPlayback(mine));
        if (PlayPattern()) return Task.CompletedTask;   // PAT: the pattern of the chosen block, in a loop
        // Pulse: the song plays at once, live where it can, the missing takes come in on a bar line when they are built in the background
        PlayMode mode = playModeNow;
        if (mode == PlayMode.Pulse && (ActiveSong ?? lastSong) is { } pulseSong)
        {
            if (FuseChainHost.Shared?.PlayPulse(pulseSong) == true)
            {
                FuseChainHost.Shared.StartAt(StartSecondsOf(pulseSong));
                return Task.CompletedTask;
            }

            Say("Pulse play needs a master block; the song is built instead.");
        }

        // W63: with Fuse on, the song plays through its master's live chain while only the changed sources build; off, the whole song builds first
        if (mode == PlayMode.Fuse && (ActiveSong ?? lastSong) is { } song)
        {
            if (FuseChainHost.Shared?.PlaySong(song) == true)
            {
                FuseChainHost.Shared.StartAt(StartSecondsOf(song));
                return Task.CompletedTask;
            }

            Say("Fuse play needs a master block; the song is built instead.");
        }

        SongStarted();
        return BuildAsync(ActiveSong ?? lastSong, BuildKind.Manual);
    }

    // Hooks for parts of the window that are not in every build (each is filled in by a partial file; without it the call is left out).
    partial void AddExtraMenuItems();

    partial void AddPluginMenuItem();

    partial void AddImportMenuItem(MenuItem after);

    partial void TakeProject(IReadOnlyList<string> files, ref bool taken);

    partial void ExtraShots(string shotPath);

    partial void SongStarted();

    /// <summary>Writes the status line and shows the same sentence as a short notice (O1).</summary>
    private void Say(string text, ToastKind kind = ToastKind.Info)
    {
        Status.Text = text;
        ToastHost.Show(text, kind);
    }

    private SongDocument? songLogSong;

    private async void SoundCheckClick(object sender, RoutedEventArgs e)
    {
        if (RefusedInLook("Check the sound")) return;
        if (session is not { } current || ActiveSong is not { } song) { Status.Text = "Open a song to check its sound."; return; }
        SoundCheckWindow window = new(Path.GetFileName(song.Path), name => song.SelectBlock(name), (block, fix) => ApplySoundFix(song, block, fix)) { Owner = this };
        window.Show();
        string path = song.Path, text = song.Text;
        try
        {
            SoundCheckResult result = await Task.Run(() => current.SoundCheckAsync(path, text));
            if (window.IsVisible) window.ShowResult(result);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException)
        {
            if (window.IsVisible) window.ShowResult(new SoundCheckResult(false, "The sound check could not run: " + ex.Message, [], null, 0));
        }
    }

    private async Task BuildAsync(SongDocument? song, BuildKind kind, bool play = true)
    {
        if (session is null) return;
        if (LookOnly)
        {
            if (kind == BuildKind.Manual) RefusedInLook("Build");
            return;   // Live builds again after the next change; nothing changes while an older state is shown
        }

        if (song is null) { Status.Text = "Open a song to build it."; return; }
        SaveSequenceTabs();
        song.FlushRedux();   // a build ends the typing group: what was typed is in Redux before the take that was made from it
        BuildTicket? ticket = builds.Start(kind, song);
        if (ticket is null)
        {
            if (kind == BuildKind.Manual && builds.DebugBusy) Status.Text = "A Debug build is running; stop it first" + KeyMap.Hint("debug-stop") + ".";
            return;
        }

        if (kind == BuildKind.Manual) song.RecordBuild();   // a build the person asked for is a moment (an automatic check build is not)
        StudioSession current = session;
        string text = song.Text;
        string path = song.Path;
        long revision = song.Revision;
        TimeSpan from = kind == BuildKind.Manual && !TransportLoaded ? TimeSpan.FromSeconds(StartSecondsOf(song))
            : ReferenceEquals(song, playingSong) ? TransportRules.From(audio.Position, audio.Length) : TimeSpan.Zero;
        if (kind == BuildKind.Manual && play) StopAudio(keepPosition: true);   // Build alone leaves what plays alone
        ShowBuildBusy();
        Status.Text = "Building " + Path.GetFileName(path) + "…";
        BuildRun run = BeginBuildLog(song, Path.GetFileName(path), kind == BuildKind.Live ? "Live build" : play ? "Build and play" : "Build");
        Stream? candidate = null;
        bool made = false;   // the build ended well: what fails after it is the playing
        try
        {
            BlockBuildRun states = song.BuildStarted(text);   // the cards show what the engine does, batched (not per report)
            BuildOutcome outcome;
            try
            {
                outcome = await Task.Run(() => current.BuildAsync(path, text, ticket.Token, states, run), ticket.Token);
            }
            finally
            {
                song.BuildEnded(states);
            }

            // fire-and-forget-ok: KeepTakesUnderLimitAsync catches and shows its own failure in the status line
            _ = KeepTakesUnderLimitAsync(current);

            candidate = outcome.Audio;
            made = candidate is not null;
            if (!builds.Owns(ticket) || current != session || !OpenDocuments().Contains(song)) return;
            if (current.InProject(path) is not null) song.MarkSaved(text);
            if (outcome.ClockAt is { } clock) song.LastBuildClock = clock;   // what "bake clock values" writes
            if (outcome.Observations is { } observed)
            {
                songLogSong = song;   // the log is the log of the last build of this song
                SongLogView.Show(observed);
            }

            if (song.Revision != revision)
            {
                if (kind == BuildKind.Manual) Status.Text = "The song changed while building; build it again.";
                return;
            }

            Say(outcome.Message);
            if (candidate is null)
            {
                await SayMissingPacksAsync(current, text);
                return;
            }

            if (!play)
            {
                // Build (Ctrl+Shift+B): the takes are made and checked, nothing starts to play; F5 then plays from the takes that are ready
                if (ReferenceEquals(song, playingSong)) loaded.Outdate();   // what is in the player is the build before: Play takes the new one
                RefreshTransport();
                Say(outcome.Message + " Built " + Path.GetFileName(path) + (KeyMap.PlayKeyOf(settings.Shortcuts.Keys).Keys is { } playKeys ? "; " + playKeys + " plays it." : "."));
                if (outcome.Lanes is { Count: > 0 } builtLanes) _ = LoadLaneLevelsAsync(song, current, builtLanes);
                if (outcome.Waves is { Count: > 0 } builtWaves) _ = LoadWavesAsync(song, current, builtWaves, text);
                // fire-and-forget-ok: SayMissingPacksAsync catches what reading the song and the pack folders can throw
                if (kind == BuildKind.Manual) _ = SayMissingPacksAsync(current, text, heard: true);
                return;
            }

            if (kind == BuildKind.Live)
            {
                if (!ReferenceEquals(song, playingSong) || !audio.Playing) return;
                from = audio.Position;
            }

            AmpleDocument doc = current.Parse(text);
            double barSeconds = 60.0 / (doc.Project?.Tempo ?? 120) * (doc.Project?.BeatsPerBar ?? 4);
            // a live rebuild of the song that plays comes in at the next bar line with a short crossfade, at the same place (Z3); anything else starts it
            bool swaps = kind == BuildKind.Live && ReferenceEquals(song, playingSong) && audio.Playing;
            string builtAt = audio.Position.TotalSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            SwapTrace.Say($"{kind} build ready: {(swaps ? "swap" : "play")} at {builtAt} s, {candidate.Length} bytes");
            if (swaps) audio.SwapTo(candidate, TakePlayer.SwapPoint.Bar, barSeconds,
                nextBar: SongPlaces.Changes(doc.Project) ? seconds => SongTime.NextBar(doc.Project, seconds) : null);
            else audio.Play(candidate, from);
            Stream sound = candidate;
            candidate = null;
            SoundGoesIn(song, sound, text, revision, doc.Project);
            if (swaps && audio.SwapsAt is { } comesIn) Status.Text = $"Your change comes in at bar {Math.Floor(SongPlaces.BarsAt(doc.Project, comesIn.TotalSeconds) + 1e-6):0}.";
            else Say(outcome.Message + " Playing " + Path.GetFileName(path) + (KeyMap.Now("stop") is { } stops ? " (" + stops + " stops)." : "."));
            if (outcome.Lanes is { Count: > 0 } lanes) _ = LoadLaneLevelsAsync(song, current, lanes);
            if (outcome.Waves is { Count: > 0 } waveSources) _ = LoadWavesAsync(song, current, waveSources, text);
            // fire-and-forget-ok: SayMissingPacksAsync catches what reading the song and the pack folders can throw
            if (kind == BuildKind.Manual) _ = SayMissingPacksAsync(current, text, heard: true);
        }
        catch (OperationCanceledException)
        {
            run.Fail("Build stopped.", stopped: true);
            if (builds.Owns(ticket) && current == session) Say("Build stopped.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or NAudio.MmException or System.Runtime.InteropServices.COMException)
        {
            string failed = FailedWords(made && play, ex.Message);
            run.Fail(failed);
            if (builds.Owns(ticket) && current == session) Say(failed, ToastKind.Error);
        }
        finally
        {
            try { candidate?.Dispose(); }
            finally
            {
                builds.Finish(ticket);
                if (!windowClosed) ShowBuildBusy();
            }
        }
    }

    /// <summary>What is said when a build or what comes after it throws.</summary>
    /// <param name="playing">Whether the build had ended well and the sound was going to the device.</param>
    /// <param name="why">The message of what was thrown.</param>
    /// <returns>The line.</returns>
    internal static string FailedWords(bool playing, string why) => (playing ? "Playback failed: " : "Build failed: ") + why;

    // a built song went to the player: the transport, the time and the play bar follow it
    private void SoundGoesIn(SongDocument song, Stream sound, string text, long revision, ProjectInfo? project)
    {
        Stream? previous = built;
        built = sound;
        audio.ReleaseWhenDone(previous);   // the old take may still fade out: it is closed when nothing reads it
        if (!ReferenceEquals(song, playingSong))
        {
            playingSong?.SetPlayBar(null);
            freeRegion = null;   // a free region belongs to the song it was chosen on
        }

        SoundLoaded(song, text, revision);
        soundingProject = project;
        tempo = project?.Tempo ?? 120;
        beatsPerBar = project?.BeatsPerBar ?? 4;
        if (audio.Position >= audio.Length) audio.Position = TimeSpan.Zero;
        Position.Maximum = Math.Max(0.1, audio.Length.TotalSeconds);
        Position.IsEnabled = true;
        ShowPauseLabel(true);
        playTimer.Start();
    }

    /// <summary>
    /// Ctrl+Z and Ctrl+Y (also Ctrl+Shift+Z) undo and redo in the active document everywhere but in a text field, which keeps its own;
    /// Space plays or pauses outside text fields and the code editor.
    /// </summary>
    private void GlobalKeys(object sender, KeyEventArgs e)
    {
        // Escape ends MIDI Learn, and during a mixer drag it takes the drag back, before the global stop
        if (e.Key == Key.Escape && KnobLearn.Cancel()) e.Handled = true;
        else if (DragEscape.Route(e.Key, Mouse.Captured, () => Shortcut(e), Keyboard.FocusedElement)) e.Handled = true;
    }

    /// <summary>Runs the shortcut of a key pressed in a window of a song (the piano roll window): Ctrl+Z, Ctrl+Y and the others work there as in this window.</summary>
    /// <param name="e">The key.</param>
    /// <returns>True when a shortcut ran.</returns>
    internal bool ShortcutFrom(KeyEventArgs e) => Shortcut(e);

    private bool Shortcut(KeyEventArgs e)
    {
        if (ComparisonKey(e.Key)) return true;   // F7 in a comparison goes to a change, also when the keys give it to a view
        if (KeyMap.FromPress(e.Key, e.SystemKey, Keyboard.Modifiers) is not { } chord) return false;
        if (KeyMap.CommandFor(settings.Shortcuts.Keys, chord) is not { } command) return false;
        if (Keyboard.FocusedElement is TextBoxBase && !command.InText) return false;   // a text field keeps its own undo, typing and arrows
        if (Keyboard.FocusedElement is ICSharpCode.AvalonEdit.Editing.TextArea && !command.InEditor) return false;
        if (command.EditorOnly && Keyboard.FocusedElement is not ICSharpCode.AvalonEdit.Editing.TextArea) return false;   // F2, F12 and the others belong to the editor
        if (command.BoardOnly && Keyboard.FocusedElement is not BlockGraphView) return false;   // Ctrl+C on the board copies blocks, elsewhere text
        if (keyboardPanel is { IsKeyboardFocusWithin: true } && OwnsKey(e.Key, Keyboard.Modifiers)) return false;   // the letters play notes there (L is a D)
        if (SongLearn.Owns(Keyboard.FocusedElement, e.Key, Keyboard.Modifiers)) return false;   // L on a control learns it
        if (Keyboard.FocusedElement is BlockGraphView && BoardKeys.Owns(e.Key, Keyboard.Modifiers)) return false;   // K on the board goes through the links (L stays the play mode)
        if (Keyboard.FocusedElement is MixerView strips && strips.Owns(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) return false;   // it moves a strip
        if (Keyboard.FocusedElement is Tracker.TrackerGrid grid && grid.Owns(e)) return false;   // notes, digits and the keys of the pattern are its own
        return Run(command.Id);
    }

    // one block played on its own (the play button of its card): its own player, its own take, and a play position in its card
    private readonly TakePlayer soloAudio = new("block");
    private readonly Dictionary<string, WaveSource> blockSounds = new(StringComparer.Ordinal);   // by song, text and block: a block built before plays at once
    private CancellationTokenSource? blockBuild;
    private (SongDocument Doc, string Block)? pendingBlock;
    private string soloText = string.Empty;   // the text the sound of the block that plays on its own was made from   // the block that is being built to play
    private readonly UiFrameLoop soloFrames = new();   // the play line of a block or a pattern on its own, on every frame of the screen as that of the song
    private readonly PlayheadInterpolator soloHead = new();
    private readonly DispatcherTimer soloTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private Stream? soloStream;
    private (SongDocument Doc, string Block)? solo;
    private long soloVersion;

    /// <summary>
    /// Plays one block on its own, from a part of it (0 to 1; null: from the start, or stop when it plays already). The sound is the take of the block from the last build of
    /// the song; a block that has none yet says to build first. The song stops while a block plays on its own.
    /// </summary>
    private async Task PlayBlockAsync(SongDocument doc, string block, double? part, string? previewText = null)
    {
        if (RefusedInLook("Play a block")) return;
        ForgetHearAsked();
        if (session is { } templates)
        {
            string asked = block;
            if (BlockHeard.Of(doc.Parsed, doc.Parsed?.Spec ?? templates.Spec, asked) is not { } heard)
            {
                Status.Text = asked + " only gives notes, and no instrument plays them.";
                return;
            }

            block = heard;
        }

        if (part is null && pendingBlock is { } waiting && ReferenceEquals(waiting.Doc, doc) && waiting.Block == block)
        {
            blockBuild?.Cancel();   // the stop button while the block is being built: no build, no sound
            pendingBlock = null;
            doc.ShowSoloPlay(null, 0);
            Status.Text = "Stopped building " + block + ".";
            return;
        }

        if (part is null && solo is { } now && ReferenceEquals(now.Doc, doc) && now.Block == block && (previewText is null || previewText == soloText))
        {
            StopSolo();
            Status.Text = "Stopped " + block + ".";
            return;
        }

        if (solo is { } same && ReferenceEquals(same.Doc, doc) && same.Block == block && part is { } seek && soloAudio.Loaded && soloText == (previewText ?? doc.Text))
        {
            soloAudio.Position = TimeSpan.FromSeconds(soloAudio.Length.TotalSeconds * seek);   // a click or drag in the waveform of the block that plays
            doc.ShowSoloPlay(block, seek);
            return;
        }

        if (session is not { } current) return;
        string written = doc.Text, text = previewText ?? written;   // a preview is another text than that of the song
        // the sound of the block for this text: from the last build of the song when nothing changed since, from a block built before, or built now (the block and what feeds it)
        WaveSource? source = ReferenceEquals(doc, playingSong) && text == wavesText ? playingWaves?.FirstOrDefault(w => w.Block == block) : null;
        string key = doc.Path + "\n" + ReduxPatch.Hash(text) + "\n" + block;
        if (source is null && blockSounds.TryGetValue(key, out WaveSource? known)) source = known;
        if (source is null)
        {
            blockBuild?.Cancel();   // a newer block wins: the build of the one before stops
            CancellationTokenSource cancel = new();
            blockBuild = cancel;
            if (pendingBlock is { } before && !ReferenceEquals(before.Doc, doc)) before.Doc.ShowSoloPlay(null, 0);
            pendingBlock = (doc, block);
            doc.ShowSoloPlay(block, 0);   // the button shows stop at once; the build runs
            Status.Text = $"Building {block} (and what feeds it) to play it…";
            BuildRun run = BeginBuildLog(doc, block, "Play block");
            (WaveSource? Sound, string Message) built;
            try
            {
                built = await Task.Run(() => current.BuildBlockAsync(doc.Path, text, block, cancel.Token, run));
            }
            catch (OperationCanceledException)
            {
                run.Fail("Build stopped: another block was asked for.", stopped: true);
                return;   // another block was asked for
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                run.Fail("Not built: " + ex.Message);
                built = (null, "Not built: " + ex.Message);
            }
            finally
            {
                if (ReferenceEquals(blockBuild, cancel))
                {
                    blockBuild = null;
                    pendingBlock = null;
                }

                cancel.Dispose();
            }

            if (cancel.IsCancellationRequested) return;   // it was ready at the moment something else was asked for
            if (built.Sound is null)
            {
                doc.ShowSoloPlay(null, 0);
                Status.Text = built.Message;
                return;
            }

            if (blockSounds.Count > 64) blockSounds.Clear();
            blockSounds[key] = built.Sound;
            source = built.Sound;
            if (doc.Text != written || !ReferenceEquals(session, current)) return;   // the song changed while the block was built: a new press builds it again
        }

        if (!ReferenceEquals(source, playingWaves?.FirstOrDefault(w => w.Block == block)))
        {
            WaveSource shown = source;
            _ = Task.Run(() => current.WavePeaksFor([shown], CancellationToken.None)).ContinueWith(
                read =>
                {
                    // the card and its clips show the waveform of a block built on its own (the reading is kept per take, so a second time is free)
                    if (read.IsCompletedSuccessfully && read.Result.TryGetValue(block, out WavePeaks? peaks)) doc.AddWaveform(block, peaks);
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        StopAudio(keepPosition: true);   // the song stops (and a block that played on its own); first, because stopping counts the requests on
        long mine = ++soloVersion;
        Stream stream;
        try
        {
            stream = await Task.Run(() => current.OpenBlockSound(source, CancellationToken.None));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status.Text = "The sound of " + block + " could not be read: " + ex.Message;
            return;
        }

        if (mine != soloVersion)
        {
            stream.Dispose();   // another block was asked for meanwhile
            return;
        }

        try
        {
            soloStream = stream;
            soloAudio.DeviceId = settings.Playback.OutputDeviceId;
            soloAudio.Play(stream, TimeSpan.Zero);
            if (part is { } from) soloAudio.Position = TimeSpan.FromSeconds(soloAudio.Length.TotalSeconds * from);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            StopSolo();
            Status.Text = "The sound of " + block + " could not be played: " + ex.Message;
            return;
        }

        solo = (doc, block);
        soloText = text;
        doc.ShowSoloPlay(block, part ?? 0);
        soloTimer.Start();
        soloHead.Reset();
        soloFrames.Start();
        Status.Text = "Playing " + block + " on its own (press its button again, or Esc, to stop).";
    }

    private void SoloTick()
    {
        if (solo is not { } now) { soloTimer.Stop(); return; }
        if (now.Doc.Parsed is { } model && !model.Blocks.Any(b => b.Name == now.Block))
        {
            StopSolo();   // the block was deleted (or renamed) while it played on its own: its sound stops with it
            Status.Text = now.Block + " is no longer in the song: it stopped playing.";
            return;
        }

        double length = soloAudio.Length.TotalSeconds;
        double part = length > 0 ? soloAudio.Position.TotalSeconds / length : 0;
        if (!soloAudio.Playing && part >= 0.999)
        {
            StopSolo();   // the block has played to its end
            return;
        }

        now.Doc.ShowSoloPlay(now.Block, part);
        if (now.Block == now.Doc.PlaylistMixBlock) now.Doc.ShowPreviewPosition(soloAudio.Position.TotalSeconds);   // the built preview of the Playlist
        // the lights follow a block on its own as they follow the song: only while the text is the one its sound was made from
        bool lit = settings.Appearance.PlayLights && soloAudio.Playing && now.Doc.Text == soloText;
        now.Doc.SetSoloLights(lit ? now.Block : null, length, soloAudio.Position.TotalSeconds);
    }

    private void SoloFrame()
    {
        if (solo is not { } now || !soloAudio.Playing) return;
        double at = soloHead.Now(soloAudio.Position.TotalSeconds, System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalSeconds);
        now.Doc.ShowSoloHeard(now.Block, soloAudio.Length.TotalSeconds, at, PatternAlone(now.Doc, now.Block));
    }

    private void StopSolo()
    {
        soloVersion++;
        soloTimer.Stop();
        soloFrames.Stop();
        soloAudio.Stop();
        soloStream?.Dispose();
        soloStream = null;
        if (solo is { } was)
        {
            was.Doc.ShowSoloPlay(null, 0);
            was.Doc.ShowPreviewPosition(null);
            was.Doc.SetSoloLights(null, 0, 0);
            was.Doc.ShowHeard(null);
        }

        solo = null;
    }

    /// <summary>Opens the project file a definition is in (an imported component) and selects the place; a path that leaves the project is refused.</summary>
    private async Task OpenFileAtAsync(CodeTarget target)
    {
        if (session is not { } current || target.File is null) return;
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, target.File);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
        {
            Status.Text = "The definition is in a file that cannot be opened: " + ex.Message;
            return;
        }

        if (await OpenFileAsync(full) is { } doc) doc.GoToLine(target.Line, target.Col);
    }

    /// <summary>Runs a command of the key map; false when it does nothing here (no song for a view), so the key goes on to the control.</summary>
    internal bool Run(string id)
    {
        if (LookOnly && !LookOnlyRules.Allows(id)) return RefusedInLook(KeyMap.Find(id)?.Title ?? id);
        if (RefusedBySourceControl(id)) return true;
        RoutedEventArgs none = new();
        switch (id)
        {
            case "build-play" or "build-play-alt":
                // F5 while a Debug build waits at a breakpoint goes on (MainWindow.Debug.cs)
                if (KeyMap.BuildPlayOrContinue(debugger is not null) == "debug-continue" && ContinueDebugging()) return true;
                _ = BuildAndPlayAsync();
                return true;
            case "play-live": _ = BuildAndPlayAsync(); return true;   // never the debugger: a waiting Debug build is not continued
            case "build" or "build-alt": BuildOnlyMenuClick(this, none); return true;
            case "export-audio": ExportSongClick(this, none); return true;
            case "play-mode": NextPlayModeClick(this, none); return true;
            case "plugins-on-keys": TogglePluginsOnKeys(); return true;
            case "ask-koda": AskKodaAboutFocus(); return true;
            case "view-properties": TogglePanel("properties", Panel("properties")?.IsVisible != true); return true;   // the panel itself, not a check mark of the menu
            case "view-explorer": ViewExplorerClick(this, none); return true;
            case "view-toolbox": ViewToolboxClick(this, none); return true;
            case "file-switcher-alt": ShowFileSwitcher(); return true;
            case "debug-stop" when debugger is null: StopClick(this, none); return true;   // Shift+F5 stops the playback when no Debug build runs
            case "play-pause": PlayPauseClick(this, none); return true;   // the toolbar button's path: Pulse and Fuse leave `built` null and still pause
            case "stop": StopClick(this, none); return true;
            case "new-song": NewSongClick(this, none); return true;
            case "open-project": OpenProjectClick(this, none); return true;
            case "save": ApplicationCommands.Save.Execute(null, this); return true;
            case "save-all": SaveAllCommand.Execute(null, this); return true;
            case "close": ApplicationCommands.Close.Execute(null, this); return true;
            case "pattern-song": TogglePatternSong(); return true;
            case "new-pattern": ActiveSong?.NewPatternNow(); return true;
            case "pattern-next" or "pattern-previous": ActiveSong?.StepPattern(id == "pattern-next" ? 1 : -1); return true;
            case "record": ArmRecord(); return true;
            case "metronome": ToggleMetronome(); return true;
            case "count-in": ToggleCountIn(); return true;
            case "typing-keyboard": ToggleTypingKeys(); return true;
            case "view-waveforms": SetBlockWaveforms(!settings.Appearance.BlockWaveforms); return true;
            case "view-rack":
                if (ActiveSong is not { } rackSong) return false;
                if (!rackSong.ToggleLane(LanePart.Rack)) rackSong.ShowRack();
                SyncViewButtons();
                return true;
            case "view-playlist" when ActiveSong?.ToggleLane(LanePart.Playlist) == true: SyncViewButtons(); return true;   // the lanes view: only this part comes or goes
            case "view-mixer" when ActiveSong?.ToggleLane(LanePart.Mixer) == true: SyncViewButtons(); return true;
            case "export-wav" or "export-mp3" or "save-new-version" or "new-song-template": RunSongCommand(id); return true;   // MainWindow.SongCommands.cs
            case "import-project": OpenMigration(null); return true;
            case "close-windows": CloseLooseWindows(); return true;
            case "undo": Undo(); return true;
            case "redo" or "redo-alt": Redo(); return true;
            case "find-replace": ReplaceClick(this, none); return true;
            case "settings": SettingsClick(this, none); return true;
            case "redux": ShowRedux(); return true;
            case "history": ShowRedux(onlyActiveFile: true); return true;
            case "source-control": ShowSourceControlPanel(); return true;
            case "source-control-on": TurnOnClick(this, none); return true;
            case "source-control-off": TurnOffClick(this, none); return true;
            case "branches": ShowBranches(); return true;
            case "history-graph": ShowHistoryGraph(); return true;
            case "compare": ShowCompare(); return true;
            case "checkpoint": CheckpointClick(this, none); return true;
            case "new-branch": NewBranchClick(this, none); return true;
            case "tag-here": TagHereClick(this, none); return true;
            case "merge": RunHistory(() => HistoryActs.MergeAsync()); return true;
            case "promote": PromoteClick(this, none); return true;
            case "clean-history": CleanHistoryClick(this, none); return true;
            case "look-only": LookOnlyClick(this, none); return true;
            case "exit-preview": LeaveLookOnly(); return true;
            case "file-switcher": ShowFileSwitcher(); return true;
            case "reopen-closed": _ = ReopenClosedAsync(); return true;
            case "open-files": ShowOpenFiles(); return true;
            case "command-palette": ShowCommandPalette(); return true;
            case "keyboard-shortcuts": ShowShortcuts(); return true;
            case "visualiser": OpenVisualiser(); return true;
            case "revert": RevertDocument(ActiveDocument); return true;
            case "bars-wider" or "bars-narrower":
                if (ActiveSong is not { } zoomed) return false;
                zoomed.ZoomArrangement(id == "bars-wider" ? 1 : -1);
                return true;
            case "tracker-window": if (ActiveSong is not { } trackerSong) return false; trackerSong.OpenChosenTracker(); return true;
            case "go-back" or "go-forward": GoToPlace(id == "go-back"); return true;
            case "roll-window": if (ActiveSong is not { } rollSong) return false; rollSong.OpenRollWindow(this); return true;
            case "view-blocks" or "view-source" or "view-arrangement" or "view-roll" or "view-mixer" or "view-playlist":
                if (ActiveSong is null) return false;
                ShowView(Array.IndexOf(["view-blocks", "view-source", "view-arrangement", "view-roll", "view-mixer", "view-playlist"], id));
                return true;
            default:
                if (RunDebugCommand(id)) return true;   // debug-build, breakpoints and steps (MainWindow.Debug.cs)
                return ActiveDocument?.RunEditorCommand(id) ?? false;   // the editor commands (IntelliSense, definition, references, rename)
        }
    }

    /// <summary>Writes the keys of the key map next to the menu items (a menu item names its command with Tag="keys:id").</summary>
    private void ShowMenuKeys()
    {
        foreach (MenuItem top in MainMenu.Items.OfType<MenuItem>()) MenuKeys.Show(top, id => KeyMap.KeysOf(settings.Shortcuts.Keys, id));
        ShowBarKeys();
        NewSongItem.ToolTip = KeyMap.NewSongTip(KeyMap.KeysOf(settings.Shortcuts.Keys, "new-song"), KeyMap.KeysOf(settings.Shortcuts.Keys, "save-new-version"));
    }

    private void Undo()
    {
        if (ActiveDocument is { } doc) doc.Undo();
        else Status.Text = "Nothing to undo.";
    }

    private void Redo()
    {
        if (ActiveDocument is { } doc) doc.Redo();
        else Status.Text = "Nothing to redo.";
    }

    private async void SaveActive(object sender, ExecutedRoutedEventArgs e)
    {
        if (ActiveDocument is { } doc) await SaveDocumentAsync(doc);
    }

    private async Task SaveDocumentAsync(IStudioDocument doc)
    {
        if (RefusedInLook("Save")) return;
        if (doc is SongDocument song && IsUnnamed(song.Path)) await NameSongAsync(song);   // the first save of a song that was made at once asks for its name
        else await TrySaveAsync(doc);
    }

    private async void SaveAll(object sender, ExecutedRoutedEventArgs e)
    {
        if (RefusedInLook("Save all")) return;
        List<string> saved = [.. OpenDocuments().Where(d => d.Dirty).Select(d => d.Path)];
        if (await SaveAllAsync() && saved.Count > 0) await CheckpointAfterSaveAllAsync(saved);   // N2
    }

    private async void CloseActive(object sender, ExecutedRoutedEventArgs e)
    {
        if (LookOnly) LeaveLookOnly();
        else if (ActiveDocument is { } doc && ItemOf(doc) is { } item) await CloseDocumentAsync(item);
    }

    private Ample.Serendipity.Playback.InputMonitor? monitor;

    // W37: the machine's input on the output with low latency, beside the graph
    private void MonitorClick(object sender, RoutedEventArgs e)
    {
        if (monitor is { } running)
        {
            StudioAudioOutput.Shared.Remove(running);
            running.Dispose();
            monitor = null;
        }

        if (MonitorButton.IsChecked != true) return;
        (int rate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        Ample.Serendipity.Playback.InputMonitor made = new(channels, rate);
        if (!made.Start(rate) || !StudioAudioOutput.Shared.Add(made))
        {
            made.Dispose();
            MonitorButton.IsChecked = false;
            Say("No input could be monitored: there is no capture device, or it does not run at the output's rate.");
            return;
        }

        monitor = made;
        Say("Monitoring the input of the machine (low latency, beside the graph).");
    }

    // W36, K2, M25: MIDI keyboards play through the one router (MainWindow.MidiIn.cs)
    private void MidiInClick(object sender, RoutedEventArgs e) => SetMidiIn(MidiInButton.IsChecked == true);

    // M25, D5: Rec is the same take as Record of the keyboard and of a device, in every mode of playback
    private void RecordClick(object sender, RoutedEventArgs e)
    {
        if (LookOnly && RecordButton.IsChecked == true)
        {
            RecordButton.IsChecked = false;
            RefusedInLook("Record");
            return;
        }

        liveTransport?.ToggleRecord();
        RecordButton.IsChecked = takes.IsOn;
    }

    // Z45: the notes of a recording go into the song they were played for; when that song closed, they go to the clipboard as a clip, never lost
    private void RecordingFinished(SongDocument? song, IReadOnlyList<ToolNote> notes, bool songClosed)
    {
        RecordButton.IsChecked = false;
        RefreshTransport();
        if (notes.Count == 0)
        {
            Say("The recording ended: nothing was played.");
            return;
        }

        int bars = SongTime.BarsOfQuarters(song?.Parsed?.Project, notes.Max(n => n.Start + n.Length));
        if (song is not null && !songClosed && OpenDocuments().Contains(song))
        {
            song.KeepPlayedNotes(notes, bars);
            Say($"{notes.Count} played notes were kept in {System.IO.Path.GetFileName(song.Path)} as the clip played-notes.");
            return;
        }

        string clip = "midi-clip played-notes {\n  bars " + bars.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n  notes \""
            + RollTools.WithNotes(string.Empty, RollBars.Of(song?.Parsed?.Project, null), notes) + "\"\n}\n";
        Clipboard.SetText(clip);
        Say($"The song of the recording closed: its {notes.Count} notes are on the clipboard as a clip (paste it into a song).");
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        if (FuseChainHost.Shared is { } fuse && (fuse.Plan is not null || fuse.SegmentMode))
        {
            ShowPauseLabel(!fuse.TogglePause());   // W13: the Fuse playback pauses and plays on
            return;
        }

        if (audio.Playing) { audio.Pause(); ShowPauseLabel(false); }
        else if (built is not null)
        {
            if (audio.Loaded) audio.Resume();
            else audio.Play(built, TimeSpan.Zero);
            ShowPauseLabel(true);
            playTimer.Start();
        }
    }

    private void RecordHintMoved(object sender, MouseEventArgs e) => Hints.ShowFor(RecordHintHost);

    private void PositionPressed() => seeking = true;

    // Esc, or the mouse went to another window: the line follows the playback again
    private void PositionLetBe() => seeking = false;

    // the time under the pointer, in a tip above the line (never over the line itself)
    private void PositionMoved(object sender, MouseEventArgs e)
    {
        if (!Position.IsEnabled || Position.ActualWidth <= 0) return;
        Point at = e.GetPosition(Position);
        double seconds = Math.Clamp(at.X / Position.ActualWidth, 0, 1) * Position.Maximum;
        positionTip ??= new System.Windows.Controls.ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative, PlacementTarget = Position, IsHitTestVisible = false };
        positionTip.Content = TransportLcd.FormatTime(seconds);
        positionTip.HorizontalOffset = at.X + 8;
        positionTip.VerticalOffset = -28;   // above the line
        positionTip.IsOpen = true;
    }

    private void PositionLeft(object sender, MouseEventArgs e)
    {
        if (positionTip is not null) positionTip.IsOpen = false;
    }

    private System.Windows.Controls.ToolTip? positionTip;

    // dragging the line: the sound follows only in Build with everything built; otherwise it jumps on the release (PositionReleased)
    private void PositionValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!seeking || !SeekPolicy.ScrubsLive(playModeNow, built is not null && !builds.ManualBusy)) return;
        SeekTo(e.NewValue);
    }

    // the keys and UI Automation seek here; a ValueChanged never seeks by itself (drag: PositionValueChanged, release: PositionReleased)
    private void PositionKeyDown(object sender, KeyEventArgs e)
    {
        if (!Position.IsEnabled || SeekPolicy.KeyTarget(e.Key, Position.Value, Position.Maximum) is not { } target) return;
        e.Handled = true;
        Position.Value = target;
        SeekTo(target);
    }

    private void PositionUiaSeek(double seconds) => SeekTo(seconds);

    private void PositionReleased(double seconds)
    {
        seeking = false;
        SeekTo(seconds);
    }

    /// <summary>Moves the position slider, the time and the play lights (of the song that plays) with the playback.</summary>
    private void ShowPosition()
    {
        RefreshTransport();   // a Fuse playback starts and ends without a call here: the button follows it on the next tick
        ShowMasterMeter();
        if (StoppedByDeadDevice()) return;
        FollowWithMetronome();
        if (FuseChainHost.Shared is { Playing: true } fuse && !audio.Playing)
        {
            if (StudioAudioOutput.Shared.SongSilent)
            {
                StopWithWord("The sound stopped");
                return;
            }

            ShowFusePosition(fuse);
            return;
        }

        TimeSpan at = audio.Position, length = audio.Length;
        if (StoppedByItself(at)) return;
        Lcd.SeekLength = length.TotalSeconds;
        if (!frameLoop.IsOn && !seeking) Position.Value = Math.Min(Position.Maximum, at.TotalSeconds);   // with the frame loop on, ShowPlayBar moves the slider and the bar
        if (!frameLoop.IsOn) Lcd.ShowPosition(at.TotalSeconds);
        double bar = SongPlaces.BarsAt(soundingProject, at.TotalSeconds);
        if (!frameLoop.IsOn)
        {
            playingSong?.SetPlayBar(audio.Playing ? bar : null);
            if (audio.Playing) RenderTrace.PlayBarMoved();
        }
        // the play lights: on, playing, and the song is still the text that was built (an edit puts them out until the next build)
        bool lit = settings.Appearance.PlayLights && audio.Playing && playingSong is { } litSong && litSong.Revision == builtRevision;
        playingSong?.SetLights(lit ? bar : null, at.TotalSeconds, tempo, beatsPerBar);
        playingSong?.SetMasterLevel(audio.CurrentPeak);
        if (audio.Playing) playingSong?.SetLanePosition(at);
        if (WavePanel.Visibility == Visibility.Visible) WaveStrip.SetPosition(at.TotalSeconds);
        // the loop is on the audio clock (Z4): the region, or the whole song, wraps on its exact frame; this only tells the player what it is
        audio.SetLoop(LoopToggle.IsChecked == true && length > TimeSpan.Zero
            ? ActiveRegion() is { } loopRegion ? (TimeSpan.FromSeconds(loopRegion.From), TimeSpan.FromSeconds(loopRegion.To)) : (TimeSpan.Zero, length)
            : null);
        if (!audio.Playing && at >= length && length > TimeSpan.Zero)
        {
            if (LoopToggle.IsChecked == true && built is not null) { audio.Play(built, TimeSpan.Zero); return; }
            playTimer.Stop();
            ListenMeter.Rest();
            ShowPauseLabel(false);
        }
    }

    // W13: while Fuse plays, the slider and the time show where its chain is heard in its take
    private readonly Dictionary<string, WaveSource> fuseWaves = new(StringComparer.Ordinal);

    // the takes Fuse built for the song it plays: their waveforms go on the board as they come (the board showed none in Fuse play). UI-LAG: every
    // background build of Pulse raised this with the waves of its whole build, and each one loaded every wave and redrew the board, the arrangement
    // and the Playlist; now the builds of a second are gathered, and only a burst that brings a new or changed take loads and redraws (once)
    private void FuseWavesBuilt(IReadOnlyList<(StudioSession From, string Path, IReadOnlyList<WaveSource> Waves)> came)
    {
        bool changed = false;
        StudioSession? from = null;
        SongDocument? target = null;
        foreach ((StudioSession one, string path, IReadOnlyList<WaveSource> waves) in came)
        {
            if (one != session || FuseChainHost.Shared is not { Playing: true, Song: { } song } || !string.Equals(song.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
            if (!ReferenceEquals(song, fuseWavesSong))
            {
                fuseWaves.Clear();
                changed = true;
            }

            fuseWavesSong = song;
            changed |= MergeWaves(fuseWaves, waves);
            (from, target) = (one, song);
        }

        if (changed && from is not null && target is not null) _ = LoadWavesAsync(target, from, [.. fuseWaves.Values], text: null);   // gathered over more than one text
    }

    /// <summary>Puts the waves of a build into the set by block; true when one is new or another take (only then the board needs them).</summary>
    /// <param name="into">The waves by block.</param>
    /// <param name="waves">The waves of a build.</param>
    /// <returns>Whether the set changed.</returns>
    internal static bool MergeWaves(IDictionary<string, WaveSource> into, IEnumerable<WaveSource> waves)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(waves);
        bool changed = false;
        foreach (WaveSource wave in waves)
        {
            if (into.TryGetValue(wave.Block, out WaveSource? had) && had.DataId == wave.DataId) continue;
            into[wave.Block] = wave;
            changed = true;
        }

        return changed;
    }

    /// <summary>How long the waves of the builds Fuse and Pulse make are gathered before the board loads them (UI-LAG).</summary>
    internal static readonly TimeSpan WaveGathering = TimeSpan.FromSeconds(1);

    private Coalescer<(StudioSession From, string Path, IReadOnlyList<WaveSource> Waves)> FuseWavesIn => fuseWavesIn ??= new(
        flush => _ = Task.Delay(WaveGathering).ContinueWith(_ => Dispatcher.BeginInvoke(flush, DispatcherPriority.Background), TaskScheduler.Default),
        FuseWavesBuilt);

    private Coalescer<(StudioSession From, string Path, IReadOnlyList<WaveSource> Waves)>? fuseWavesIn;

    private SongDocument? fuseWavesSong;

    // the master meter: the song player's level, else the level of the whole output (Fuse, Pulse and the live sets play through it)
    private void ShowMasterMeter()
    {
        StudioAudioOutput output = StudioAudioOutput.Shared;
        if (audio.Playing) ListenMeter.Set(audio.PeakLeft, audio.PeakRight);
        else ListenMeter.Set(output.PeakLeft, output.PeakRight);
    }

    private void ShowFusePosition(FuseChainHost fuse)
    {
        if (fuse.EndsOnce(LoopToggle.IsChecked == true || fuse.Recording || HearGoesRound))
        {
            SongDocument? song = fuse.PlayingSong;
            StopAudio();
            StoppedAt(song, played: true);
            return;
        }

        // the play lights and the play bar follow the Fuse position too (they stayed dark in Fuse play); an edit runs live, so they stay on
        if (fuse.PlayingSong is { } playing)
        {
            soundingProject = playing.Parsed?.Project;
            tempo = playing.Parsed?.Project?.Tempo is { } t and > 0 ? t : 120;
            beatsPerBar = playing.Parsed?.Project?.BeatsPerBar ?? 4;
            double fuseBar = SongPlaces.BarsAt(soundingProject, fuse.PositionSeconds);
            if (!frameLoop.IsOn) { playing.SetPlayBar(fuseBar); RenderTrace.PlayBarMoved(); }   // with the frame loop on, ShowPlayBar moves the bar
            // a segment mode keeps its voice at the end of the song (a seek brings it back): the lights go out there
            bool ended = fuse.SegmentMode && fuse.LengthSeconds > 0 && fuse.PositionSeconds >= fuse.LengthSeconds - 0.05;
            playing.SetLights(settings.Appearance.PlayLights && waiting == Wait.None && !ended ? fuseBar : null, fuse.PositionSeconds, tempo, beatsPerBar);
            playing.SetLiveLevels(StudioAudioOutput.Shared.Peak);   // nothing is built for a song that plays live: its strips read the tree (issue 3309)
        }

        double length = fuse.LengthSeconds;
        Position.Maximum = Math.Max(0.1, length);
        Position.IsEnabled = length > 0;
        Lcd.SeekLength = length;
        TimeSpan at = TimeSpan.FromSeconds(Math.Min(fuse.PositionSeconds, Position.Maximum));
        if (!seeking) Position.Value = at.TotalSeconds;
        Lcd.ShowPosition(length > 0 ? at.TotalSeconds : fuse.PositionSeconds);   // a live Pulse tree has no length: the slider stays off, the clock runs on
    }

    private void StopClick(object sender, RoutedEventArgs e) => StopAll();

    private void StopPlaying(object sender, ExecutedRoutedEventArgs e) => StopAll();

    internal void StopAll()
    {
        bool played = TransportLoaded || builds.ManualBusy || solo is not null || waiting != Wait.None;
        FuseChainHost.Shared?.CancelPendingPlay();
        builds.CancelAll();
        StopAudio();
        lookPlace = null;
        ForgetHearAsked();
        EndHearing(stop: false);
        StoppedAt(ActiveSong ?? lastSong, played);   // back to the start place; a second Stop to bar 1
        stoppedByPerson = true;
        LiveMidi.Router.AllNotesOff();
        Status.Text = "Stopped.";
    }

    private void StopAudio(bool keepPosition = false)
    {
        waiting = Wait.None;
        ShowWaiting(null, null);
        StopLiveLines();   // nor the Playlist's live lines (L1.6)
        StudioAudioOutput.Shared.ForgetGivenUp();
        StopSolo();   // the song and a block on its own never play together
        FilePreviewWindow.StopAll();   // nor a preview of a sound file
        Explorer.Audition.Stop();
        SoundsView.Audition.Stop();
        AssistantView.StopSound();
        if (!listenStarting) StopListening();   // nor listening while editing (J1)
        if (FuseChainHost.Shared is { Sounding: true })
        {
            FuseChainHost.Shared.PlayingSong?.SetLights(null, 0, tempo, beatsPerBar);   // the Fuse song's lights go dark too
            FuseChainHost.Shared.PlayingSong?.SetPlayBar(null);
            FuseChainHost.Shared.Stop();   // nor the live chain (J2)
        }
        playTimer.Stop();
        ListenMeter.Rest();   // the clock that moves it stands still now
        metronome?.Rest();
        Tempo.ShowPlaying(null);
        TimeSpan was = audio.Position;
        audio.Stop();
        playingSong?.SetPlayBar(null);
        playingSong?.SetLights(null, 0, tempo, beatsPerBar);   // stopped: everything goes dark
        transportLoaded = false;
        transportPaused = false;
        RefreshTransport();
        if (!keepPosition) { Position.Value = 0; Lcd.ShowPosition(0); }
        else Position.Value = Math.Min(Position.Maximum, was.TotalSeconds);
    }

    private readonly StudioSettings settings = StudioSettings.Load(StudioSettings.DefaultPath);

    /// <summary>Gives the players the device of the settings (empty: the default); it is used the next time they play.</summary>
    private void ApplyAudioDevice()
    {
        audio.DeviceId = settings.Playback.OutputDeviceId;   // the one output of the Studio (the song, a block, previews, notes)
        NotePreview.Shared.DeviceId = settings.Playback.OutputDeviceId;
        StudioAudioOutput.Shared.DeviceId = settings.Playback.OutputDeviceId;
        LiveInstruments.Shared.UseSettings(settings.Playback);   // the buffers of live playing and what pressure does
    }

    /// <summary>Fills the Open recent menu with the recent projects that still exist (a click opens one through the same path as Open project).</summary>
    private void RecentOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != RecentMenu) return;   // a submenu inside it opening is not this menu
        RecentMenu.Items.Clear();
        IReadOnlyList<string> recent = settings.ExistingRecent();
        if (recent.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "(none yet)", IsEnabled = false });
            return;
        }

        foreach (string folder in recent)
        {
            string shown = UserFolderText.Shown(folder).Replace("_", "__", StringComparison.Ordinal);
            MenuItem item = new() { Header = shown, ToolTip = NewProjectRules.Describe(folder, DateTime.Now) };
            item.Click += (_, _) => _ = OpenProjectAsync(folder);
            RecentMenu.Items.Add(item);
        }

        RecentMenu.Items.Add(new Separator());
        MenuItem clear = new() { Header = "_Clear the list" };
        Hint.SetText(clear, "Forget the recent projects; the projects stay");
        clear.Click += (_, _) =>
        {
            settings.RecentProjects.Clear();
            settings.Start.Opened.Clear();
            _ = settings.Save(StudioSettings.DefaultPath);
        };
        RecentMenu.Items.Add(clear);
    }

    private async void OpenProjectClick(object sender, RoutedEventArgs e)
    {
        OpenFolderDialog dialog = new() { Title = "Choose an AMPLE project folder (a new folder becomes a project)" };
        if (dialog.ShowDialog(this) == true) await OpenProjectAsync(dialog.FolderName);
    }

    // the name and the folder of a new project, made and remembered; null: cancelled, or it could not be made (then with the reason)
    private string? NameNewProject(Window? owner, out string? why)
    {
        why = null;
        if (NewProjectDialog.Ask(owner, settings.LastProjectParent) is not { } target) return null;
        try
        {
            Directory.CreateDirectory(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = "Could not make the folder: " + ex.Message;
            return null;
        }

        settings.LastProjectParent = Path.GetDirectoryName(target) ?? string.Empty;
        _ = settings.Save(StudioSettings.DefaultPath);
        return target;
    }

    // M1: File > New project: the name and the folder (typed or chosen with Browse); a folder with that name is made and opened
    private async void NewProjectClick(object sender, RoutedEventArgs e)
    {
        if (NameNewProject(this, out string? why) is not { } target)
        {
            if (why is not null) Say(why, ToastKind.Error);
            return;
        }

        await OpenProjectAsync(target);
        await StartKeysAsync(target);
    }

    // a project that was just made: whether the keys play plugins
    private async Task StartKeysAsync(string target)
    {
        if (session is { } made && string.Equals(Path.GetFullPath(made.ProjectRoot), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            await PluginKeysChoice.StartProjectAsync(made, settings.Playback);
        }
    }

    private async void NewSongClick(object sender, RoutedEventArgs e)
    {
        if (session is null) { Status.Text = "Open a project first."; return; }
        await NewSongAsync(session.ProjectRoot);
    }

    /// <summary>Starts the log of a build and the timer that shows it (the Build Log and the progress in the status bar).</summary>
    private BuildRun BeginBuildLog(SongDocument song, string title, string kind)
    {
        buildLogSong = song;
        BuildRun run = buildLog.Begin(title, kind, DateTimeOffset.Now);
        buildLogClock.Start();
        return run;
    }

    // reads the log: new lines into the Build Log, the progress into the status bar; False when no build runs, and its clock stops
    private bool PullBuildLog()
    {
        BuildLogView.Pull();
        if (buildLog.Progress() is { } progress)
        {
            BuildProgressText.Text = progress.Text;
            BuildProgressBar.Value = progress.Fraction;
            BuildProgressBar.IsIndeterminate = progress.Total == 0;
            BuildProgressBox.Visibility = Visibility.Visible;
            if (playModeNow == PlayMode.Build && builds.ManualBusy) BuildFx.Show(BuildModeButton, progress.Total == 0 ? null : progress.Fraction);   // the Build segment fills
            return true;
        }

        BuildProgressBox.Visibility = Visibility.Collapsed;
        return false;
    }

    private void BuildProgressClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowBuildLog();
}
