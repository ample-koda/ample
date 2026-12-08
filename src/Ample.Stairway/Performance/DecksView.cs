using System.Globalization;
using Ample.Stairway.Playback;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>What the song decks need from the main window: the songs of the project, reading one, making the set of one, and the saved layout presets.</summary>
/// <param name="Songs">The songs of the open project (name and full path): a deck holds only these (owner default).</param>
/// <param name="Analyse">Reads a song for a deck: what the deck shows, or why not.</param>
/// <param name="MakeSet">Makes the set of a song for a layout (not started), or null and why.</param>
/// <param name="LoadPresets">Reads the saved layout presets.</param>
/// <param name="SavePresets">Keeps the saved layout presets; null when kept, else why not.</param>
public sealed record DeckHost(
    IReadOnlyList<(string Name, string Path)> Songs,
    Func<string, (DeckSongInfo? Info, string? Error)> Analyse,
    Func<string, PerformanceLayout, (PerformanceSet? Set, string? Why)> MakeSet,
    Func<IReadOnlyDictionary<string, PerformanceLayout>> LoadPresets,
    Func<IReadOnlyDictionary<string, PerformanceLayout>, string?> SavePresets);

/// <summary>What the song decks read of the Perform screen on every tick.</summary>
/// <param name="SetA">The set that plays (deck A), or null when the set is not entered.</param>
/// <param name="InfoA">The song of deck A.</param>
/// <param name="LayoutA">The set of deck A.</param>
/// <param name="WaveA">The recent peaks of deck A.</param>
/// <param name="WaveB">The recent peaks of deck B.</param>
public sealed record DeckView(PerformanceSet? SetA, DeckSongInfo InfoA, PerformanceLayout LayoutA, IReadOnlyList<float> WaveA, IReadOnlyList<float> WaveB);

