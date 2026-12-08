using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Stairway.Performance;

/// <summary>The song decks and the stage in the Perform window (PF8 to PF11): the Pads / Song decks switch, the stage window, the recent peaks of both decks, and the hand-over when song B
/// takes over.</summary>
public sealed partial class PerformanceWindow
{
    private const int WaveLength = 160;
    private readonly List<float> waveA = [];
    private readonly List<float> waveB = [];
    private readonly ToggleButton padsTab = new() { Content = "Pads", IsChecked = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(16, 0, 0, 0) };
    private readonly ToggleButton decksTab = new() { Content = "Song decks", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(4, 0, 0, 0) };
    private readonly Button stageButton = new() { Content = "↗ Stage (F11)", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    private UIElement? padsRoot;
    private DecksView? decks;
    private StageWindow? stage;
    private int lastToGo;
    private long flashFrom = -1;
    private bool adopted;
    private DeckSongInfo? currentInfo;
    private PerformanceLayout? projectLayout;
    private PerformanceStyle? projectStyle;
    private bool decksShown;

    /// <summary>Gets the song decks (null when the host gave none).</summary>
    public DecksView? Decks => decks;

    /// <summary>Gets the stage window when it is open.</summary>
    public StageWindow? Stage => stage;

    /// <summary>Shows the song decks or the pads.</summary>
    /// <param name="songDecks">True for the song decks.</param>
    public void ShowDecks(bool songDecks)
    {
        decksShown = songDecks && decks is not null;
        padsTab.IsChecked = !decksShown;
        decksTab.IsChecked = decksShown;
        if (padsRoot is not null) padsRoot.Visibility = decksShown ? Visibility.Collapsed : Visibility.Visible;
        if (decks is not null) decks.Visibility = decksShown ? Visibility.Visible : Visibility.Collapsed;
    }

    // the content: the pads, and next to them (the same place, one at a time) the song decks
    private UIElement WithDecks(UIElement pads)
    {
        padsRoot = pads;
        foreach (ToggleButton b in new[] { padsTab, decksTab })
        {
            b.Foreground = PerformancePalette.Text;
            b.Background = PerformancePalette.Chrome;
            b.BorderBrush = PerformancePalette.Line;
        }

        HeaderButton(stageButton);
        Named(padsTab, "Pads view");
        Named(decksTab, "Song decks view");
        Named(stageButton, "Stage");
        padsTab.Click += (_, _) => ShowDecks(false);
        decksTab.Click += (_, _) => ShowDecks(true);
        stageButton.Click += (_, _) => OpenStage();
        if (host.Decks is not { } deckHost) return pads;
        decks = new DecksView(deckHost) { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 8, 16, 8) };
        decks.TakenOver += AdoptSet;
        decks.Logged += LogSet;
        Grid both = new();
        both.Children.Add(pads);
        both.Children.Add(decks);
        return both;
    }

    // the tabs and the stage button go in the bar on top
    private void AddDeckTabs(StackPanel top)
    {
        if (host.Decks is not null)
        {
            top.Children.Add(padsTab);
            top.Children.Add(decksTab);
        }

        top.Children.Add(stageButton);
    }

    /// <summary>Opens the stage (or brings it to the front): a window of its own that reads the set; F11 there makes it fullscreen, and it is dragged to another screen like any window.</summary>
    public void OpenStage()
    {
        if (stage is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }

        stage = new StageWindow();
        stage.Closed += (_, _) => stage = null;
        stage.Show();
        PaintStage();
    }

    // every tick: the peaks of both decks go on the waveforms, the decks read the set and drive a transition
    private void TickDecks(PerformanceSet? s, (int Left, int Right) peaks)
    {
        Push(waveA, Math.Max(peaks.Left, peaks.Right) / 32768f);
        (int Left, int Right)? b = decks?.SetB is { } other && decks.Runner?.BStarted == true ? other.TakePeaks() : null;
        Push(waveB, b is { } p ? Math.Max(p.Left, p.Right) / 32768f : 0);
        if (decks is not null && (currentInfo ?? host.SongInfo) is { } info) decks.Tick(new DeckView(s, info, layout, waveA, waveB));
    }

