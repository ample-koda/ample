namespace Ample.Stairway.Performance;

/// <summary>The clock arithmetic of two songs on one output (PF10): how many frames of the mix clock a bar lasts for a set that plays at another speed.</summary>
public static class DeckClock
{
    /// <summary>The frames of the mix clock (the device's) one bar of a set lasts.</summary>
    /// <param name="framesPerBar">The frames of a bar at the song's rate.</param>
    /// <param name="songRate">The song's rate.</param>
    /// <param name="deviceRate">The device's rate (0 when it is not known: the song's).</param>
    /// <param name="speed">How much faster than its own tempo the set plays.</param>
    /// <returns>The frames.</returns>
    public static long BarDeviceFrames(long framesPerBar, int songRate, int deviceRate, double speed)
    {
        double device = deviceRate > 0 ? deviceRate : songRate;
        return (long)Math.Round(framesPerBar * device / Math.Max(1, songRate) / Math.Clamp(speed, 0.5, 2));
    }
}

/// <summary>
/// The two songs of the song decks and the transition between them (PF9 to PF11). Deck A is the set that plays; deck B is a cued set that is only made ready. A transition starts B on a bar line
/// of A (one bar early, because B's first scene comes in on its second bar), then every tick sets the gain of every lane of both sets from the plan; a hand on the crossfader sets them aside (it
/// always wins) and the plan goes on when the hand lets go. Every start lands on one frame of the mix clock (<see cref="PerformanceSet.StartOnLineAsync"/>).
/// </summary>
public sealed class DeckRunner
{
    private readonly PerformanceSet a;
    private readonly PerformanceSet b;
    private readonly IReadOnlyList<SceneEntry> opening;
    private readonly IReadOnlyList<SceneEntry>? drop;
    private bool dropLaunched;
    private TransitionPlan? plan;
    private bool started;

    /// <summary>Initializes a new instance of the <see cref="DeckRunner"/> class.</summary>
    /// <param name="deckA">The set that plays.</param>
    /// <param name="deckB">The cued set (made ready, not started).</param>
    /// <param name="firstEntries">What B launches when it starts (<see cref="DeckPresets.OpeningEntries"/>).</param>
    /// <param name="dropEntries">The scene of B that is its drop: it is launched one bar before the transition ends, so it lands on the bar
    /// the transition ends on (the end of the phrase of A), or null.</param>
    public DeckRunner(PerformanceSet deckA, PerformanceSet deckB, IReadOnlyList<SceneEntry> firstEntries, IReadOnlyList<SceneEntry>? dropEntries = null)
    {
        drop = dropEntries;
        a = deckA ?? throw new ArgumentNullException(nameof(deckA));
        b = deckB ?? throw new ArgumentNullException(nameof(deckB));
        a.Mixer.EchoFrames = (int)(a.Grid.FramesPerBar / Math.Max(1, a.Grid.BeatsPerBar) * 0.75);   // a dotted eighth: the echo of the last bar
        opening = firstEntries ?? [];
        foreach (string lane in b.LaneNames) b.SetLaneGain(lane, 0);   // B is silent until the transition says otherwise
    }

    /// <summary>One line for the demo log: the progress, a gain target of B's and A's first lane, and both strips (Low, Filter, Echo, faults).</summary>
    /// <returns>The text.</returns>
    public string Diag()
    {
        double progress = Progress();
        string aLane = a.LaneNames.FirstOrDefault() ?? string.Empty, bLane = b.LaneNames.FirstOrDefault() ?? string.Empty;
        (double A, double B) g = plan is null ? (1, 0) : Gains(aLane, progress);
        return $"progress {progress:0.00} held {Held} finished {Finished} gains A {g.A:0.00} B {(started ? Gains(bLane, progress).B : 0):0.00} "
            + $"mixer A low {a.Mixer.Low:0.00} filter {a.Mixer.Filter:0.00} echo {a.Mixer.Echo:0.00} faults {a.Mixer.Faults}; "
            + $"B low {b.Mixer.Low:0.00} filter {b.Mixer.Filter:0.00} faults {b.Mixer.Faults}; "
            + $"A mid {a.Mixer.Mid:0.00} high {a.Mixer.High:0.00} jog touch {a.Jog.Touching} scratch {a.Jog.Scratching} rate {a.Jog.Rate:0.00}; "
            + $"B mid {b.Mixer.Mid:0.00} high {b.Mixer.High:0.00} jog touch {b.Jog.Touching} scratch {b.Jog.Scratching} rate {b.Jog.Rate:0.00}; "
            + $"A lanes {a.LaneReport()}; B lanes {b.LaneReport()}";
    }

