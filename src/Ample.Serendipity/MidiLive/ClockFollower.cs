namespace Ample.Serendipity.MidiLive;

/// <summary>What following a clock is doing.</summary>
public enum ClockFollowState
{
    /// <summary>The Studio has its own clock.</summary>
    Own,

    /// <summary>No clock comes in.</summary>
    NoClock,

    /// <summary>The tempo is being measured.</summary>
    Measuring,

    /// <summary>The song goes with the clock.</summary>
    Following,

    /// <summary>The clock was lost and the song goes on at the last tempo.</summary>
    Free,

    /// <summary>The song cannot play that fast or that slowly: the clock is not followed.</summary>
    OutOfRange,

    /// <summary>The Studio sends its own clock to that device: following it would be a loop.</summary>
    OwnClock,

    /// <summary>Perform plays: its decks have their own tempo.</summary>
    Perform,
}

/// <summary>What the transport has to do.</summary>
public enum ClockAct
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>Play from <see cref="ClockStep.Beat"/>.</summary>
    Play,

    /// <summary>Stop.</summary>
    Stop,

    /// <summary>Go to <see cref="ClockStep.Beat"/>.</summary>
    Seek,
}

/// <summary>What the song has to do now.</summary>
/// <param name="State">What following is doing.</param>
/// <param name="Speed">The speed of the song.</param>
/// <param name="Act">What the transport has to do.</param>
/// <param name="Beat">Where, in quarter notes.</param>
public readonly record struct ClockStep(ClockFollowState State, double Speed, ClockAct Act = ClockAct.None, double Beat = 0);

/// <summary>
/// The tempo and the place of a MIDI clock that comes in, cleaned of the jitter of its ticks: a straight line through the last two seconds of ticks gives both.
/// When the newest ticks leave that line together (a tempo change), the line starts again at them. Pure: the moments come with the messages.
/// </summary>
/// <param name="frequency">The ticks of the machine's clock in a second.</param>
internal sealed class ClockLine(double frequency)
{
    /// <summary>The clocks in a quarter note.</summary>
    public const int PerBeat = ClockOut.PerBeat;

    private const int Most = 96;
    private const int Newest = 8;
    private const double LeavesSeconds = 0.003;

    private readonly long[] times = new long[Most];
    private int count;
    private int next;
    private long number;   // of the last clock, counted from the start of the song
    private double slope;   // ticks of the machine per clock
    private double last;   // the moment of the last clock on the line

    /// <summary>Gets the moment of the last clock as it came in, or <see cref="long.MinValue"/>.</summary>
    public long LastTicks { get; private set; } = long.MinValue;

    /// <summary>Gets a value indicating whether the tempo is known: half a quarter note of clocks.</summary>
    public bool Known => count >= PerBeat / 2 && slope > 0;

    /// <summary>Gets the tempo.</summary>
    public double Bpm => slope > 0 ? 60 * frequency / (slope * PerBeat) : 0;

    /// <summary>Gives the last clock another number (a start, a song position).</summary>
    /// <param name="clock">The number of the next clock that comes.</param>
    public void Next(long clock) => number = clock - 1;

    /// <summary>A clock came in.</summary>
    /// <param name="ticks">When.</param>
    public void Tick(long ticks)
    {
        if (count > 0 && ticks - LastTicks > frequency / 2) count = 0;   // a clock that was away starts again
        LastTicks = ticks;
        number++;
        if (count >= 4 * Newest && Left(ticks)) Keep(Newest - 1);
        times[next] = ticks;
        next = (next + 1) % Most;
        count = Math.Min(count + 1, Most);
        Fit();
    }

    /// <summary>The place at a moment.</summary>
    /// <param name="ticks">The moment.</param>
    /// <returns>Quarter notes from the start of the song.</returns>
    public double BeatAt(long ticks) => (number + (slope > 0 ? (ticks - last) / slope : 0)) / PerBeat;

    // the ticks of a place back from the newest one
    private long Time(int back) => times[(next - 1 - back + (2 * Most)) % Most];

    private void Keep(int newest) => count = Math.Min(count, newest);

    // whether the newest ticks are off the line of the ones before them, all to the same side: the tempo changed, jitter goes both ways
    private bool Left(long ticks)
    {
        (double at, double step) = Line(Newest - 1, count);
        if (step <= 0) return false;
        double sum = 0;
        int side = 0;
        for (int i = 0; i < Newest; i++)
        {
            // the line gives the moment of its newest tick; the ones after it are 1, 2, ... clocks later
            double off = (i == 0 ? ticks : Time(i - 1)) - (at + (step * (Newest - i)));
            sum += off;
            side += Math.Sign(off);
        }

        return Math.Abs(side) >= Newest - 1 && Math.Abs(sum) / Newest > LeavesSeconds * frequency;
    }