    private static void Push(List<float> list, float value)
    {
        list.Add(Math.Clamp(value, 0, 1));
        if (list.Count > WaveLength) list.RemoveRange(0, list.Count - WaveLength);
    }

    // song B took over: it is the set of the window now (its lanes, its pads); song A is let go of. What is edited from here is not kept in the project (it is the set of another song)
    private void AdoptSet(PerformanceSet taken, QuickPlan plan, DeckSongInfo info)
    {
        PerformanceSet? old = set;
        if (!adopted)
        {
            projectLayout = layout;
            projectStyle = style;
        }

        currentInfo = info;
        set = taken;
        layout = plan.Layout;
        style = plan.Style;
        adopted = true;
        selected = null;
        lastScene = null;
        old?.Dispose();
        set.Engine.LaunchOn = launchOn.SelectedIndex == 1 ? Quantize.Beat : Quantize.Bar;
        Title = "Perform: " + info.Title;
        Rebuild();
        Say($"{info.Title} plays now and stays on its deck. Its edits are not kept in the project (it is the set of another song).");
    }

    // leaving the set after song B took over: the project's own set and look come back
    private void RestoreAfterAdopt()
    {
        if (!adopted || projectLayout is null || projectStyle is null) return;
        adopted = false;
        currentInfo = null;
        layout = projectLayout;
        style = projectStyle;
        Title = "Perform: " + host.SongName;
        Rebuild();
    }