/// <summary>
/// The song decks (PF9 to PF11, mockup <c>v2-decks.png</c>): deck A plays the current song, deck B has the next song of the project cued (read, laid out by a preset, its clips made in the
/// background); the sync card says how B follows A's clock and when it comes in; four transitions (cut, fade, merge by lanes, echo out) with the merge plan; the crossfader, which always
/// overrides the plan; and Start transition on the bar. The decks only drive the sets and the lanes' gains; every start lands on one frame of the mix clock.
/// </summary>
public sealed class DecksView : Grid
{
    private readonly DeckHost host;
    private readonly ComboBox songs = new() { Width = 240 };
    private readonly Button cue = new() { Content = "Cue deck B", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock titleA = new() { FontSize = 34, FontWeight = FontWeights.ExtraBold };
    private readonly TextBlock lineA = new() { Foreground = PerformancePalette.Muted };
    private readonly TextBlock titleB = new() { FontSize = 34, FontWeight = FontWeights.ExtraBold };
    private readonly TextBlock lineB = new() { Foreground = PerformancePalette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock loadB = new() { Foreground = PerformancePalette.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel sectionsA = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel sectionsB = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel lanesA = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel lanesB = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel presets = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly WaveView waveA = new(0xFF4FB8) { Height = 70, Margin = new Thickness(0, 12, 0, 0) };
    private readonly WaveView waveB = new(0x2DE2FF) { Height = 70, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock syncTempo = new() { FontSize = 34, FontWeight = FontWeights.ExtraBold, Foreground = PerformancePalette.Cyan, FontFamily = new FontFamily("Consolas") };
    private readonly TextBlock syncLocked = new() { HorizontalAlignment = HorizontalAlignment.Right, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock syncText = new() { Foreground = PerformancePalette.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel mergePlan = new();
    private readonly TextBlock mergeCaption = new() { Foreground = PerformancePalette.Muted, FontSize = 11 };
    private readonly Slider fader = new() { Minimum = 0, Maximum = 1, Value = 0, Margin = new Thickness(0, 6, 0, 6) };
    private readonly Button start = new() { Padding = new Thickness(14, 10, 14, 10), FontSize = 15, FontWeight = FontWeights.ExtraBold };
    private readonly Dictionary<TransitionKind, ToggleButton> kinds = [];
    private readonly JogWheel wheelA = new(0xFF4FB8) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly JogWheel wheelB = new(0x2DE2FF) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<ColumnDefinition> mergeDone = [];
    private readonly List<Action> stripShow = [];
    private readonly PreparedSlots prepared = new();   // PF21: songs warmed up in the background on virtual decks
    private readonly ComboBox[] slotSongs = [.. Enumerable.Range(0, 4).Select(_ => new ComboBox { Width = 170 })];
    private readonly TextBlock[] slotText = [.. Enumerable.Range(0, 4).Select(_ => new TextBlock { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 })];

    private static readonly int WarmAtOnce = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_WARM_AT_ONCE"), out int n) ? Math.Clamp(n, 1, 4) : 1;   // a measurement knob
    private readonly SemaphoreSlim warmGate = new(WarmAtOnce, WarmAtOnce);

    private sealed record WarmSong(DeckSongInfo Info, QuickPlan Plan, PerformanceSet Set);
    private readonly TextBox cueBox = new() { Width = 46, Text = "1", Margin = new Thickness(6, 0, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Dictionary<string, Slider> strips = [];
    private readonly List<int> order = [];   // the place in the song list of each line of the dropdown (the songs that fit deck A come first)
    private readonly Dictionary<string, DeckSongInfo?> analysed = [];
    private string rankedFor = string.Empty;
    private bool analysing;   // PF22: the songs of the list are read off the UI thread, one job at a time
    private PerformanceSet? setA;
    private DeckSongInfo? infoB;
    private int phraseBars = DeckSync.PhraseBars;
    private int? barsOverride;
    private QuickPlan? planB;
    private PerformanceSet? setB;
    private DeckRunner? runner;
    private string preset = DeckPresets.QuickName;
    private IReadOnlyDictionary<string, PerformanceLayout> saved;
    private TransitionKind kind = TransitionKind.Merge;
    private DeckView? last;
    private bool handOn;

    // Fixed decks, like a DJ mixer: a song stays on the side it was loaded on. The card of the song that plays (A) and the card of the
    // next song (B) trade sides after every transition, so the song that took over keeps its place, its strip and its wheel, and the
    // crossfader stays on its side. A and B are roles (now, next); left and right are the decks.
    private readonly TextBlock captionA = Caption(string.Empty, PerformancePalette.Pink);
    private readonly TextBlock captionB = Caption(string.Empty, PerformancePalette.Cyan);
    private readonly UIElement cardA;
    private readonly UIElement cardB;
    private bool playingRight;

    /// <summary>Initializes a new instance of the <see cref="DecksView"/> class.</summary>
    /// <param name="host">What the decks need from the main window.</param>
    public DecksView(DeckHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        saved = host.LoadPresets();
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Named(songs, "Deck B song");
        Named(cue, "Cue deck B");
        Named(cueBox, "Deck B cue bar");
        cueBox.TextChanged += (_, _) => ApplyCue();
        Named(fader, "Deck crossfader");
        Named(start, "Start transition");
        Named(wheelA, "Jog wheel deck A");
        Named(wheelB, "Jog wheel deck B");
        AutomationProperties.SetAutomationId(syncText, "DeckSync");
        AutomationProperties.SetAutomationId(loadB, "DeckBStatus");
        foreach ((string name, _) in host.Songs)
        {
            order.Add(songs.Items.Count);
            songs.Items.Add(name);
        }

        if (songs.Items.Count > 0) songs.SelectedIndex = 0;
        cue.Click += async (_, _) => await CueAsync();
        start.Click += async (_, _) => await StartTransitionAsync();
        fader.PreviewMouseLeftButtonDown += (_, _) => Hand(true);
        fader.PreviewMouseLeftButtonUp += (_, _) => Hand(false);
        fader.LostMouseCapture += (_, _) => Hand(false);
        fader.ValueChanged += (_, e) =>
        {
            if (runner is { } r) r.Fader = e.NewValue;
        };
        cardA = DeckCardA();
        cardB = DeckCardB();
        Place(cardA, 0);
        Place(Middle(), 1);
        Place(cardB, 2);
        ShowSides();
        ShowPresets();
        ShowMerge();
        ShowIdle();
    }

    /// <summary>Gets how often the lanes of the deck that plays ran out of sound (the demo checks that warming songs does not starve it).</summary>
    public long UnderrunsA => last?.SetA?.RingUnderruns() ?? 0;

    /// <summary>Gets the tempo of the deck that plays (the demo scratches in time with it).</summary>
    public double TempoA => last?.InfoA.Tempo ?? 0;

    /// <summary>Gets whether the transition has ended and B has taken over (the demo waits for it).</summary>
    public bool TransitionDone => runner is null || runner.Finished;

    /// <summary>Gets the jog wheel of deck A.</summary>
    public JogWheel WheelA => wheelA;

    /// <summary>Gets the jog wheel of deck B.</summary>
    public JogWheel WheelB => wheelB;

    /// <summary>Gets the set of deck B when it is cued, or null.</summary>
    public PerformanceSet? SetB => setB;

    /// <summary>Gets the song deck B holds, or null.</summary>
    public DeckSongInfo? InfoB => infoB;

    /// <summary>Gets the plan of deck B (its set and its look), or null.</summary>
    public QuickPlan? PlanB => planB;

    /// <summary>Gets the runner of the transition, or null.</summary>
    public DeckRunner? Runner => runner;

    /// <summary>Raised when B has taken over: the Perform screen makes the set of B its set (the new set, its layout and its look).</summary>
    public event Action<PerformanceSet, QuickPlan, DeckSongInfo>? TakenOver;

    /// <summary>Raised when something happens that belongs in the set list of a recording (a song cued, a transition started or done).</summary>
    public event Action<string>? Logged;

    /// <summary>One line about deck B for the trace of the demo: its clock, which lanes play or wait, how many clips are ready.</summary>
    /// <returns>The line.</returns>
    public string DiagA() => last?.SetA?.LaneReport() ?? "no set on A";

    /// <summary>Gets the lanes of deck B (the check log).</summary>
    /// <returns>The text.</returns>
    public string LanesB() => setB?.LaneReport() ?? "none";

    /// <summary>Gets what deck B does now (the demo log).</summary>
    /// <returns>The text.</returns>
    public string DiagB()
    {
        if (setB is not { } b || planB is not { } plan) return "none";
        int playing = 0, queued = 0, ready = 0, waits = 0, cannot = 0;
        foreach (PerformanceLane lane in plan.Layout.Lanes)
        {
            if (b.Engine.PlayingOn(lane.Name) is not null) playing++;
            if (b.Engine.QueuedOn(lane.Name) is not null) queued++;
            foreach (PerformanceClip clip in lane.Clips)
            {
                if (b.IsReady(lane.Name, clip.Id)) ready++;
                if (b.Waits(lane.Name, clip.Id)) waits++;
                if (b.WhyNot(lane.Name, clip.Id) is not null) cannot++;
            }
        }

        string firsts = string.Join("/", plan.Layout.Lanes.Select(l => b.FirstNoteBar(l.Name)?.ToString(CultureInfo.InvariantCulture) ?? "?"));
        return $"cue {cueBox.Text} (first note bars {firsts}, skip {b.StartSkipFrames}) heard {b.Heard()} lanes playing {playing} queued {queued}, "
            + $"clips ready {ready} waiting {waits} cannot {cannot}, remake requests {b.RemakeRequests}, rate {b.DeviceRate}";
    }

    /// <summary>Gets what the sync says now (a test).</summary>
    public string SyncText => syncText.Text;

    /// <summary>Gets what deck B says now (a test).</summary>
    public string StatusB => loadB.Text;

    /// <summary>Reads the Perform screen and draws the decks (the window's timer calls it).</summary>
    /// <param name="view">What the Perform screen knows.</param>
    public void Tick(DeckView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        last = view;
        setA = view.SetA;
        Rank(view.InfoA);
        foreach (Action show in stripShow) show();
        wheelA.Target = view.SetA?.Jog;
        wheelB.Target = setB?.Jog;
        DeckSongInfo a = view.InfoA;
        PerformanceSet? set = view.SetA;
        long frame = set?.Heard() ?? 0;
        int bar = set is null ? 1 : (int)(frame / set.Grid.FramesPerBar) + 1;
        titleA.Text = a.Title;
        string keyText = a.Key is { } k ? k.ToString() : "key unknown";
        string barText = bar.ToString(CultureInfo.InvariantCulture) + "/" + a.Bars.ToString(CultureInfo.InvariantCulture);
        lineA.Text = $"{Number(a.Tempo)} BPM  ·  {keyText}  ·  bar {barText}";
        waveA.Show(view.WaveA);
        waveB.Show(view.WaveB);
        ShowSections(sectionsA, a, bar);
        ShowLanes(lanesA, view.LayoutA, set);
        SyncState sync = DeckSync.Of(a.Tempo, infoB?.Tempo ?? 0, bar, phraseBars);
        syncTempo.Text = Number(a.Tempo > 0 ? a.Tempo : 0).PadLeft(5);
        syncLocked.Text = infoB is null ? string.Empty : sync.Locked ? "● LOCKED" : "● NOT LOCKED";
        syncLocked.Foreground = sync.Locked ? PerformancePalette.Lime : PerformancePalette.Amber;
        syncText.Text = infoB is null ? "Cue a song on deck B: it follows the clock of deck A." : sync.Text;
        lineB.Text = infoB is null ? "Choose a song of the project and press Cue deck B." : $"{Number(infoB.Tempo)} → {Number(a.Tempo)} BPM  ·  {KeyGuess.Text(a.Key, infoB.Key)}  ·  cued at bar 1";
        start.Content = set is null ? "Enter the set to start a transition" : runner?.BStarted == true ? "Transition runs"
            : $"▶  Start transition on bar {sync.StartBar.ToString(CultureInfo.InvariantCulture)}";
        start.IsEnabled = set is not null && setB is not null && runner?.BStarted != true;
        mergeCaption.Text = kind == TransitionKind.Merge
            ? $"MERGE PLAN · {TransitionPlan.DefaultBars(kind).ToString(CultureInfo.InvariantCulture)} BARS FROM BAR {sync.StartBar.ToString(CultureInfo.InvariantCulture)}"
            : kind.ToString().ToUpperInvariant() + " · PLAN";
        double fraction = runner is { BStarted: true, Plan: { } shown } && shown.Bars > 0 ? Math.Clamp(runner.Progress() / shown.Bars, 0, 1) : 0;
        foreach (ColumnDefinition done in mergeDone) done.Width = new GridLength(Math.Max(0.0001, fraction), GridUnitType.Star);
        if (runner is { BStarted: true } && setB is { } running) running.Tick();   // the cued song moves on like the set of deck A: its clips come in and its laps follow
        if (runner is { } r)
        {
            r.Tick();
            if (r.Finished && setB is { } taken && planB is { } plan && infoB is { } info)
            {
                runner = null;
                setB = null;
                planB = null;
                infoB = null;
                Logged?.Invoke(info.Title + " plays now (" + (playingRight ? "left" : "right") + " deck)");
                TakenOver?.Invoke(taken, plan, info);   // B is the set now; the Perform screen disposes A
                ShowIdle();
                SwapSides();   // the song that took over stays on its deck: the roles move, not the song
            }
        }
    }

    /// <summary>Sets the crossfader of the decks (a controller moved it).</summary>
    /// <param name="value">0 only A, 1 only B.</param>
    public void SetFader(double value)
    {
        double v = Math.Clamp(value, 0, 1);   // a controller's fader is physical: 0 is the left deck
        fader.Value = playingRight ? 1 - v : v;
    }

    /// <summary>Gets whether the song that plays is on the right deck (the decks trade roles after every transition).</summary>
    public bool PlayingOnRight => playingRight;

    /// <summary>Gets the jog wheel of the left deck (a controller's left jog).</summary>
    public JogWheel WheelLeft => playingRight ? wheelB : wheelA;

    /// <summary>Gets the jog wheel of the right deck.</summary>
    public JogWheel WheelRight => playingRight ? wheelA : wheelB;

    /// <summary>The song that took over keeps its deck: the playing card and the next card trade sides, and the crossfader is
    /// mirrored so it stays at the side of the song that plays.</summary>
    internal void SwapSides()
    {
        playingRight = !playingRight;
        fader.Value = 0;   // only the song that plays (the plan ended there)
        ShowSides();
    }

    private void ShowSides()
    {
        SetColumn(cardA, playingRight ? 2 : 0);
        SetColumn(cardB, playingRight ? 0 : 2);
        fader.IsDirectionReversed = playingRight;   // the fader's "now" end is at the deck that plays
        captionA.Text = (playingRight ? "RIGHT" : "LEFT") + " DECK · NOW PLAYING";
        captionB.Text = (playingRight ? "LEFT" : "RIGHT") + " DECK · NEXT";
    }

    /// <summary>Starts the transition that is chosen (a controller key, or the button).</summary>
    public void RequestStart() => _ = StartTransitionAsync();

    /// <summary>Shows the decks in a made-up state for a picture: a second song cued, both waveforms, the merge plan.</summary>
    /// <param name="a">The recent peaks of deck A.</param>
    /// <param name="b">The recent peaks of deck B.</param>
    /// <param name="layoutA">The set of deck A.</param>
    public void ShowForPicture(IReadOnlyList<float> a, IReadOnlyList<float> b, PerformanceLayout layoutA)
    {
        DeckSongInfo? mine = last?.InfoA;
        DeckSongInfo cued = new(
            string.Empty, "Second Song", 124, 4, 48, new MusicalKey(8, false),
            [new QuickSection("Intro", 1, 8, []), new QuickSection("Verse", 9, 16, []), new QuickSection("Drop", 17, 32, []), new QuickSection("Break", 33, 40, []), new QuickSection("Outro",
                41, 48, [])],
            mine?.Blocks ?? []);
        infoB = cued;
        planB = DeckPresets.Apply(preset, cued.Blocks);
        titleB.Text = cued.Title;
        loadB.Text = "Loaded in the background: notes and takes ready (2.4 s). Drop any song of the project here.";
        ShowSections(sectionsB, cued, 1);
        ShowLanes(lanesB, planB.Layout, null);
        DeckSongInfo shown = mine ?? new DeckSongInfo(string.Empty, "First Song", 128, 4, 48, new MusicalKey(5, true), [], []);
        Tick(new DeckView(null, shown with { Tempo = 128, Key = new MusicalKey(5, true), Bars = 48 }, layoutA, a, b));
        mergeCaption.Text = "MERGE PLAN \u00B7 16 BARS FROM BAR 25";
    }

    /// <summary>The demo: chooses a song of the project for deck B by its file name and cues it (the same path as the Cue button).</summary>
    /// <param name="fileName">The file name.</param>
    /// <returns>The work; true when the song was found.</returns>
    public async Task<bool> DemoCueAsync(string fileName)
    {
        int at = host.Songs.ToList().FindIndex(s => string.Equals(s.Name, fileName, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return false;
        songs.SelectedIndex = Math.Max(0, order.IndexOf(at));
        await CueAsync();
        return true;
    }

    /// <summary>The demo: starts a transition of a kind with its own length and phrase (the same path as the Start transition button).</summary>
    /// <param name="transition">The kind.</param>
    /// <param name="bars">The bars it lasts.</param>
    /// <param name="phrase">The bars of the phrase it lines up on.</param>
    /// <returns>The work.</returns>
    public async Task DemoStartAsync(TransitionKind transition, int bars, int phrase)
    {
        ChooseKind(transition);
        barsOverride = bars;
        phraseBars = Math.Max(1, phrase);
        await StartTransitionAsync();
    }

    /// <summary>The demo: the value of a slider of a channel strip.</summary>
    /// <param name="name">The deck, a space and the control.</param>
    /// <returns>The value.</returns>
    public double StripValue(string name) => strips.TryGetValue(name, out Slider? s) ? s.Value : 0;

    /// <summary>The demo: moves a slider of a channel strip (<c>A FILTER</c>, <c>B LOW</c>, ...) as a hand would; the same path as the mouse.</summary>
    /// <param name="name">The deck, a space and the control.</param>
    /// <param name="value">The value.</param>
    public void DemoStrip(string name, double value)
    {
        if (strips.TryGetValue(name, out Slider? s)) s.Value = value;
    }

    /// <summary>Lets go of deck B and the transition (the set is left or the window is closed).</summary>
    public void Release()
    {
        for (int i = 0; i < prepared.Slots.Count; i++) DropSlot(i);
        setB?.Dispose();
        setB = null;
        runner = null;
        cuedDecks.Clear();
        StudioAudioOutput.Shared.Cue.Listening = false;
        headphones?.Dispose();
        headphones = null;
        planB = null;
    }

    private void Hand(bool on)
    {
        handOn = on;
        if (runner is { } r) r.Held = on;
    }

    private async Task CueAsync()
    {
        if (songs.SelectedIndex < 0 || songs.SelectedIndex >= order.Count)
        {
            loadB.Text = "The project has no other song to cue.";
            return;
        }

        if (runner?.BStarted == true)
        {
            loadB.Text = "A transition runs: cue the next song when it is done.";
            return;
        }

        (string name, string path) = host.Songs[order[songs.SelectedIndex]];
        if (prepared.Find(path) is { } warm)
        {
            // PF21: the song is on a prepared slot: ready, it is cued at once; still warming, the percent is shown here and it comes in when it is ready
            DateTime asked = DateTime.UtcNow;
            while (warm.State == SlotState.Warming)
            {
                loadB.Text = $"{name} is warming up in the background: {warm.Percent} %";
                await Task.Delay(200);
            }

            if (warm.State == SlotState.Ready && warm.Payload is WarmSong ready && runner?.BStarted != true)
            {
                prepared.Touch(warm.Index, Environment.TickCount64);
                setB?.Dispose();
                runner = null;
                infoB = ready.Info;
                planB = ready.Plan;
                setB = ready.Set;
                warm.Payload = null;
                prepared.Clear(warm.Index);
                slotSongs[warm.Index].SelectedIndex = 0;
                Logged?.Invoke(ready.Info.Title + " cued on deck B (from a prepared slot)");
                ShowSections(sectionsB, ready.Info, 1);
                ShowLanes(lanesB, ready.Plan.Layout, null);
                FinishDeckB(ready.Set, (DateTime.UtcNow - asked).TotalSeconds, true);
                titleB.Text = ready.Info.Title;
                return;
            }
        }

        // PF22: a cold cue reads the song on the pool (or takes what the ranking already read), never on the UI thread
        loadB.Text = $"Reading {name}…";
        (DeckSongInfo? info, string? error) = analysed.TryGetValue(path, out DeckSongInfo? known) && known is not null
            ? (known, null)
            : await Task.Run(() => host.Analyse(path));
        if (info is null)
        {
            loadB.Text = error ?? "That song could not be read.";
            return;
        }

        if (runner?.BStarted == true) return;   // a transition started while the song was read
        analysed[path] = info;
        loadB.Text = string.Empty;
        infoB = info;
        Logged?.Invoke(info.Title + " cued on deck B");
        await MakeDeckBAsync();
        titleB.Text = info.Title;
        loadB.Text = loadB.Text.Length == 0 ? $"{name} is cued." : loadB.Text;
    }

    private async Task MakeDeckBAsync()
    {
        if (infoB is not { } info) return;
        if (runner?.BStarted == true) return;
        setB?.Dispose();
        setB = null;
        runner = null;
        PerformanceLayout? savedSet = saved.TryGetValue(preset, out PerformanceLayout? s) ? s : null;
        planB = DeckPresets.Apply(preset, info.Blocks, savedSet);
        if (planB.Layout.Lanes.Count == 0)
        {
            loadB.Text = $"{info.Title} has no blocks that make sound a pad can play.";
            return;
        }

        PerformanceLayout layoutB = planB.Layout;
        (PerformanceSet? made, string? why) = await Task.Run(() => host.MakeSet(info.Path, layoutB));   // PF22: off the UI thread
        if (runner?.BStarted == true || !ReferenceEquals(infoB, info))
        {
            made?.Dispose();   // another song was cued, or a transition started, while the set was made
            return;
        }

        if (made is null)
        {
            loadB.Text = why ?? "The set of that song could not be made.";
            return;
        }

        setB = made;
        made.AttachRemake(post => Dispatcher.InvokeAsync(post));   // the cued song makes its waiting clips again when their takes land, like the set of deck A
        ShowSections(sectionsB, info, 1);
        ShowLanes(lanesB, planB.Layout, null);
        loadB.Text = "Loading in the background… (notes and takes of the lanes)";
        DateTime began = DateTime.UtcNow;
        await made.PrepareAsync((_, _) => { });
        if (ReferenceEquals(setB, made)) FinishDeckB(made, (DateTime.UtcNow - began).TotalSeconds, false);
    }

    // deck B has its set: the sections from the first notes, the cue bar, the runner of the transition
    private void FinishDeckB(PerformanceSet made, double seconds, bool warm)
    {
        if (planB is not { } plan) return;
        {
            string took = seconds.ToString("0.0", CultureInfo.InvariantCulture);
            loadB.Text = warm ? $"Cued from a prepared slot ({took} s). Drop any song of the project here."
                : $"Loaded in the background: notes and takes ready ({took} s). Drop any song of the project here.";
            if (infoB is { } shownInfo)
            {
                // the sections of the cued song from where its notes really begin (the pass has made them)
                infoB = shownInfo with { Sections = QuickStart.Sections(shownInfo.Blocks, plan.Roles, made.FirstNoteBarOfBlock) };
                ShowSections(sectionsB, infoB, 1);
            }

            cueBox.Text = made.CueBar().ToString(CultureInfo.InvariantCulture);   // the first bar where most lanes sound, on a phrase (the pass has made the notes now)
            ApplyCue();
            if (last?.SetA is { } a) runner = new DeckRunner(a, made, DeckPresets.OpeningEntries(plan.Layout), DeckPresets.DropEntries(plan.Layout));
        }
    }

    // the Prepared strip (PF21): four virtual decks; a song put in one is warmed up in the background (the pass, its notes and takes, the set made but silent and not ticking)
    private StackPanel Prepared()
    {
        StackPanel strip = new() { Margin = new Thickness(0, 6, 0, 0) };
        strip.Children.Add(Caption("PREPARED (warm in the background: cueing one is instant)", PerformancePalette.Muted));
        for (int i = 0; i < slotSongs.Length; i++)
        {
            int at = i;
            slotSongs[i].Items.Add("(empty)");
            foreach ((string name, _) in host.Songs) slotSongs[i].Items.Add(name);
            slotSongs[i].SelectedIndex = 0;
            Named(slotSongs[i], $"Prepared slot {i + 1}");
            AutomationProperties.SetAutomationId(slotText[i], $"PreparedSlotText{i + 1}");
            slotSongs[i].SelectionChanged += (_, _) => _ = WarmAsync(at);
            stripShow.Add(() => slotText[at].Text = prepared.Slots[at].Text);
            slotText[i].Text = prepared.Slots[i].Text;
            slotText[i].Foreground = PerformancePalette.Muted;
            Button toB = DeckButton("▶ B", $"Prepared slot {i + 1} to deck B");
            toB.Margin = new Thickness(6, 0, 0, 0);
            toB.ToolTip = "Cue this song on deck B (instant when it is warm)";
            toB.Click += async (_, _) => await CueSlotAsync(at);
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            row.Children.Add(slotSongs[i]);
            row.Children.Add(toB);
            row.Children.Add(slotText[i]);
            strip.Children.Add(row);
        }

        Button fill = DeckButton("WARM NEXT 4", "Warm the next songs");
        fill.ToolTip = "Puts the songs that fit deck A best in the empty slots (one warms at a time)";
        fill.Click += (_, _) => FillSlots();
        strip.Children.Add(fill);
        return strip;
    }

    // a prepared slot goes to deck B the same way the Cue button does: the song is chosen in the list and cued (instant when the slot is ready)
    private async Task CueSlotAsync(int slot)
    {
        if (prepared.Slots[slot].Path is not { Length: > 0 } path) return;
        int at = host.Songs.ToList().FindIndex(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || order.IndexOf(at) < 0) return;
        songs.SelectedIndex = order.IndexOf(at);
        await CueAsync();
    }

    /// <summary>
    /// Fills the empty prepared slots with the songs of the list in its order (the ones that fit deck A come first), skipping the song that plays and the ones
    /// already in a slot. Each slot warms in turn behind the warm gate, so the deck that plays is never starved.
    /// </summary>
    public void FillSlots()
    {
        string playing = last?.InfoA.Path ?? string.Empty;
        int slot = 0;
        foreach (int at in order)
        {
            while (slot < slotSongs.Length && prepared.Slots[slot].State != SlotState.Empty) slot++;
            if (slot >= slotSongs.Length) return;
            (_, string path) = host.Songs[at];
            if (string.Equals(path, playing, StringComparison.OrdinalIgnoreCase) || prepared.Find(path) is not null) continue;
            if (setB is not null && infoB is { } cued && string.Equals(cued.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
            slotSongs[slot].SelectedIndex = at + 1;   // the change starts its warm-up (WarmAsync), which marks the slot at once
            slot++;
        }
    }

    /// <summary>The demo: puts a song of the project in a prepared slot and waits until it is ready or failed.</summary>
    /// <param name="slot">The slot, from 0.</param>
    /// <param name="fileName">The song file name.</param>
    /// <returns>The seconds it took, or -1 when the song was not found or could not be prepared.</returns>
    public async Task<double> DemoPrepareAsync(int slot, string fileName)
    {
        int at = host.Songs.ToList().FindIndex(s => string.Equals(s.Name, fileName, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || slot < 0 || slot >= slotSongs.Length) return -1;
        DateTime began = DateTime.UtcNow;
        slotSongs[slot].SelectedIndex = at + 1;
        while (prepared.Slots[slot].State == SlotState.Warming || prepared.Slots[slot].State == SlotState.Empty && (DateTime.UtcNow - began).TotalSeconds < 2) await Task.Delay(200);
        return prepared.Slots[slot].State == SlotState.Ready ? (DateTime.UtcNow - began).TotalSeconds : -1;
    }

    /// <summary>Gets the text of a prepared slot (a test, the demo log).</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The text.</returns>
    public string SlotText(int slot) => prepared.Slots[slot].Text;

    /// <summary>Gets the state of a prepared slot (the short check).</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The state.</returns>
    public SlotState SlotStateOf(int slot) => prepared.Slots[slot].State;

    /// <summary>The check: cues a prepared slot on deck B (the same path as its ▶ B button).</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The work.</returns>
    public Task DemoCueSlotAsync(int slot) => CueSlotAsync(slot);

    private void DropSlot(int index)
    {
        if (prepared.Slots[index].Payload is WarmSong held) held.Set.Dispose();   // its takes stay on the disk
        prepared.Clear(index);
    }

    private async Task WarmAsync(int index)
    {
        int pick = slotSongs[index].SelectedIndex - 1;
        if (pick < 0 || pick >= host.Songs.Count)
        {
            DropSlot(index);
            return;
        }

        (string name, string path) = host.Songs[pick];
        if (prepared.Find(path) is { } same && same.Index != index)
        {
            slotText[index].Text = $"{name} is already in slot {same.Index + 1}";
            return;
        }

        DropSlot(index);
        prepared.Begin(index, path, name, Environment.TickCount64);
        // songs are warmed one at a time: four at once starve the deck that plays (30 empty rings in the test run)
        await warmGate.WaitAsync();
        try
        {
            if (!StillWanted(index, path)) return;
            prepared.Started(index);
            await WarmOneAsync(index, name, path);
        }
        finally
        {
            warmGate.Release();
        }
    }

    private bool StillWanted(int index, string path) => prepared.Slots[index].State == SlotState.Warming && string.Equals(prepared.Slots[index].Path, path, StringComparison.OrdinalIgnoreCase);

    private async Task WarmOneAsync(int index, string name, string path)
    {
        // reading a big song is not for the UI thread, and a song the ranking already read is not read again (PF22: a parse less per warm slot)
        (DeckSongInfo? info, string? error) = analysed.TryGetValue(path, out DeckSongInfo? known) && known is not null
            ? (known, null)
            : await Task.Run(() => host.Analyse(path));
        if (info is not null) analysed[path] = info;
        if (info is null)
        {
            prepared.Fail(index, error ?? "that song could not be read");
            return;
        }

        PerformanceLayout? savedSet = saved.TryGetValue(preset, out PerformanceLayout? s) ? s : null;
        QuickPlan plan = DeckPresets.Apply(preset, info.Blocks, savedSet);
        if (plan.Layout.Lanes.Count == 0)
        {
            prepared.Fail(index, "no blocks that make sound a pad can play");
            return;
        }

        PerformanceLayout layout = plan.Layout;
        (PerformanceSet? made, string? why) = await Task.Run(() => host.MakeSet(path, layout));   // PF22: making the set is no work for the UI thread (a stall per warm slot)
        if (made is null)
        {
            prepared.Fail(index, why ?? "its set could not be made");
            return;
        }

        made.AttachRemake(post => Dispatcher.InvokeAsync(post));
        int total = Math.Max(1, plan.Layout.Lanes.Sum(l => l.Clips.Count)), done = 0;
        await made.PrepareAsync((_, _) => prepared.SetPercent(index, PreparedSlots.PercentOf(++done, total)));
        PreparedSlot slot = prepared.Slots[index];
        if (slot.State != SlotState.Warming || !string.Equals(slot.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            made.Dispose();   // the slot was given another song or emptied while this one warmed
            return;
        }

        DeckSongInfo shown = info with { Sections = QuickStart.Sections(info.Blocks, plan.Roles, made.FirstNoteBarOfBlock) };
        slot.Payload = new WarmSong(shown, plan, made);
        prepared.MarkReady(index);
        foreach (PreparedSlot over in prepared.Overflow()) DropSlot(over.Index);   // the memory cap: the least recently used set goes first
    }

    // the cue bar of deck B (the first hot cue): the clips of B come in from that bar of their song; it counts only until B has started
    private void ApplyCue()
    {
        if (setB is not { } b || runner?.BStarted == true || starting) return;   // while the transition starts the clips are launched: nothing may seek them now
        if (!int.TryParse(cueBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bar)) return;
        b.StartSkipFrames = (Math.Clamp(bar, 1, 9999) - 1L) * b.Grid.FramesPerBar;
        // the clips of the launches are put at the cue on the pool
        if (planB is { } shown) _ = b.PreSeekAsync([.. DeckPresets.OpeningEntries(shown.Layout), .. DeckPresets.DropEntries(shown.Layout) ?? []]);
    }

    private bool starting;

    private async Task StartTransitionAsync()
    {
        if (starting || last?.SetA is not { } a || setB is not { } b || planB is not { } plan) return;
        starting = true;
        try
        {
            await StartTransitionCoreAsync(a, b, plan);
        }
        finally
        {
            starting = false;
        }
    }

    private async Task StartTransitionCoreAsync(PerformanceSet a, PerformanceSet b, QuickPlan plan)
    {
        runner ??= new DeckRunner(a, b, DeckPresets.OpeningEntries(plan.Layout), DeckPresets.DropEntries(plan.Layout));
        int bar = (int)(a.Heard() / a.Grid.FramesPerBar) + 1;
        SyncState sync = DeckSync.Of(last?.InfoA.Tempo ?? 0, infoB?.Tempo ?? 0, bar, phraseBars);
        runner.Fader = fader.Value;
        runner.Held = handOn;
        await b.Seeked;   // the clips are at the cue before they are launched
        bool ok = await runner.StartAsync(kind, barsOverride ?? TransitionPlan.DefaultBars(kind), sync.StartBar, sync.Speed);
        loadB.Text = ok ? $"The transition starts on bar {sync.StartBar.ToString(CultureInfo.InvariantCulture)}." : "No sound device could be opened for deck B.";
        if (ok) Logged?.Invoke($"{TransitionPlan.NameOf(kind)} from {last?.InfoA.Title} to {infoB?.Title} on bar {sync.StartBar.ToString(CultureInfo.InvariantCulture)}");
    }

    // the songs that fit the one that plays come first, with a mark (tempo that can lock, key a fifth or less away); read once per song that plays
    private void Rank(DeckSongInfo a)
    {
        if (a.Path == rankedFor || runner?.BStarted == true) return;
        rankedFor = a.Path;
        List<(string Name, double Tempo, MusicalKey? Key)> candidates = [];
        Dictionary<string, (string Name, int At)> byName = [];
        List<string> unread = [];
        for (int i = 0; i < host.Songs.Count && i < 16; i++)
        {
            (string name, string path) = host.Songs[i];
            if (string.Equals(path, a.Path, StringComparison.OrdinalIgnoreCase)) continue;
            if (!analysed.TryGetValue(path, out DeckSongInfo? info))
            {
                unread.Add(path);   // PF22: never read a song on the UI thread inside the tick (it stalled the decks at every change of song)
                continue;
            }

            if (info is null) continue;
            candidates.Add((name, info.Tempo, info.Key));
            byName[name] = (name, i);
        }

        string picked = songs.SelectedIndex >= 0 && songs.SelectedIndex < order.Count ? host.Songs[order[songs.SelectedIndex]].Name : string.Empty;
        IReadOnlyList<(string Name, bool Good)> ranked = DeckSync.Rank(a.Tempo, a.Key, candidates);
        List<int> next = [.. ranked.Select(r => byName[r.Name].At)];
        for (int i = 0; i < host.Songs.Count; i++)
        {
            if (!next.Contains(i)) next.Add(i);
        }

        order.Clear();
        order.AddRange(next);
        songs.Items.Clear();
        foreach (int at in order)
        {
            string name = host.Songs[at].Name;
            bool good = ranked.Any(r => r.Good && r.Name == name);
            songs.Items.Add(good ? "★ " + name + "  (fits)" : name);
        }

        int keep = picked.Length > 0 ? order.FindIndex(i => host.Songs[i].Name == picked) : -1;
        songs.SelectedIndex = keep >= 0 ? keep : (songs.Items.Count > 0 ? 0 : -1);
        if (unread.Count > 0) _ = ReadSongsAsync(unread);
    }

    // PF22: the songs the ranking still lacks are read on the pool; when they are in, the list is ranked again on the next tick
    private async Task ReadSongsAsync(List<string> paths)
    {
        if (analysing) return;
        analysing = true;
        try
        {
            List<(string Path, DeckSongInfo? Info)> read = await Task.Run(() => paths.Select(p => (p, host.Analyse(p).Info)).ToList());
            foreach ((string path, DeckSongInfo? info) in read) analysed[path] = info;
            rankedFor = string.Empty;   // rank again with what came in
        }
        finally
        {
            analysing = false;
        }
    }

    /// <summary>The channel strip of a deck: low, mid and high of the EQ (all the way left is the kill) and the filter knob (left a low-pass, right a high-pass, middle off).</summary>
    private StackPanel Strip(string deck, Func<DeckMixer?> mixer)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        void Knob(string name, double min, double max, Func<DeckMixer, double> get, Action<DeckMixer, double> set)
        {
            Slider slider = new() { Minimum = min, Maximum = max, Value = get(new DeckMixer(48000, 1)), Width = 74, Margin = new Thickness(4, 0, 4, 0) };
            Named(slider, $"Deck {deck} {name}");
            strips[$"{deck} {name}"] = slider;
            bool shown = false;
            slider.ValueChanged += (_, e) =>
            {
                if (!shown && mixer() is { } m) set(m, e.NewValue);
            };
            slider.MouseDoubleClick += (_, _) => slider.Value = get(new DeckMixer(48000, 1));
            stripShow.Add(() =>
            {
                if (mixer() is not { } m || slider.IsMouseCaptureWithin) return;
                shown = true;
                slider.Value = get(m);
                shown = false;
            });
            StackPanel cell = new();
            cell.Children.Add(new TextBlock { Text = name, Foreground = PerformancePalette.Muted, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
            cell.Children.Add(slider);
            row.Children.Add(cell);
        }

        Knob("LOW", 0, DeckMixer.MaxBand, m => m.Low, (m, v) => m.Low = v);
        Knob("MID", 0, DeckMixer.MaxBand, m => m.Mid, (m, v) => m.Mid = v);
        Knob("HIGH", 0, DeckMixer.MaxBand, m => m.High, (m, v) => m.High = v);
        Knob("FILTER", -1, 1, m => m.Filter, (m, v) => m.Filter = v);
        return row;
    }

    private CueOutput? headphones;   // PF15: the second device the cued decks are heard on
    private readonly HashSet<string> cuedDecks = [];
    private readonly Dictionary<string, DeckWaveView> stacked = new() { ["A"] = new DeckWaveView(0xFF4FB8) { Height = 54 }, ["B"] = new DeckWaveView(0x2DE2FF) { Height = 54 } };
    private CrossfaderCurve curve = CrossfaderCurve.Smooth;

    /// <summary>
    /// The hands of a deck (PF15-PF19): CUE (heard in the headphones, before the up-fader; a cued song that has not started plays there only), KEY LOCK, SYNC and
    /// nudge, then trim, the up-fader with its meter and the tempo fader, the phase against the other deck, and the hot cues of the song's sections.
    /// </summary>
    /// <param name="deck">A or B (the role: A plays, B is next).</param>
    /// <param name="set">The set of this deck.</param>
    /// <param name="info">Its song.</param>
    /// <param name="otherSet">The set of the other deck.</param>
    /// <param name="otherInfo">The other deck's song.</param>
    /// <returns>The controls.</returns>
    private StackPanel DeckControls(string deck, Func<PerformanceSet?> set, Func<DeckSongInfo?> info, Func<PerformanceSet?> otherSet, Func<DeckSongInfo?> otherInfo)
    {
        StackPanel box = new() { Margin = new Thickness(0, 8, 0, 0) };
        DeckWaveView grid = new(deck == "A" ? 0xFF4FB8u : 0x2DE2FFu);   // PF20: the waveform with its beat grid and sections
        Named(grid, $"Deck {deck} beat grid");
        box.Children.Add(grid);
        WrapPanel buttons = new();
        ToggleButton cueButton = DeckToggle("CUE", $"Deck {deck} cue");
        cueButton.Click += async (_, _) => await CueDeckAsync(deck, set(), cueButton);
        ToggleButton lockButton = DeckToggle("KEY LOCK", $"Deck {deck} key lock");
        Button sync = DeckButton("SYNC", $"Deck {deck} sync");
        Slider tempo = DeckSlider(-1, 1, 0, $"Deck {deck} tempo");
        sync.Click += (_, _) =>
        {
            if (set() is not { } s || info() is not { } own || otherInfo() is not { } other) return;
            double master = other.Tempo * (otherSet()?.Speed ?? 1);
            double speed = Beatmatch.SyncSpeed(own.Tempo, master);
            tempo.Value = Beatmatch.FaderOf(speed);
            s.SetSpeed(speed);
        };
        Button slower = DeckButton("◀", $"Deck {deck} nudge slower"), faster = DeckButton("▶", $"Deck {deck} nudge faster");
        Nudge(slower, set, tempo, -1);
        Nudge(faster, set, tempo, 1);
        buttons.Children.Add(cueButton);
        buttons.Children.Add(lockButton);
        buttons.Children.Add(sync);
        buttons.Children.Add(slower);
        buttons.Children.Add(faster);
        box.Children.Add(buttons);

        Slider trim = DeckSlider(-1, 1, 0, $"Deck {deck} trim");
        Slider up = DeckSlider(0, 1, 1, $"Deck {deck} up-fader");
        ProgressBar meter = new() { Minimum = 0, Maximum = 60, Height = 8, Margin = new Thickness(0, 4, 0, 0), Foreground = PerformancePalette.Lime, Background = PerformancePalette.Chrome };
        Named(meter, $"Deck {deck} meter");
        tempo.ValueChanged += (_, e) =>
        {
            if (tempo.IsMouseCaptureWithin && set() is { } s) s.SetSpeed(Beatmatch.SpeedOf(e.NewValue));
        };
        tempo.MouseDoubleClick += (_, _) =>
        {
            tempo.Value = 0;
            set()?.SetSpeed(1);
        };
        UniformGrid sliders = new() { Columns = 3, Margin = new Thickness(0, 6, 0, 0) };
        sliders.Children.Add(Labelled("TRIM", trim));
        sliders.Children.Add(Labelled("UP", up));
        sliders.Children.Add(Labelled("TEMPO ±8 %", tempo));
        box.Children.Add(sliders);
        box.Children.Add(meter);
        TextBlock phase = new() { Foreground = PerformancePalette.Muted, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
        box.Children.Add(phase);
        WrapPanel cues = new() { Margin = new Thickness(0, 6, 0, 0) };
        box.Children.Add(cues);

        // PF19: beat jump (whole bars, on the next bar line) and loops of 1, 2, 4 or 8 bars; a roll loops while it is held and comes back where the song would be
        WrapPanel moves = new() { Margin = new Thickness(0, 4, 0, 0) };
        foreach (int bars in new[] { -16, -4, -1, 1, 4, 16 })
        {
            Button jump = DeckButton(bars < 0 ? $"◀ {-bars}" : $"{bars} ▶", $"Deck {deck} jump {bars} bars");
            int by = bars;
            jump.Click += (_, _) =>
            {
                if (set() is { } s) _ = s.JumpAsync(Math.Max(1, s.SongBar + 1 + by));   // from the bar it lands on
            };
            moves.Children.Add(jump);
        }

        int loopStart = 0, loopBars = 0, rollReturn = 0;
        bool jumping = false;
        foreach (int bars in new[] { 1, 2, 4, 8 })
        {
            ToggleButton loop = DeckToggle($"LOOP {bars}", $"Deck {deck} loop {bars}");
            int size = bars;
            loop.Click += (_, _) =>
            {
                loopBars = loop.IsChecked == true ? size : 0;
                loopStart = set()?.SongBar ?? 1;
                foreach (UIElement other in moves.Children)
                {
                    if (other is ToggleButton t && t != loop && t.Content is string text && text.StartsWith("LOOP", StringComparison.Ordinal)) t.IsChecked = false;
                }
            };
            moves.Children.Add(loop);
        }

        Button roll = DeckButton("ROLL 1", $"Deck {deck} roll");
        roll.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (set() is not { } s) return;
            loopStart = s.SongBar;
            loopBars = 1;
            rollReturn = s.SongBar;
        };
        roll.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (set() is not { } s || rollReturn == 0) return;
            int heldBars = s.SongBar - loopStart;
            loopBars = 0;
            _ = s.JumpAsync(rollReturn + Math.Max(1, heldBars + 1));   // where the song would be had it played on
            rollReturn = 0;
        };
        moves.Children.Add(roll);
        box.Children.Add(moves);
        stripShow.Add(() =>
        {
            // a loop: one bar before its end the jump back to its start is set, so it lands on the loop's end
            if (loopBars <= 0 || jumping || set() is not { } s || s.SongBar < loopStart + loopBars - 1) return;
            jumping = true;
            s.JumpAsync(loopStart).ContinueWith(_ => jumping = false, TaskScheduler.FromCurrentSynchronizationContext());
        });
        string shownCues = string.Empty;

        // every tick: the deck's output follows the controls (an output is made anew each time the deck starts), the meter and the phase are shown
        stripShow.Add(() =>
        {
            PerformanceSet? s = set();
            bool previewing = deck == "B" && runner?.BStarted != true;
            if (s?.Output is { } o)
            {
                o.Trim = (float)ChannelCurves.Trim(trim.Value);
                o.Fader = previewing ? 0f : (float)ChannelCurves.UpFader(up.Value);   // a song that is only previewed is never on the master
                o.Cue = cuedDecks.Contains(deck);
                float peak = o.TakePeak();
                meter.Value = Math.Clamp(ChannelCurves.Dbfs(peak) + 60, 0, 60);
                long songFrame = s!.SongFrame;
                IReadOnlyList<(string Name, int Bar)> marks = info() is { } here ? [.. here.Sections.Select(x => (x.Name, x.FirstBar))] : [];
                foreach (DeckWaveView v in new[] { grid, stacked[deck] })
                {
                    v.Push(songFrame, peak);
                    v.Show(s.Grid, songFrame, marks);
                }
            }
            else
            {
                meter.Value = 0;
            }

            if (s is not null && s.KeyLocked != (lockButton.IsChecked == true)) s.KeyLocked = lockButton.IsChecked == true;
            phase.Text = s is { Output: not null } && otherSet() is { Output: not null } t
                ? $"PHASE {Beatmatch.Phase(t.Grid.BeatOf(t.Heard()), s.Grid.BeatOf(s.Heard())):+0.00;-0.00;0.00} beat · speed {s.Speed:0.000}x"
                : string.Empty;
            string sig = info() is { } i ? i.Path + "|" + string.Join(",", i.Sections.Select(x => x.FirstBar)) : string.Empty;
            if (sig == shownCues) return;
            shownCues = sig;
            cues.Children.Clear();
            if (info() is not { } song) return;
            foreach (HotCue hot in DeckCues.FromSections(song.Sections.Select(x => (x.Name, x.FirstBar))))
            {
                Button b = DeckButton($"{hot.Name} · {hot.Bar}", $"Deck {deck} hot cue {hot.Name}");
                int bar = hot.Bar;
                b.Click += (_, _) => HotCueTo(deck, bar);
                cues.Children.Add(b);
            }
        });
        return box;
    }

    // a hot cue: on the next song it sets the bar it comes in on (the cue bar); jumping a deck that plays needs a live seek of the whole set and is not built yet
    private void HotCueTo(string deck, int bar)
    {
        if (deck == "B" && runner?.BStarted != true)
        {
            cueBox.Text = bar.ToString(CultureInfo.InvariantCulture);
            return;
        }

        PerformanceSet? playing = deck == "A" ? setA : setB;
        if (playing is not null) _ = playing.JumpAsync(bar);   // a deck that plays jumps on its next bar line, without a gap
    }

    // the CUE of a deck: the headphones (the device of the settings) get the deck before its up-fader; the next song that has not started is started for them only
    private async Task CueDeckAsync(string deck, PerformanceSet? set, ToggleButton button)
    {
        bool on = button.IsChecked == true;
        if (on)
        {
            headphones ??= new CueOutput(StudioAudioOutput.Shared.Cue);
            StudioSettings saved = StudioSettings.Load(StudioSettings.DefaultPath);
            if (headphones.Open(saved.Playback.CueDeviceId, saved.Playback.OutputDeviceId) is { } why)
            {
                button.IsChecked = false;
                loadB.Text = "Headphone cue: " + why;
                return;
            }

            cuedDecks.Add(deck);
        }
        else
        {
            cuedDecks.Remove(deck);
        }

        StudioAudioOutput.Shared.Cue.Listening = cuedDecks.Count > 0;
        if (deck != "B" || set is null || runner?.BStarted == true) return;
        foreach (string lane in set.LaneNames) set.SetLaneGain(lane, on ? 1 : 0);   // the preview hears the whole song; the transition sets the lanes again
        if (on && set.Output is null && last?.SetA is { } a)
        {
            (int device, _) = StudioAudioOutput.Shared.ProbeFormat();
            long line = a.LineOfBar((int)(a.Grid.BeatOf(a.Heard()) / Math.Max(1, a.Grid.BeatsPerBar)) + 2);
            double speed = DeckSync.Of(last?.InfoA.Tempo ?? 0, infoB?.Tempo ?? 0, 1, phraseBars).Speed;
            if (device > 0) await set.StartOnLineAsync(line, speed);   // in time with A from its next bar, heard in the headphones only (its up-fader is held at 0)
        }
    }

    private static void Nudge(Button button, Func<PerformanceSet?> set, Slider tempo, int way)
    {
        button.PreviewMouseLeftButtonDown += (_, _) => set()?.SetSpeed(Beatmatch.Nudged(Beatmatch.SpeedOf(tempo.Value), way));
        button.PreviewMouseLeftButtonUp += (_, _) => set()?.SetSpeed(Beatmatch.SpeedOf(tempo.Value));
        button.LostMouseCapture += (_, _) => set()?.SetSpeed(Beatmatch.SpeedOf(tempo.Value));
    }

    private static ToggleButton DeckToggle(string text, string name)
    {
        ToggleButton b = new() { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        Paint(b);
        Named(b, name);
        return b;
    }

    private static Button DeckButton(string text, string name)
    {
        Button b = new() { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        Paint(b);
        Named(b, name);
        return b;
    }

    private static void Paint(Control c)
    {
        c.Foreground = PerformancePalette.Text;
        c.Background = PerformancePalette.Chrome;
        c.BorderBrush = PerformancePalette.Line;
    }

    private static Slider DeckSlider(double min, double max, double value, string name)
    {
        Slider s = new() { Minimum = min, Maximum = max, Value = value, Margin = new Thickness(4, 0, 4, 0) };
        Named(s, name);
        return s;
    }

    private static StackPanel Labelled(string label, UIElement control)
    {
        StackPanel cell = new();
        cell.Children.Add(new TextBlock { Text = label, Foreground = PerformancePalette.Muted, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        cell.Children.Add(control);
        return cell;
    }

    private UIElement DeckCardA()
    {
        StackPanel inner = new() { Margin = new Thickness(22, 18, 22, 18) };
        inner.Children.Add(captionA);
        inner.Children.Add(titleA);
        inner.Children.Add(lineA);
        inner.Children.Add(waveA);
        inner.Children.Add(sectionsA);
        inner.Children.Add(lanesA);
        inner.Children.Add(new Border { Height = 12 });
        inner.Children.Add(Strip("A", () => setA?.Mixer));
        inner.Children.Add(DeckControls("A", () => setA, () => last?.InfoA, () => setB, () => infoB));
        inner.Children.Add(wheelA);
        return Card(inner, 0xFF4FB8, false);
    }

    private UIElement DeckCardB()
    {
        StackPanel pick = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        pick.Children.Add(songs);
        pick.Children.Add(cue);
        StackPanel inner = new() { Margin = new Thickness(22, 18, 22, 18) };
        inner.Children.Add(captionB);
        inner.Children.Add(pick);
        inner.Children.Add(titleB);
        inner.Children.Add(lineB);
        inner.Children.Add(waveB);
        inner.Children.Add(sectionsB);
        inner.Children.Add(lanesB);
        inner.Children.Add(Caption("LAYOUT PRESET", PerformancePalette.Muted));
        inner.Children.Add(presets);
        inner.Children.Add(Prepared());
        inner.Children.Add(loadB);
        StackPanel cueRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        cueRow.Children.Add(new TextBlock
        {
            Text = "CUE BAR (B starts from this bar of its song)",
            Foreground = PerformancePalette.Muted,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
        });
        cueRow.Children.Add(cueBox);
        inner.Children.Add(cueRow);
        inner.Children.Add(Strip("B", () => setB?.Mixer));
        inner.Children.Add(DeckControls("B", () => setB, () => infoB, () => setA, () => last?.InfoA));
        inner.Children.Add(wheelB);
        return Card(inner, 0x2DE2FF, true);
    }

    private UIElement Middle()
    {
        StackPanel column = new() { Margin = new Thickness(14, 0, 14, 0) };
        StackPanel sync = new();
        DockPanel syncHead = new();
        syncHead.Children.Add(syncLocked);
        syncHead.Children.Add(syncTempo);
        sync.Children.Add(Caption("SYNC", PerformancePalette.Muted));
        sync.Children.Add(syncHead);
        sync.Children.Add(syncText);
        column.Children.Add(Panel(sync));
        UniformGrid grid = new() { Columns = 2 };
        foreach (TransitionKind k in new[] { TransitionKind.Cut, TransitionKind.Fade, TransitionKind.Merge, TransitionKind.Echo })
        {
            TransitionKind captured = k;
            ToggleButton b = new()
            {
                Content = TransitionPlan.NameOf(k),
                Padding = new Thickness(8, 8, 8, 8),
                Margin = new Thickness(0, 0, 8, 8),
                IsChecked = k == kind,
                Foreground = PerformancePalette.Text,
                Background = PerformancePalette.Chrome,
                BorderBrush = PerformancePalette.Line
            };
            Named(b, "Transition " + TransitionPlan.NameOf(k));
            b.Click += (_, _) => ChooseKind(captured);
            kinds[k] = b;
            grid.Children.Add(b);
        }

        StackPanel transition = new();
        transition.Children.Add(Caption("TRANSITION", PerformancePalette.Muted));
        transition.Children.Add(grid);
        column.Children.Add(Panel(transition));
        StackPanel merge = new();
        merge.Children.Add(mergeCaption);
        merge.Children.Add(mergePlan);
        column.Children.Add(Panel(merge));
        StackPanel align = new();   // PF20: both decks stacked, each around its own playhead, so the downbeats show whether they line up
        align.Children.Add(Caption("BEAT ALIGN (A over B)", PerformancePalette.Muted));
        align.Children.Add(stacked["A"]);
        align.Children.Add(stacked["B"]);
        column.Children.Add(Panel(align));
        StackPanel cross = new();
        cross.Children.Add(Caption("CROSSFADER", PerformancePalette.Muted));
        cross.Children.Add(fader);
        ComboBox curves = new() { Margin = new Thickness(0, 4, 0, 0) };   // PF16: the curve of the crossfader
        curves.Items.Add("Smooth (equal power)");
        curves.Items.Add("Sharp (cut)");
        curves.SelectedIndex = 0;
        Named(curves, "Crossfader curve");
        curves.SelectionChanged += (_, _) =>
        {
            curve = curves.SelectedIndex == 1 ? CrossfaderCurve.Sharp : CrossfaderCurve.Smooth;
            if (runner is { } r) r.Curve = curve;
        };
        cross.Children.Add(curves);
        cross.Children.Add(new TextBlock
        {
            Text = "Hand on the fader overrides the plan; let go and the plan goes on.",
            Foreground = PerformancePalette.Muted,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11
        });
        column.Children.Add(Panel(cross));
        StackPanel phones = new();   // PF15: what the headphones hear: the cued decks and the master, and how loud
        phones.Children.Add(Caption("HEADPHONES (CUE)", PerformancePalette.Muted));
        Slider blend = DeckSlider(0, 1, 0, "Cue blend");
        Slider level = DeckSlider(0, 1, 0.8, "Cue level");
        blend.ValueChanged += (_, e) => StudioAudioOutput.Shared.Cue.Blend = (float)e.NewValue;
        level.ValueChanged += (_, e) => StudioAudioOutput.Shared.Cue.Level = (float)e.NewValue;
        UniformGrid phoneRow = new() { Columns = 2 };
        phoneRow.Children.Add(Labelled("CUE  ·  MASTER", blend));
        phoneRow.Children.Add(Labelled("LEVEL", level));
        phones.Children.Add(phoneRow);
        column.Children.Add(Panel(phones));
        start.Foreground = Brushes.White;
        start.Background = PerformancePalette.Accent;
        start.BorderBrush = PerformancePalette.Pink;
        column.Children.Add(start);
        return column;
    }

    private void ChooseKind(TransitionKind next)
    {
        kind = next;
        foreach ((TransitionKind k, ToggleButton b) in kinds) b.IsChecked = k == next;
        ShowMerge();
    }

    // the rows of the merge plan: per role the part of the transition it takes over in (pink is deck A still, cyan is deck B)
    private void ShowMerge()
    {
        mergePlan.Children.Clear();
        mergeDone.Clear();
        foreach ((PerformanceRole role, double from, double to) in DeckTransitions.MergePlan())
        {
            Grid row = new() { Margin = new Thickness(0, 0, 0, 5), Height = 14 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = PerformanceRoles.NameOf(role).ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Grid bar = new();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, from), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, to - from), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - to), GridUnitType.Star) });
            bar.Children.Add(new Border { Background = PerformancePalette.Pink, CornerRadius = new CornerRadius(3, 0, 0, 3) });
            Border swap = new() { Background = PerformancePalette.Violet, ToolTip = to == from ? "swapped at one bar" : "crossfade" };
            Grid.SetColumn(swap, 1);
            bar.Children.Add(swap);
            Border into = new() { Background = PerformancePalette.Cyan, CornerRadius = new CornerRadius(0, 3, 3, 0) };
            Grid.SetColumn(into, 2);
            bar.Children.Add(into);
            // what has passed is lit: a white veil over the part of the row the transition has gone through
            Grid veil = new() { IsHitTestVisible = false };
            ColumnDefinition passed = new() { Width = new GridLength(0.0001, GridUnitType.Star) };
            veil.ColumnDefinitions.Add(passed);
            veil.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            veil.Children.Add(new Border { Background = PerformancePalette.Solid(0xFFFFFF, 90), BorderBrush = Brushes.White, BorderThickness = new Thickness(0, 0, 2, 0) });
            mergeDone.Add(passed);
            Grid both = new();
            both.Children.Add(bar);
            both.Children.Add(veil);
            Grid.SetColumn(both, 1);
            row.Children.Add(both);
            mergePlan.Children.Add(row);
        }

        mergePlan.Children.Add(new TextBlock
        {
            Text = "Lane by lane, B takes over: lead first, then bass, drums last. Never two basses at once.",
            Foreground = PerformancePalette.Muted,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0)
        });
    }

    private void ShowPresets()
    {
        presets.Children.Clear();
        foreach (DeckPreset p in DeckPresets.All(saved.Keys))
        {
            string name = p.Name;
            ToggleButton b = new()
            {
                Content = p.Built ? name : "My preset: " + name,
                IsChecked = name == preset,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Foreground = PerformancePalette.Text,
                Background = PerformancePalette.Chrome,
                BorderBrush = PerformancePalette.Line
            };
            Named(b, "Preset " + name);
            b.Click += async (_, _) =>
            {
                preset = name;
                ShowPresets();
                await MakeDeckBAsync();
            };
            presets.Children.Add(b);
        }

        Button save = new()
        {
            Content = "+ save",
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Foreground = PerformancePalette.Text,
            Background = PerformancePalette.Chrome,
            BorderBrush = PerformancePalette.Line
        };
        Named(save, "Save preset");
        save.Click += (_, _) => SavePreset();
        presets.Children.Add(save);
    }

    // + save: the layout of deck B as a preset of the person (named after the song); applied to another song it keeps the clips that song has
    private void SavePreset()
    {
        if (planB is not { } plan || infoB is not { } info)
        {
            loadB.Text = "Cue a song first: its layout is what is saved.";
            return;
        }

        (IReadOnlyDictionary<string, PerformanceLayout>? next, string? reason) = DeckPresets.With(saved, info.Title, plan.Layout);
        if (next is null)
        {
            loadB.Text = reason ?? "The preset could not be saved.";
            return;
        }

        string? why = host.SavePresets(next);
        if (why is not null)
        {
            loadB.Text = why;
            return;
        }

        saved = next;
        loadB.Text = $"Saved the layout as \"{info.Title}\".";
        ShowPresets();
    }

    private void ShowIdle()
    {
        titleB.Text = "No song cued";
        lineB.Text = "Choose a song of the project and press Cue deck B.";
        sectionsB.Children.Clear();
        sectionsB.Tag = null;   // the chips are made again the next time a song is shown
        lanesB.Children.Clear();
        lanesB.Tag = null;
        loadB.Text = string.Empty;
    }

    private static void ShowSections(WrapPanel panel, DeckSongInfo info, int bar)
    {
        // built again only when the song or the section that is heard changed (this runs on every tick of the screen)
        int here = info.Sections.ToList().FindIndex(s => bar >= s.FirstBar && bar <= s.LastBar);
        string signature = info.Path + "|" + here.ToString(CultureInfo.InvariantCulture) + "|" + info.Sections.Count.ToString(CultureInfo.InvariantCulture);
        if (panel.Tag is string known && known == signature) return;
        panel.Tag = signature;
        panel.Children.Clear();
        for (int i = 0; i < info.Sections.Count; i++)
        {
            bool now = i == here;
            panel.Children.Add(Chip(info.Sections[i].Name, now ? PerformancePalette.Accent : PerformancePalette.Chrome, now ? Brushes.White : PerformancePalette.Muted));
        }
    }

    private static void ShowLanes(WrapPanel panel, PerformanceLayout layout, PerformanceSet? set)
    {
        // the same: only when a lane or the clip it plays changed
        List<(string Name, string? Clip)> shown = [];
        foreach (PerformanceLane lane in layout.Lanes)
        {
            string? clip = set?.Engine.PlayingOn(lane.Name) is { } p ? lane.Clips.FirstOrDefault(c => c.Id == p.Clip)?.Label : lane.Clips.FirstOrDefault()?.Label;
            shown.Add((lane.Name, clip));
        }

        string signature = string.Join("\u0001", shown.Select(s => s.Name + "\u0002" + s.Clip));
        if (panel.Tag is string known && known == signature) return;
        panel.Tag = signature;
        panel.Children.Clear();
        foreach ((string name, string? clip) in shown)
        {
            uint color = PerformancePalette.ColorOf(null, name);
            StackPanel text = new();
            text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 12 });
            text.Children.Add(new TextBlock { Text = clip ?? "—", Foreground = PerformancePalette.Muted, FontSize = 10.5 });
            panel.Children.Add(new Border
            {
                Width = 92,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(6),
                Background = PerformancePalette.Solid(color, 60),
                Child = text
            });
        }
    }

    private static Border Chip(string text, Brush back, Brush fore) => new()
    {
        Margin = new Thickness(0, 0, 6, 6),
        Padding = new Thickness(10, 3, 10, 3),
        CornerRadius = new CornerRadius(4),
        Background = back,
        Child = new TextBlock { Text = text, Foreground = fore, FontSize = 11 },
    };

    private static Border Card(UIElement inner, uint color, bool dashed)
    {
        Grid frame = new();
        System.Windows.Shapes.Rectangle edge = new() { RadiusX = 14, RadiusY = 14, Stroke = PerformancePalette.Solid(color), StrokeThickness = 2, IsHitTestVisible = false };
        if (dashed) edge.StrokeDashArray = [4, 3];
        foreach (System.Windows.Shapes.Rectangle ring in PerformanceGlow.Rings(color, 14, !dashed)) frame.Children.Add(ring);
        frame.Children.Add(edge);
        frame.Children.Add(inner);
        return new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = PerformancePalette.Panel,
            Margin = new Thickness(0, 0, 0, 0),
            Child = frame
        };
    }

    private static Border Panel(UIElement inner) => new()
    {
        Background = PerformancePalette.Panel,
        BorderBrush = PerformancePalette.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14, 10, 14, 10),
        Margin = new Thickness(0, 0, 0, 10),
        Child = inner,
    };

    private static TextBlock Caption(string text, Brush color) => new() { Text = text, FontSize = 11, Foreground = color, Margin = new Thickness(0, 0, 0, 6) };

    private void Place(UIElement e, int column)
    {
        SetColumn(e, column);
        Children.Add(e);
    }

    private static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static void Named(DependencyObject element, string name) => AutomationProperties.SetName(element, name);
}