    // the straight line through ticks: the moment of the newest of them, and the time per clock
    private (double Newest, double Step) Line(int skip, int to)
    {
        int n = to - skip;
        if (n < 2) return (n == 1 ? Time(skip) : 0, 0);
        long zero = Time(skip);
        double sumY = 0, sumXy = 0, middle = (n - 1) / 2.0;
        for (int i = 0; i < n; i++)
        {
            double y = Time(skip + i) - zero;
            sumY += y;
            sumXy += (middle - i) * y;
        }

        double step = sumXy / (n * (((double)n * n) - 1) / 12);
        return (zero + (sumY / n) + (step * middle), step);
    }

    private void Fit()
    {
        (last, double step) = Line(0, count);
        if (step > 0) slope = step;
        else last = LastTicks;
    }
}

/// <summary>
/// Follows a MIDI clock with the song: the tempo of the clock over that of the song is the speed, and a small part more or less brings the song to the place of
/// the clock. Start, continue, stop and the song position are acts of the transport. A clock that is lost for half a second stops the song or lets it run on.
/// Pure: messages with their moments go in, <see cref="Step"/> says what the song has to do.
/// </summary>
/// <param name="frequency">The ticks of the machine's clock in a second.</param>
public sealed class ClockFollower(double frequency)
{
    /// <summary>The most the speed changes in a second.</summary>
    public const double MostChangePerSecond = 0.5;

    /// <summary>The most the speed is off the tempo to reach the place of the clock.</summary>
    public const double MostCorrection = 0.05;

    /// <summary>The seconds in which most of a difference in place is made up.</summary>
    public const double PlaceSeconds = 1.5;

    /// <summary>A difference over this many seconds is jumped and not made up.</summary>
    public const double JumpSeconds = 0.25;

    private const double RestSeconds = 3;   // a jump needs time before its result counts
    private const int MostJumps = 3;

    private readonly ClockLine line = new(frequency);
    private readonly MidiSongClock song = new(frequency);
    private bool running;
    private long from;   // the clock a start or a continue begins at
    private ClockAct act;
    private double actBeat;
    private double speed = 1;
    private long stepped = long.MinValue;
    private long jumped = long.MinValue;
    private int jumps;
    private double lead;   // how much later than asked the song came in after the last jump
    private bool lost;

    /// <summary>Gets or sets a value indicating whether the song goes on at the last tempo when the clock is lost; otherwise it stops.</summary>
    public bool RunsOn { get; set; }

    /// <summary>Gets the tempo of the clock, or null while it is not known.</summary>
    public double? Bpm => line.Known ? line.Bpm : null;

    /// <summary>A message of the clock's port.</summary>
    /// <param name="kind">What it is; anything but the clock, start, continue, stop and the song position does nothing.</param>
    /// <param name="value">The song position in sixteenth notes.</param>
    /// <param name="ticks">When it came in.</param>
    public void Hear(LiveMidiKind kind, int value, long ticks)
    {
        switch (kind)
        {
            case LiveMidiKind.Clock:
                line.Tick(ticks);
                lost = false;
                break;
            case LiveMidiKind.Start:
                from = 0;
                Begin();
                break;
            case LiveMidiKind.Continue:
                Begin();
                break;
            case LiveMidiKind.Stop:
                if (running) from = Math.Max(0, (long)Math.Round(line.BeatAt(ticks) * ClockLine.PerBeat));
                running = false;
                Ask(ClockAct.Stop, 0);
                break;
            case LiveMidiKind.SongPosition:
                from = Math.Clamp(value, 0, ClockOut.LastPosition) * (long)(ClockLine.PerBeat / 4);
                if (!running) break;
                line.Next(from);
                Ask(ClockAct.Seek, Beat(from));
                break;
        }
    }