    // what the stage shows, from the state of the set
    private void PaintStage()
    {
        if (stage is not { } s) return;
        PerformanceSet? current = set;
        long frame = current?.Heard() ?? 0;
        StageSection[] sections = [];
        double progress = 0;
        int bar = current is null ? 1 : (int)(frame / current.Grid.FramesPerBar) + 1;
        if ((currentInfo ?? host.SongInfo) is { Bars: > 0 } info)
        {
            sections = [.. info.Sections.Select(x => new StageSection(x.Name, (x.FirstBar - 1) / (double)info.Bars, x.LastBar / (double)info.Bars, bar >= x.FirstBar && bar <= x.LastBar))];
            progress = Math.Clamp((frame / (double)(current?.Grid.FramesPerBar ?? 1)) / info.Bars, 0, 1);
        }

        string sceneName = lastScene is { } last && layout.Scenes.FirstOrDefault(x => x.Id == last.Scene) is { } scene ? scene.Name : string.Empty;
        (string Lane, string Clip, long At)? coming = null;
        if (current is not null)
        {
            foreach (PerformanceLane lane in layout.Lanes)
            {
                if (current.Engine.QueuedOn(lane.Name) is { } q && (coming is null || q.At < coming.Value.At)) coming = (lane.Name, q.Clip, q.At);
            }
        }

        string drop = string.Empty;
        int toGo = 0;
        if (coming is { } c && current is not null && layout.Lane(c.Lane)?.Clips.FirstOrDefault(x => x.Id == c.Clip) is { } clip)
        {
            toGo = PerformanceClock.BarsToGo(frame, c.At, current.Grid);
            drop = $"{(style.Of(c.Lane, clip.Id).Caption ?? clip.Label).ToUpperInvariant()} DROPS ON BAR {((c.At / current.Grid.FramesPerBar) + 1).ToString(CultureInfo.InvariantCulture)}";
        }

        (string nowA, string detailA, string nextA) = DeckLines('A', current, frame);
        (string nowB, string detailB, string nextB) = DeckLines('B', current, frame);
        if (decks?.Runner is { BStarted: true, Plan: { } plan } runner && decks.InfoB is { } cued && (currentInfo ?? host.SongInfo) is { } playing)
        {
            // a change of song: the stage counts the bars of the merge down and names both songs
            double mergeAt = runner.Progress();
            toGo = mergeAt < 0 ? (int)Math.Ceiling(-mergeAt) : Math.Max(0, (int)Math.Ceiling(plan.Bars - mergeAt));
            drop = mergeAt < 0 ? $"{cued.Title.ToUpperInvariant()} COMES IN ON BAR {plan.StartBar.ToString(CultureInfo.InvariantCulture)}"
                : $"MERGE BY LANES \u00B7 {Math.Min(plan.Bars, (int)mergeAt + 1).ToString(CultureInfo.InvariantCulture)} OF {plan.Bars.ToString(CultureInfo.InvariantCulture)}";
            nowA = playing.Title;
            detailA = "lead first, then the bass on one bar, drums last";
            nowB = cued.Title;
            detailB = mergeAt < 0 ? "cued" : "taking over lane by lane";
            nextB = mergeAt < 0 ? "QUEUED \u00B7 comes in on bar " + plan.StartBar.ToString(CultureInfo.InvariantCulture) : "ON THE WAY IN";
            nextA = string.Empty;
        }

        if (StagePulse.IsDrop(lastToGo, toGo)) flashFrom = Environment.TickCount64;
        lastToGo = toGo;
        s.Show(new StageState
        {
            Pulse = current is null ? 0 : StagePulse.Kick(frame, current.Grid),
            Flash = StagePulse.Flash(flashFrom < 0 ? -1 : (Environment.TickCount64 - flashFrom) / 1000.0),
            Title = host.SongName.Replace(".amplet", string.Empty, StringComparison.OrdinalIgnoreCase),
            Scene = sceneName,
            DeckA = nowA,
            DeckADetail = detailA,
            NextOnA = nextA,
            DeckB = nowB,
            DeckBDetail = detailB,
            QueuedB = nextB,
            Clock = current is null ? "1.1" : PerformanceClock.Text(frame, current.Grid),
            ClockNote = ClockNote(current),
            Dots = current is null ? [] : PerformanceClock.Dots(frame, current.Grid),
            BarsToGo = toGo,
            Drop = drop,
            Crossfader = crossfader.Value,
            WaveA = waveA,
            WaveB = waveB,
            Sections = sections,
            Progress = progress,
            Level = (PerformanceClock.Fill(levelLeft), PerformanceClock.Fill(levelRight)),
        });
    }

    // deck A (and the lanes on no deck) or deck B of the single set: what plays, which lanes, and what comes next with its bar
    private (string Now, string Detail, string Next) DeckLines(char deck, PerformanceSet? current, long frame)
    {
        List<string> names = [], lanes = [];
        string next = string.Empty;
        foreach (PerformanceLane lane in layout.Lanes)
        {
            bool onDeck = layout.Decks.TryGetValue(lane.Name, out char d) ? d == deck : deck == 'A';
            if (!onDeck || current is null) continue;
            if (current.Engine.PlayingOn(lane.Name) is { } p && lane.Clips.FirstOrDefault(c => c.Id == p.Clip) is { } playing)
            {
                names.Add(style.Of(lane.Name, playing.Id).Caption ?? playing.Label);
                lanes.Add(lane.Name);
            }

            if (next.Length == 0 && current.Engine.QueuedOn(lane.Name) is { } q && lane.Clips.FirstOrDefault(c => c.Id == q.Clip) is { } queued)
            {
                string bar = ((q.At / current.Grid.FramesPerBar) + 1).ToString(CultureInfo.InvariantCulture);
                next = deck == 'A' ? $"NEXT ON A: {queued.Label} — bar {bar}" : $"QUEUED · comes in on bar {bar}";
            }
        }

        string now = names.Count == 0 ? "—" : names[0];
        return (now, string.Join(" · ", lanes), next);
    }
}