    /// <summary>
    /// The first bar of A, from the asked one on, whose start line for B (one bar of B before it) still lies at least <paramref name="margin"/> frames ahead
    /// of the mix clock. A line in the past started B at once, off the bar, and when it was more than about a bar behind, B's opening scene was due on a frame
    /// that had gone by: every lane of B stayed silent for good (the frozen takeover of the DJ check, 3 of 15 runs).
    /// </summary>
    /// <param name="asked">The bar the transition was asked to start on.</param>
    /// <param name="oneBarOfB">One bar of B in frames of the device.</param>
    /// <param name="clockNow">The mix clock now.</param>
    /// <param name="margin">The time B needs to be primed and put on the output, in frames.</param>
    /// <param name="lineOfBar">The line of a bar of A on the mix clock.</param>
    /// <returns>The bar.</returns>
    public static int FirstBarAhead(int asked, long oneBarOfB, long clockNow, long margin, Func<int, long> lineOfBar)
    {
        ArgumentNullException.ThrowIfNull(lineOfBar);
        int bar = Math.Max(1, asked);
        for (int tries = 0; tries < 10_000 && lineOfBar(bar) - oneBarOfB < clockNow + margin; tries++) bar++;
        return bar;
    }

    /// <summary>Gets or sets the curve of the crossfader while a hand is on it (PF16).</summary>
    public CrossfaderCurve Curve { get; set; } = CrossfaderCurve.Smooth;

    /// <summary>Gets whether the hand is on the crossfader.</summary>
    public bool Held { get; set; }

    /// <summary>Gets or sets the place of the crossfader, 0 only A and 1 only B.</summary>
    public double Fader { get; set; }

    /// <summary>Gets the transition that runs or is planned, or null.</summary>
    public TransitionPlan? Plan => plan;

    /// <summary>Gets whether B has been started on the output.</summary>
    public bool BStarted => started;

    /// <summary>Gets whether the transition has ended (B has taken over).</summary>
    public bool Finished { get; private set; }

    /// <summary>Plans a transition: B is started so that its first scene comes in on the bar the transition starts on.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="bars">The bars it lasts.</param>
    /// <param name="startBar">The bar of A it starts on.</param>
    /// <param name="speed">How much faster than its own tempo B plays (the sync).</param>
    /// <returns>False when B could not be started.</returns>
    public async Task<bool> StartAsync(TransitionKind kind, int bars, int startBar, double speed)
    {
        if (started) return true;
        long barLine = a.LineOfBar(startBar);
        long one = DeckClock.BarDeviceFrames(b.Grid.FramesPerBar, b.Rate, a.DeviceRate, speed);
        long clockNow = Ample.Stairway.Playback.StudioAudioOutput.Shared.FramesPlayed;
        startBar = FirstBarAhead(startBar, one, clockNow, Math.Max(1, a.DeviceRate) / 2, a.LineOfBar);
        barLine = a.LineOfBar(startBar);
        plan = new TransitionPlan(kind, kind == TransitionKind.Cut ? 0 : Math.Max(1, bars), startBar);
        RenderTrace.Line($"B start: line {barLine - one} (A bar {startBar} at {barLine}, A bar 1 at {a.LineOfBar(1)}, one bar {one}), mix clock now {clockNow}");
        if (!await b.StartOnLineAsync(barLine - one, speed).ConfigureAwait(true)) return false;
        started = true;
        if (opening.Count > 0) b.Engine.LaunchScene(opening);   // lands on B's second bar: the bar line of A the transition starts on
        return true;
    }

    /// <summary>The bars since the transition started, from the heard position of A (negative before it).</summary>
    /// <returns>The progress in bars.</returns>
    public double Progress() => plan is null || a.Grid.FramesPerBar <= 0 ? -1 : (a.Heard() / (double)a.Grid.FramesPerBar) - (plan.StartBar - 1);

    /// <summary>Sets the gain of every lane of both sets for the moment (call it on the timer of the window).</summary>
    public void Tick()
    {
        if (plan is null || Finished) return;
        double progress = Progress();
        if (started && drop is not null && !dropLaunched && progress >= plan.Bars - 1)
        {
            dropLaunched = true;
            b.Engine.LaunchScene(drop);   // lands on the next bar line: the end of the transition, the end of A's phrase
        }

        foreach (string lane in a.LaneNames) a.SetLaneGain(lane, Gains(lane, progress).A);
        foreach (string lane in b.LaneNames) b.SetLaneGain(lane, started ? Gains(lane, progress).B : 0);
        (double aLow, double bLow, double aFilter, double aEcho) = DeckTransitions.MixerAt(plan.Kind, plan.Bars, progress);
        a.Mixer.Echo = aEcho;
        a.Mixer.Low = aLow;
        a.Mixer.Filter = aFilter;
        b.Mixer.Low = started ? bLow : 0;
        if (started && !Held && DeckTransitions.Done(plan.Kind, plan.Bars, progress))
        {
            Finished = true;
            a.Mixer.Low = 1;
            a.Mixer.Filter = 0;
            b.Mixer.Low = 1;
        }
    }

    /// <summary>The gains of a lane now: the plan, or the hand on the fader.</summary>
    /// <param name="lane">The lane name (its role decides when a merge takes it over).</param>
    /// <param name="progress">The bars since the transition started.</param>
    /// <returns>The gain of A and of B.</returns>
    public (double A, double B) Gains(string lane, double progress)
    {
        TransitionPlan p = plan ?? new TransitionPlan(TransitionKind.Fade, 1, int.MaxValue);
        (double A, double B) planned = DeckTransitions.GainsAt(p.Kind, p.Bars, progress, PerformanceRoles.OfLane(lane));
        return Held ? ChannelCurves.Crossfader(Fader, Curve) : planned;   // PF16: the hand on the crossfader follows the chosen curve
    }
}