    /// <summary>What the song has to do now; called some tens of times a second.</summary>
    /// <param name="now">Now.</param>
    /// <param name="playing">Whether the song plays.</param>
    /// <param name="heard">The place of the song that is heard, in quarter notes.</param>
    /// <param name="songBpm">The tempo the song is written in.</param>
    /// <param name="loop">The loop the song plays, in quarter notes, or null.</param>
    /// <returns>The step.</returns>
    public ClockStep Step(long now, bool playing, double heard, double songBpm, (double From, double To)? loop = null)
    {
        double seconds = stepped == long.MinValue ? 0 : Math.Clamp((now - stepped) / frequency, 0, 0.2);
        stepped = now;
        song.Observe(playing, heard, songBpm * speed, now);
        if (line.LastTicks == long.MinValue) return Taken(ClockFollowState.NoClock, speed);
        if (now - line.LastTicks > frequency / 2) return Lost(playing);
        if (!line.Known) return Taken(ClockFollowState.Measuring, speed);
        double ratio = songBpm > 0 ? line.Bpm / songBpm : 0;
        if (ratio is < SongSpeed.Slowest or > SongSpeed.Fastest)
        {
            speed = 1;
            if (act == ClockAct.Seek) act = ClockAct.None;   // start and stop of the device still count; its tempo and its place do not
            return Taken(ClockFollowState.OutOfRange, 1);
        }

        double wanted = ratio;
        if (running && playing)
        {
            double off = Off(now, loop) * 60 / line.Bpm;   // seconds the song is behind the clock
            if (Math.Abs(off) > JumpSeconds && act == ClockAct.None) Jump(now, off);
            else if (Math.Abs(off) < JumpSeconds / 5) jumps = 0;   // it is there: a later jump may be tried again
            wanted = ratio * (1 + Math.Clamp(off / PlaceSeconds, -MostCorrection, MostCorrection));
        }

        double most = MostChangePerSecond * seconds;
        double next = playing ? speed + Math.Clamp(wanted - speed, -most, most) : ratio;
        speed = Math.Clamp(next, SongSpeed.Slowest, SongSpeed.Fastest);
        return Taken(ClockFollowState.Following, speed);
    }

    private static double Beat(long clock) => clock / (double)ClockLine.PerBeat;

    private void Begin()
    {
        running = true;
        line.Next(from);
        jumps = 0;
        jumped = long.MinValue;
        Ask(ClockAct.Play, Beat(from));
    }

    private void Ask(ClockAct what, double beat) => (act, actBeat) = (what, beat);

    private ClockStep Taken(ClockFollowState state, double at)
    {
        ClockStep step = new(state, at, act, actBeat);
        act = ClockAct.None;
        return step;
    }

    // how far the song is behind the clock, in quarter notes; in a loop to the nearest lap
    private double Off(long now, (double From, double To)? loop)
    {
        double off = line.BeatAt(now) - song.Place.At(now);
        double length = loop is { } l ? l.To - l.From : 0;
        return length > 0 ? off - (Math.Round(off / length) * length) : off;
    }

    // the song is somewhere else (it started late, somebody moved it): to the clock, as much further as the last jump came late; not again and again
    private void Jump(long now, double off)
    {
        bool rested = jumped == long.MinValue || now - jumped > RestSeconds * frequency;
        if (!rested || jumps >= MostJumps) return;
        if (jumps > 0) lead = Math.Clamp(lead + off, 0, 2);
        jumps++;
        jumped = now;
        Ask(ClockAct.Seek, Math.Max(0, line.BeatAt(now) + (lead * line.Bpm / 60)));
    }

    private ClockStep Lost(bool playing)
    {
        if (RunsOn) return Taken(playing ? ClockFollowState.Free : ClockFollowState.NoClock, speed);
        if (!lost && running && playing) Ask(ClockAct.Stop, 0);
        if (!lost && running) from = 0;
        lost = true;
        running = false;
        return Taken(ClockFollowState.NoClock, speed);
    }
}

/// <summary>What following a clock needs of the Studio.</summary>
public sealed record ClockFollowHooks
{
    /// <summary>Gets the transport.</summary>
    public required IStudioTransport Transport { get; init; }

    /// <summary>Gets the place that is heard, below 0 while a song that just started is not heard yet.</summary>
    public required Func<double> HeardBeats { get; init; }

    /// <summary>Gets the loop the song plays, in quarter notes, or null.</summary>
    public Func<(double From, double To)?> Loop { get; init; } = () => null;

    /// <summary>Gets the ports the Studio sends its clock to.</summary>
    public Func<IReadOnlyList<string>> ClockOutPorts { get; init; } = () => [];

    /// <summary>Gets whether a Perform set plays on the grid of the song.</summary>
    public Func<bool> Performs { get; init; } = () => false;
}

/// <summary>
/// The clock of the Studio: its own, or that of a device. Messages come in on the thread of the driver (<see cref="Hear"/>); the window calls
/// <see cref="Step"/> some tens of times a second. The song's text is never changed: only the speed it plays at.
/// </summary>
public sealed class ClockFollow
{
    private readonly ClockFollowHooks hooks;
    private readonly SongSpeed songSpeed;
    private readonly Func<long> clock;
    private readonly double frequency;
    private readonly LiveEventRing ring = new();
    private readonly List<RoutedMidi> heard = [];
    private ClockFollower follower;
    private volatile string port = string.Empty;
    private bool runsOn;

