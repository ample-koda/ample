using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The frame loop of the window while something plays (UI-LAG, the owner's rule of 2026-11-27): one subscription to <see cref="CompositionTarget.Rendering"/>, which runs at the rate of the
/// screen. The things that must be smooth (the play bar) run on every frame; the heavier data updates that Pulse and Fuse cause (board states, lights, levels, the Build Log) run together,
/// at <see cref="DataHz"/>, in one coalesced tick that takes only the newest state and has a time budget; what does not fit in the budget goes first in the next tick. Nothing here waits for
/// input and input never waits for it: a frame callback does a little, and the data tick stops at its budget. It runs only while it is on.
/// </summary>
public sealed class UiFrameLoop
{
    /// <summary>The rate of the data updates, in ticks per second (one place for the number).</summary>
    public const int DataHz = 24;

    /// <summary>The time one data tick may take before it leaves the rest for the next tick, in milliseconds.</summary>
    public const double BudgetMs = 8;

    /// <summary>The time between two data ticks.</summary>
    public static readonly TimeSpan DataInterval = TimeSpan.FromSeconds(1.0 / DataHz);

    private readonly List<Action> frame = [];
    private readonly List<Action> data = [];
    private readonly Func<long> clock;
    private TimeSpan lastData = TimeSpan.MinValue;
    private int nextData;
    private bool hooked;

    /// <summary>Initializes a new instance of the <see cref="UiFrameLoop"/> class.</summary>
    /// <param name="clock">Gives the time in ticks of a 100 ns unit; the default is the stopwatch (a test gives its own).</param>
    public UiFrameLoop(Func<long>? clock = null) => this.clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / System.Diagnostics.Stopwatch.Frequency);

    /// <summary>Gets whether the loop listens to the frames of the window.</summary>
    public bool IsOn => hooked;

    /// <summary>Gets how many data ticks ran.</summary>
    public int DataTicks { get; private set; }

    /// <summary>Gets how many data steps were left for the next tick because the budget was used.</summary>
    public int Deferred { get; private set; }

    /// <summary>Adds something that runs on every frame (keep it short: the play bar).</summary>
    /// <param name="run">What to run.</param>
    public void OnFrame(Action run) => frame.Add(run ?? throw new ArgumentNullException(nameof(run)));

    /// <summary>Adds a step of the data update (one thing that reads the newest state and draws it; the steps run in turn within the budget).</summary>
    /// <param name="step">The step.</param>
    public void OnData(Action step) => data.Add(step ?? throw new ArgumentNullException(nameof(step)));

    /// <summary>Starts listening to the frames of the screen (the UI thread).</summary>
    public void Start()
    {
        if (hooked) return;
        hooked = true;
        lastData = TimeSpan.MinValue;
        CompositionTarget.Rendering += Rendering;
    }

    /// <summary>Stops listening: nothing runs and nothing is redrawn.</summary>
    public void Stop()
    {
        if (!hooked) return;
        hooked = false;
        CompositionTarget.Rendering -= Rendering;
    }

    private void Rendering(object? sender, EventArgs e) => Frame();

    /// <summary>Runs one frame: the frame callbacks, then a data tick when the interval has passed (public so a test can drive it).</summary>
    public void Frame()
    {
        foreach (Action run in frame) run();
        TimeSpan now = TimeSpan.FromTicks(clock());
        if (lastData != TimeSpan.MinValue && now - lastData < DataInterval) return;
        // the next tick is due one interval after this one was due, not after it ran: frames come every 16.7 ms, so ticking "on the first frame after 41.7 ms" would give 20 a second, not 24
        lastData = lastData == TimeSpan.MinValue || now - lastData > DataInterval + DataInterval ? now : lastData + DataInterval;
        DataTick();
    }

    private void DataTick()
    {
        DataTicks++;
        if (data.Count == 0) return;
        long start = clock();
        int done = 0;
        // the step that did not run last time goes first: the steps take turns, none is starved
        while (done < data.Count)
        {
            data[nextData]();
            nextData = (nextData + 1) % data.Count;
            done++;
            if (done < data.Count && TimeSpan.FromTicks(clock() - start).TotalMilliseconds >= BudgetMs)
            {
                Deferred += data.Count - done;
                return;
            }
        }
    }
}

/// <summary>
/// The play clock of the window: Start and Stop as the old timer had them, but it drives the <see cref="UiFrameLoop"/> (the screen's frames) instead of a timer. With a legacy tick it is the old
/// timer again (33 ms, background priority): only for measuring the difference (AMPLE_STUDIO_UI_LEGACY=1), never the default.
/// </summary>
public sealed class PlayClock
{
    private readonly UiFrameLoop loop;
    private readonly System.Windows.Threading.DispatcherTimer? legacy;

    /// <summary>Initializes a new instance of the <see cref="PlayClock"/> class.</summary>
    /// <param name="loop">The loop.</param>
    /// <param name="legacyTick">What the old timer ran, or null for the frame loop.</param>
    public PlayClock(UiFrameLoop loop, Action? legacyTick = null)
    {
        this.loop = loop;
        if (legacyTick is null) return;
        legacy = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        legacy.Tick += (_, _) => legacyTick();
    }

    /// <summary>Gets whether the clock runs.</summary>
    public bool IsEnabled => legacy?.IsEnabled ?? loop.IsOn;

    /// <summary>Starts the frames.</summary>
    public void Start()
    {
        if (legacy is not null) legacy.Start();
        else loop.Start();
    }

    /// <summary>Stops the frames: nothing runs while nothing plays.</summary>
    public void Stop()
    {
        if (legacy is not null) legacy.Stop();
        else loop.Stop();
    }
}

/// <summary>
/// The place of the play bar between two reports of the audio clock: the output reports its position in steps of a buffer, the screen draws sixty times a second, so the bar would move in
/// jumps. This gives the last reported position plus the time that went by since, never beyond what the next report is likely to say (a cap) and never backwards.
/// </summary>
public sealed class PlayheadInterpolator
{
    /// <summary>The most the position is carried on past the last report, in seconds (a report comes every few milliseconds; a longer gap means the clock stopped).</summary>
    public const double MaxAhead = 0.1;

    private double reported = double.NaN;
    private double reportedAt;
    private double shown;

    /// <summary>Gives the position to draw now.</summary>
    /// <param name="audioSeconds">The position the audio clock reports now.</param>
    /// <param name="nowSeconds">The time now on a steady clock, in seconds.</param>
    /// <returns>The position to draw.</returns>
    public double Now(double audioSeconds, double nowSeconds)
    {
        if (double.IsNaN(reported) || Math.Abs(audioSeconds - reported) > 1e-9)
        {
            bool jumped = double.IsNaN(reported) || audioSeconds < reported - 0.001 || audioSeconds > reported + MaxAhead + 0.5;   // a seek or a loop: no carrying on
            reported = audioSeconds;
            reportedAt = nowSeconds;
            shown = jumped ? audioSeconds : Math.Max(shown, audioSeconds);
            return shown;
        }

        double carried = reported + Math.Clamp(nowSeconds - reportedAt, 0, MaxAhead);
        shown = Math.Max(shown, carried);
        return shown;
    }

    /// <summary>Forgets the place (a new song, or a stop).</summary>
    public void Reset() => reported = double.NaN;
}