    /// <summary>Initializes a new instance of the <see cref="ClockFollow"/> class.</summary>
    /// <param name="hooks">The Studio.</param>
    public ClockFollow(ClockFollowHooks hooks)
        : this(hooks, SongSpeed.Shared, System.Diagnostics.Stopwatch.GetTimestamp, System.Diagnostics.Stopwatch.Frequency)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ClockFollow"/> class with a clock of its own (a test).</summary>
    /// <param name="hooks">The Studio.</param>
    /// <param name="songSpeed">The speed of the song.</param>
    /// <param name="clock">Gives the moment.</param>
    /// <param name="frequency">The ticks in a second.</param>
    internal ClockFollow(ClockFollowHooks hooks, SongSpeed songSpeed, Func<long> clock, double frequency)
    {
        this.hooks = hooks;
        this.songSpeed = songSpeed;
        this.clock = clock;
        this.frequency = frequency;
        follower = new ClockFollower(frequency);
    }

    /// <summary>Gets what following does.</summary>
    public ClockFollowState State { get; private set; }

    /// <summary>Gets the port that is followed, or empty for the Studio's own clock.</summary>
    public string Port => port;

    /// <summary>Gets the line for the settings and the status bar.</summary>
    public string Text { get; private set; } = "Clock: own";

    /// <summary>Chooses the clock.</summary>
    /// <param name="name">The port that is followed, or empty for the Studio's own clock.</param>
    /// <param name="goesOn">Whether the song goes on when the clock is lost; otherwise it stops.</param>
    public void Use(string name, bool goesOn)
    {
        runsOn = goesOn;
        follower.RunsOn = goesOn;
        if (port == name) return;
        port = name ?? string.Empty;
        follower = new ClockFollower(frequency) { RunsOn = goesOn };
        if (port.Length == 0) songSpeed.Release();
        else songSpeed.Follow();
        Show(port.Length == 0 ? ClockFollowState.Own : ClockFollowState.NoClock);
    }

    /// <summary>A message of a port, on the thread of the driver.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True when the clock that is followed used it: nothing else acts on it.</returns>
    public bool Hear(LiveMidiMessage message)
    {
        string own = port;
        if (own.Length == 0 || message.Port != own || message.Kind < LiveMidiKind.Clock) return false;
        ring.Add(new RoutedMidi(message, LiveTarget.None, null));
        return true;
    }

    /// <summary>Moves the song on with the clock (the window's thread, some tens of times a second).</summary>
    public void Step()
    {
        if (port.Length == 0) return;
        heard.Clear();
        ring.Drain(heard);
        if (Blocked() is { } why)
        {
            follower = new ClockFollower(frequency) { RunsOn = runsOn };
            songSpeed.Set(1);
            Show(why);
            return;
        }

        foreach (RoutedMidi m in heard) follower.Hear(m.Message.Kind, m.Message.Value, m.Message.Ticks);
        IStudioTransport transport = hooks.Transport;
        bool playing = transport.IsPlaying;
        if (transport.IsRemaking && !playing) return;   // the sound is made again: nobody stopped, and what the device asked is done when the song is back
        ClockStep step = follower.Step(clock(), playing, hooks.HeardBeats(), transport.Tempo, hooks.Loop());
        songSpeed.Set(playing || step.Act == ClockAct.Play ? step.Speed : 1);   // a song that stands still has no speed: the grid of the output does not move
        switch (step.Act)
        {
            case ClockAct.Play:
                transport.Seek(step.Beat);
                transport.Play();
                break;
            case ClockAct.Stop when playing:
                transport.Stop();
                break;
            case ClockAct.Seek when playing:
                transport.Seek(step.Beat);
                break;
        }

        Show(step.State);
    }

    // our own clock never comes back to us: not from a device we send it to, whatever that device does with it
    private ClockFollowState? Blocked()
    {
        IReadOnlyList<string> sent = hooks.ClockOutPorts();
        if (sent.Contains(port, StringComparer.Ordinal) || MidiPortNames.OutputOf(port, sent) is not null) return ClockFollowState.OwnClock;
        return hooks.Performs() ? ClockFollowState.Perform : null;
    }

    private void Show(ClockFollowState state)
    {
        State = state;
        string bpm = follower.Bpm is { } tempo ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{tempo:0.0} BPM") : string.Empty;
        Text = state switch
        {
            ClockFollowState.Own => "Clock: own",
            ClockFollowState.NoClock => $"Clock: {port}, no clock",
            ClockFollowState.Measuring => $"Clock: {port}, measuring",
            ClockFollowState.Following => $"Clock: {port}, {bpm}",
            ClockFollowState.Free => $"Clock: {port}, lost; the song goes on at the last tempo",
            ClockFollowState.OutOfRange => $"Clock: {port}, {bpm}: not followed, the song plays from half to double its tempo",
            ClockFollowState.OwnClock => $"Clock: {port} gets the clock of the Studio, so it is not followed",
            _ => $"Clock: {port}, not followed while Perform plays",
        };
    }
}
