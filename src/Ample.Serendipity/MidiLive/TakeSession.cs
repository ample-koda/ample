using System.Diagnostics;
using System.Windows.Threading;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the person chose for recording (kept in the Studio's own settings).</summary>
public sealed class TakeSettings
{
    /// <summary>Gets or sets the bars that are counted before a take: 0 to 4.</summary>
    public int CountInBars { get; set; }

    /// <summary>Gets or sets a value indicating whether the metronome sounds during a take.</summary>
    public bool Metronome { get; set; }

    /// <summary>Gets or sets a value indicating whether a knob that is turned during a take becomes a curve in the song.</summary>
    public bool KnobMoves { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the song plays along.</summary>
    public bool PlaySong { get; set; }

    /// <summary>Gets or sets the bars a take without the song goes round in, a layer per lap: 0 (off) to 32.</summary>
    public int LoopBars { get; set; }

    /// <summary>Gets or sets a value indicating whether a take takes the place of the notes in its bars; otherwise it is added to them.</summary>
    public bool Replace { get; set; }

    /// <summary>Gets or sets the first bar of the song that is recorded: 0 is from the start of the take.</summary>
    public int PunchInBar { get; set; }

    /// <summary>Gets or sets the bar of the song recording stops before: 0 is to the end of the take.</summary>
    public int PunchOutBar { get; set; }

    /// <summary>Gets or sets the milliseconds added to the measured output latency: -500 to 500.</summary>
    public double LatencyOffsetMs { get; set; }

    /// <summary>Gets or sets the grid of the quantize in beats; 0 is off.</summary>
    public double Grid { get; set; }

    /// <summary>Gets or sets how far quantize goes, in percent: 0 to 100.</summary>
    public int StrengthPercent { get; set; } = 100;

    /// <summary>Gets or sets the swing of the quantize in percent of a step: 0 to 60.</summary>
    public int SwingPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether a take is written into the song without a question.</summary>
    public bool KeepAtOnce { get; set; }

    /// <summary>
    /// Gets or sets whether a kept take is connected by itself (the behaviour <c>take.connect</c>): <c>auto</c>, with the sound that was heard, <c>ask</c>, or
    /// <c>off</c>, the clip only. What holds before somebody chose is in <see cref="Workflow.Behaviours"/>.
    /// </summary>
    public string Connect { get; set; } = ConnectStart;

    /// <summary>Gets or sets a value indicating whether the person was told once what Capture does.</summary>
    public bool CaptureExplained { get; set; }

    private static string ConnectStart => Workflow.FirstValue(WorkflowRules.TakeConnect, null);

    internal const string ConnectAuto = "auto", ConnectAsk = "ask", ConnectOff = "off";

    /// <summary>What keeping a take does: with its sound, the clip only, or a question first.</summary>
    /// <param name="setting">The setting <c>take.connect</c>.</param>
    /// <param name="chosen">What the person chose for this take, or null.</param>
    /// <param name="atOnce">Whether nobody can be asked: Keep at once, Capture and the question when a song closes.</param>
    /// <returns><c>auto</c>, <c>ask</c> or <c>off</c>.</returns>
    internal static string ConnectOf(string setting, string? chosen, bool atOnce) =>
        chosen is ConnectAuto or ConnectOff ? chosen : setting == ConnectOff ? ConnectOff : setting == ConnectAsk && !atOnce ? ConnectAsk : ConnectAuto;

    /// <summary>Whether something is recorded between two bars of the song; 0 is off.</summary>
    /// <param name="from">The first bar that is recorded.</param>
    /// <param name="to">The bar recording stops before.</param>
    /// <returns>True when it is.</returns>
    public static bool PunchFits(int from, int to) => to == 0 || to > Math.Max(1, from);

    /// <summary>Holds the values to their ranges (the file is text from disk).</summary>
    public void Normalize()
    {
        CountInBars = Math.Clamp(CountInBars, 0, 4);
        LoopBars = Math.Clamp(LoopBars, 0, 32);
        PunchInBar = Math.Clamp(PunchInBar, 0, 9999);
        PunchOutBar = PunchOutBar > PunchInBar ? Math.Min(PunchOutBar, 9999) : 0;
        LatencyOffsetMs = double.IsFinite(LatencyOffsetMs) ? Math.Clamp(LatencyOffsetMs, -500, 500) : 0;
        Grid = VirtualKeys.Grids.Any(g => g.Beats == Grid) ? Grid : 0;
        StrengthPercent = Math.Clamp(StrengthPercent, 0, 100);
        SwingPercent = Math.Clamp(SwingPercent, 0, 60);
        Connect = Connect is ConnectAuto or ConnectOff or ConnectAsk ? Connect : ConnectStart;
    }
}

/// <summary>What a recording is doing.</summary>
public enum TakeState
{
    /// <summary>Nothing is recorded.</summary>
    Off,

    /// <summary>The bars before the take are counted.</summary>
    CountIn,

    /// <summary>The take starts with the first note.</summary>
    Waiting,

    /// <summary>What is played is recorded.</summary>
    Recording,
}

/// <summary>Where a recording is now, for the window.</summary>
/// <param name="State">What it does.</param>
/// <param name="Seconds">The seconds that are recorded.</param>
/// <param name="Bar">The bar, from 1.</param>
/// <param name="Beat">The beat in the bar, from 1.</param>
/// <param name="Lap">The lap of the loop, from 1; 0 without a loop.</param>
/// <param name="CountLeft">The beats of the count-in that are left.</param>
public readonly record struct TakeNow(TakeState State, double Seconds, int Bar, int Beat, int Lap, int CountLeft);

/// <summary>The beat of a count-in that sounds now.</summary>
/// <param name="Beat">The beat, from 1.</param>
/// <param name="Beats">How many there are.</param>
public readonly record struct CountInBeat(int Beat, int Beats);

/// <summary>The sound of the count-in and the metronome.</summary>
internal interface ITakeClicks
{
    /// <summary>Gets the moment beat 0 of the last start was handed to the output, or 0 when that is not known yet.</summary>
    long ZeroTicks { get; }

    /// <summary>Starts clicking.</summary>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="fromBeat">The beat it starts at (negative for a count-in).</param>
    /// <param name="untilBeat">The beat it stops at.</param>
    void Start(double tempo, double beatsPerBar, double fromBeat, double untilBeat);

    /// <summary>Gets a value indicating whether the held song is loaded and waits at its first frame.</summary>
    bool SongWaits { get; }

    /// <summary>The song that starts next waits for <see cref="CountIn"/>.</summary>
    /// <returns>False when it cannot: the song then starts by itself.</returns>
    bool HoldSong();

    /// <summary>Counts in and starts the held song on the beat after it, both on the clock of the output.</summary>
    /// <param name="tempo">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="beats">The beats that are counted.</param>
    /// <param name="firstBeat">The beat of the song it waits at.</param>
    /// <param name="goesOn">Whether the clicks go on with the song.</param>
    void CountIn(double tempo, double beatsPerBar, double beats, double firstBeat, bool goesOn);

    /// <summary>The song does not wait (any more).</summary>
    void LetSongGo();

    /// <summary>Tells where the song is, so the clicks stay with it.</summary>
    /// <param name="beat">The beat of the song that goes into the mix now.</param>
    /// <param name="ticks">The moment.</param>
    /// <param name="tempo">The tempo.</param>
    void Follow(double beat, long ticks, double tempo);

    /// <summary>Stops clicking.</summary>
    void Stop();
}

/// <summary>A take that was written into the song, with the timing it was played with.</summary>
/// <param name="Take">The take.</param>
/// <param name="Clips">What it wrote.</param>
/// <param name="Song">The song it went into; its path for a take that was read back.</param>
/// <param name="Path">The path of the song in the project, or null for a song outside it.</param>
internal sealed record KeptTake(Take Take, IReadOnlyList<WrittenClip> Clips, object Song, string? Path = null)
{
    /// <summary>Gets the curves it wrote, with what was there before.</summary>
    public IReadOnlyList<WrittenCurve> Curves { get; init; } = [];

    /// <summary>Gets a value indicating whether it is in a song.</summary>
    public bool IsWritten => Clips.Count > 0 || Curves.Count > 0;
}

/// <summary>
/// The recorder of the live keys. It hears every routed message all the time (<see cref="Hear"/>, any thread), keeps the last two minutes, and makes a take of a
/// recording: along with the song, after a count-in, or from the first note. Everything but <see cref="Hear"/> runs on the window's thread.
/// </summary>
public sealed class TakeSession : ILiveTake
{
    /// <summary>How long what was played is kept without recording.</summary>
    public const int HistorySeconds = 120;

    private const int MostMessages = 500_000;
    private const int MostHistory = 50_000;
    private const int MostSongs = 64;
    private readonly List<BroughtBlock> brought = [];
    private readonly TakeFiles files = new();

    private readonly LiveEventRing ring = new();
    private readonly List<RoutedMidi> history = [];
    private readonly List<RoutedMidi> recorded = [];
    private readonly List<RoutedMidi> before = [];   // what was played before the take: where the wheel, the pedal and the knobs stood
    private readonly List<RoutedMidi> fresh = [];
    private readonly List<KeptTake> kept = [];
    private readonly List<Take> discarded = [];
    private TakeState state;
    private long began;   // when recording started
    private CountInBeat? counted;   // the beat that was told last
    private readonly Func<long> now;
    private readonly long frequency;
    private TakeClock song;
    private TakeClock? free;
    private IStudioTransport? transport;
    private DispatcherTimer? timer;
    private TakeFrame frame = new(4, 0, false);
    private double tempo = 120;
    private long startTicks;
    private long songStarts;   // the count-in of the song ends here
    private bool holdsSong;   // the song is asked to wait for the count-in
    private double? songFrom;   // the beat the song waits at: the start of the take
    private int stretch;   // the stretch of the song the take is in: a jump ends it
    private string? project;   // the folder the kept takes are kept with, or null
    private int? jumps;   // the jumps of the person that were seen
    private bool lands;   // the person jumped and the song is on its way there
    private bool held;   // the sound was made again during the take: the song did not stop
    private bool saidLoose;
    private readonly List<(long Ticks, object? Song, TakeOrigin? Origin)> played = [];   // the songs the keys played in, each as it was at the first note; null for none
    private (string Path, TakeOrigin? Origin)? read;
    private object? playedFor;   // the song the take belongs to
    private object? songOfTake;   // the song that played when the take began
    private bool byClick;   // beat 0 is a click: its moment is known when the output began

    /// <summary>Initializes a new instance of the <see cref="TakeSession"/> class with the clock of the machine.</summary>
    public TakeSession()
        : this(Stopwatch.GetTimestamp, Stopwatch.Frequency)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TakeSession"/> class.</summary>
    /// <param name="now">Gives the moment, in the ticks the messages carry.</param>
    /// <param name="frequency">The ticks of a second.</param>
    internal TakeSession(Func<long> now, long frequency)
    {
        this.now = now;
        this.frequency = frequency;
        files.Ready += () => Changed?.Invoke();
        song = new TakeClock(frequency);
    }

    /// <summary>Raised when the state changed.</summary>
    public event Action? Changed;

    /// <summary>Raised on every beat of a count-in, and with null when it is over: the first beat of the take, or the person stopped.</summary>
    public event Action<CountInBeat?>? Counted;

    /// <summary>A line for the status bar (a take that could not be kept with the project).</summary>
    public event Action<string>? Said;

    /// <summary>Raised when a recording ended; <see cref="Pending"/> holds it until it is kept or discarded.</summary>
    internal event Action<Take?>? Finished;

    /// <summary>Gets or sets the choices of the person.</summary>
    public TakeSettings Settings { get; set; } = new();

    /// <summary>Gets or sets what gives the tempo and the beats of a bar of the song that is shown.</summary>
    public Func<(double Tempo, double BeatsPerBar)>? Meter { get; set; }

    /// <summary>Gets or sets what gives the song that is shown: a take without a playing song belongs to it.</summary>
    public Func<object?>? ShownSong { get; set; }

    /// <summary>Gets the song the take that waits was played for, or null.</summary>
    public object? PendingSong => Pending is null ? null : playedFor;

    /// <summary>Gets a value indicating whether a take is kept with a project, so it is there again at the next start.</summary>
    public bool CanStore => project is not null;

    /// <summary>Gets or sets what gives the loop the song plays, in beats, or null when it does not loop.</summary>
    public Func<(double From, double To)?>? SongLoop { get; set; }

    /// <summary>Gets or sets what gives the measured latency of the output in milliseconds.</summary>
    public Func<double>? OutputLatencyMs { get; set; }

    /// <summary>Gets or sets what gives the speed the song plays at (another one than 1 while a clock is followed).</summary>
    public Func<double> PlaySpeed { get; set; } = () => SongSpeed.Shared.Speed;

    /// <summary>
    /// Gets or sets the transport of the Studio; null records without the song. Its place is the one that goes into the mix now (<see cref="TakeTransport"/>): the
    /// latency until it is heard is taken off here.
    /// </summary>
    public IStudioTransport? Transport
    {
        get => transport;
        set
        {
            if (transport is not null) transport.Changed -= Pump;
            transport = value;
            jumps = transport?.Jumps;
            if (transport is not null) transport.Changed += Pump;
        }
    }

    /// <summary>Gets what the recorder is doing.</summary>
    public TakeState State
    {
        get => state;
        private set
        {
            if (value == TakeState.Recording && state != value) began = now();
            state = value;
        }
    }

    /// <summary>Gets where the recording is now.</summary>
    public TakeNow Progress
    {
        get
        {
            long at = now();
            if (state == TakeState.CountIn) return new TakeNow(state, 0, 0, 0, 0, Math.Max(1, (int)Math.Ceiling(CountLeft(at) - 1e-6)));
            if (state != TakeState.Recording) return new TakeNow(state, 0, 0, 0, 0, 0);
            bool withSong = frame.InSong && transport is not null;
            double beat = Math.Max(0, withSong ? transport!.PositionBeats : ClockNow().BeatAt(at)), round = frame.LoopTo - frame.LoopFrom;
            int lap = 0;
            if (round > 0)
            {
                double gone = withSong ? song.LapsAt(at) - frame.Earlier : Math.Floor(beat / round) * round;
                lap = 1 + Math.Max(0, (int)Math.Round(gone / round));
                if (!withSong) beat -= gone;
            }

            double inBar = beat % frame.BeatsPerBar;
            return new TakeNow(state, Math.Max(0, at - began) / (double)frequency, 1 + (int)(((beat - inBar) / frame.BeatsPerBar) + 1e-6), 1 + (int)inBar, lap, 0);
        }
    }

    /// <summary>Gets the beat of the count-in that sounds now, or null when nothing is counted.</summary>
    public CountInBeat? CountIn
    {
        get
        {
            if (state != TakeState.CountIn) return null;
            int beats = Math.Max(1, (int)Math.Ceiling((Settings.CountInBars * frame.BeatsPerBar) - 1e-6));
            return new CountInBeat(Math.Clamp(beats - Progress.CountLeft + 1, 1, beats), beats);
        }
    }

    /// <summary>Gets how many seconds were played in the last two minutes, from the first note to the last: what <see cref="KeepPlayed"/> makes a take of. 0 is nothing.</summary>
    public int PlayedSeconds
    {
        get
        {
            int first = history.FindIndex(IsStrike);
            if (first < 0) return 0;
            long last = history.FindLast(m => m.Message.Kind is LiveMidiKind.NoteOn or LiveMidiKind.NoteOff).Message.Ticks;
            return Math.Max(1, (int)Math.Ceiling((last - history[first].Message.Ticks) / (double)frequency));
        }
    }

    /// <summary>Gets a value indicating whether a take was asked for and has not ended.</summary>
    public bool IsOn => State != TakeState.Off;

    /// <summary>Gets how many messages were lost because nobody read them in time.</summary>
    public long Lost => ring.Lost;

    /// <summary>Gets or sets the sound of the count-in and the metronome; null is silent.</summary>
    internal ITakeClicks? Clicks { get; set; }

    /// <summary>Gets or sets the time of the day (a test gives its own).</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Gets or sets a value indicating whether the take that waits was not shown to the person yet.</summary>
    internal bool IsNew { get; set; }

    /// <summary>Gets the take that waits for a choice, or null.</summary>
    internal Take? Pending { get; private set; }

    /// <summary>Gets the takes that were written into the song, the last one last, with the timing they were played with.</summary>
    internal IReadOnlyList<KeptTake> Kept => kept;

    /// <summary>Gets the takes that were thrown away since the project opened, the last one last: they can be taken back until the Studio closes.</summary>
    internal IReadOnlyList<Take> Discarded => discarded;

    /// <summary>Gets or sets what gives the sounds of now: the own sound of the keyboard and the voices of the kit.</summary>
    internal Func<TakeSounds>? Sounds { get; set; }

    /// <summary>Gets a value indicating whether the take that waits was captured: made of what was played without recording.</summary>
    internal bool IsCaptured { get; private set; }

    /// <summary>The sounds a kept take gets, or null when only its clips are written.</summary>
    /// <param name="connect">What keeping it does (<see cref="TakeSettings.ConnectOf"/>); a question that has no answer yet shows what the sound would do.</param>
    /// <returns>The sounds.</returns>
    /// <param name="into">The song it goes into, or null for the one it was played for.</param>
    internal TakeSounds? SoundsFor(string connect, object? into = null)
    {
        if (connect == TakeSettings.ConnectOff) return null;
        TakeSounds sounds = Sounds?.Invoke() ?? new TakeSounds(0);
        string? from = into is null ? null : OtherSong(into);
        TakeOrigin? origin = Pending?.Origin ?? (from is null ? null : OriginNow(into as SongDocument));
        string? there = origin is null ? null : KeyOf(origin.Song), here = (into as SongDocument)?.Path is { } path ? KeyOf(path) : null;
        return sounds with
        {
            From = from,
            Origin = origin,
            Brought = [.. brought.Where(b => b.From == there && b.Into == here)],
            BroughtFrom = set => [.. brought.Where(b => b.From == KeyOf(set) && b.Into == here)],
            SetOrigin = path => SetOriginOf(path, into as SongDocument ?? playedFor as SongDocument),
            Files = (into ?? playedFor) is SongDocument { TakesFiles: true } gets ? (far, block) => files.Of(far, block, gets.ProjectRoot, gets.Spec) : null,
        };
    }

    /// <summary>Gets the files of instruments of another project.</summary>
    internal TakeFiles Files => files;

    /// <summary>A block that came along with a take got another name.</summary>
    /// <param name="song">The song.</param>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    internal void Renamed(SongDocument song, string from, string to)
    {
        string here = KeyOf(song.Path);
        // the old name stays too: the renaming can be undone
        List<BroughtBlock> more = [.. brought.Where(b => b.Into == here && b.Name == from).Select(b => b with { Name = to })];
        if (more.Count == 0) return;
        Remember(more);
        Store();
    }

    private void Remember(IEnumerable<BroughtBlock> blocks)
    {
        foreach (BroughtBlock block in blocks)
        {
            brought.Remove(block);
            brought.Add(block);
        }

        if (brought.Count > TakeStore.MostBrought) brought.RemoveRange(0, brought.Count - TakeStore.MostBrought);
    }

    private string KeyOf(string song)
    {
        if (project is null) return song;
        string path = System.IO.Path.GetRelativePath(project, song).Replace('\\', '/');
        return path.StartsWith("../", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(path) ? song : path;
    }

    // the song of a sound set, read again for a take that was kept from before a restart (once per song while the take is open)
    private readonly Dictionary<string, TakeOrigin> setOrigins = new(StringComparer.OrdinalIgnoreCase);

    private TakeOrigin? SetOriginOf(string path, SongDocument? song)
    {
        if (song is null) return null;
        if (setOrigins.TryGetValue(path, out TakeOrigin? known)) return known;
        TakeOrigin? origin = SoundSets.Load(path, song.ProjectRoot, song.ParseText).Set?.AsOrigin();
        if (origin is not null) setOrigins[path] = origin;   // a song that could not be read is asked for again: it can come back
        return origin;
    }

    // a take of an earlier run: its song as it is now
    private TakeOrigin? OriginNow(SongDocument? into)
    {
        if (playedFor is SongDocument open) return open.AsOrigin();
        if (playedFor is not string path || into is null) return null;
        if (read?.Path != path) read = (path, into.OriginOf(path));
        return read?.Origin;
    }

    /// <inheritdoc/>
    public void Hear(RoutedMidi routed)
    {
        if (routed.Target != LiveTarget.None) ring.Add(routed);
    }

    /// <summary>Reads what was played by itself, ten times a second (faster while a count-in runs). Called once, on the window's thread.</summary>
    public void StartPumping()
    {
        if (timer is not null) return;
        Clicks ??= new ClickPlayer();
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Pump();
        timer.Start();
    }

    /// <summary>
    /// Another project opened: its takes come back with the timing they were played with, and new ones are kept with it. A take that waits for a choice stays with the
    /// project it was played in.
    /// </summary>
    /// <param name="projectRoot">The project folder, or null when none is open.</param>
    /// <param name="mayWrite">Whether the project may be written.</param>
    public void UseProject(string? projectRoot, bool mayWrite)
    {
        if (IsOn) Stop();
        PutAside();
        kept.Clear();
        brought.Clear();
        played.Clear();   // the files of a song of another project are not here
        discarded.Clear();
        project = null;
        if (projectRoot is not null)
        {
            kept.AddRange(TakeStore.Load(projectRoot));
            brought.AddRange(TakeStore.LoadBrought(projectRoot));
            project = mayWrite ? projectRoot : null;
        }

        Changed?.Invoke();
        int left = kept.Count(k => !k.IsWritten);
        if (left > 0) Said?.Invoke(left == 1 ? "1 take is not in a song yet. It is in Takes of the Keyboard panel." : $"{left} takes are not in a song yet. They are in Takes of the Keyboard panel.");
    }

    /// <summary>The take that waits goes to the takes as one that is not in a song yet: it can be opened from there, also at the next start.</summary>
    public void PutAside()
    {
        if (Pending is not { } take) return;
        if (!kept.Exists(k => ReferenceEquals(k.Take, take))) Hold(new KeptTake(take, [], playedFor ?? TakeStore.NoSong, PathOf(playedFor ?? TakeStore.NoSong) ?? TakeStore.NoSong));
        Pending = null;
        Store();
        Changed?.Invoke();
    }

    /// <summary>A song is about to close: a take that runs for it ends.</summary>
    /// <param name="song">The song.</param>
    /// <returns>True when a take waits that was played for it: the person has to choose.</returns>
    public bool WaitsFor(object song)
    {
        if (IsOn && ReferenceEquals(playedFor, song)) Stop();
        return Pending is { } take && ReferenceEquals(playedFor, song) && WrittenBefore(take, song) is null;
    }

    /// <summary>Writes the whole take that waits into a song, with the choices of the settings: one change.</summary>
    /// <param name="into">The song.</param>
    /// <param name="bendRange">The semitones of the wheel.</param>
    /// <returns>Why not, or null.</returns>
    public string? KeepIn(SongDocument into, double bendRange)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (Pending is not { } take) return null;
        TakeChoice whole = new() { Grid = Settings.Grid, Strength = Settings.StrengthPercent / 100.0, Swing = Settings.SwingPercent };
        KeptKnobs knobs = new(TakeEdit.KeepKnobs(take, whole), CurvesBefore(take, into));
        TakeSounds? sounds = SoundsFor(TakeSettings.ConnectOf(Settings.Connect, null, atOnce: true), into);
        TakeWritten written = into.KeepTake(TakeEdit.Keep(take, whole), Settings.Replace, bendRange, WrittenBefore(take, into), sounds, knobs);
        if (written.Text is null) return written.Error ?? "The song did not take it.";
        Keep(take, written.Clips, into, written.Brought, written.Curves);
        Changed?.Invoke();
        return null;
    }

    /// <summary>Stops reading by itself (the recorder is not used any more).</summary>
    public void StopPumping()
    {
        timer?.Stop();
        timer = null;
        Clicks?.Stop();
    }

    /// <summary>Starts a take, or ends the one that runs.</summary>
    public void Toggle()
    {
        if (IsOn) Stop();
        else Start();
    }

    /// <summary>Switches the metronome.</summary>
    public void ToggleMetronome()
    {
        Settings.Metronome = !Settings.Metronome;
        if (State == TakeState.Recording)
        {
            double at = frame.InSong && transport is not null ? transport.PositionBeats : ClockNow().BeatAt(now());
            if (Settings.Metronome) StartClicks(at, double.PositiveInfinity);
            else Clicks?.Stop();
        }

        Changed?.Invoke();
    }

    /// <summary>Starts a take: with the song when it plays or when the choices say so, after the count-in, or at the first note.</summary>
    public void Start()
    {
        if (IsOn) return;
        Pump();
        Settings.Normalize();
        (tempo, double bar) = Meter?.Invoke() ?? (120, 4);
        if (!double.IsFinite(tempo) || tempo <= 0) tempo = 120;
        if (!double.IsFinite(bar) || bar <= 0) bar = 4;
        recorded.Clear();
        before.Clear();
        before.AddRange(history);
        free = null;
        KnobTape.Loose = SayLoose;
        byClick = false;
        startTicks = now();
        held = false;
        PutAside();   // a take that still waits is not lost by the next one
        playedFor = transport is { IsPlaying: true, Song: { } plays } ? plays : ShownSong?.Invoke();
        frame = new TakeFrame(bar, 0, false) { LatencyTicks = LatencyTicks() };
        double count = Settings.CountInBars * bar;
        if (transport is { IsPlaying: true })
        {
            if (lands)
            {
                frame = frame with { InSong = true };
                State = TakeState.Waiting;   // the song is on its way to another place: the take begins there
                Changed?.Invoke();
            }
            else
            {
                BeginWithSong(transport);
            }

            return;
        }

        if (transport is not null && Settings.PlaySong)
        {
            songFrom = null;
            if (count > 0 && Clicks?.HoldSong() == true)
            {
                holdsSong = true;   // the song is made first and waits; then the count-in runs up to its first frame
                StartSong();
            }
            else
            {
                songStarts = startTicks + Ticks(count);
                State = TakeState.CountIn;
                if (count > 0) StartClicks(-count, 0);
                else StartSong();
            }

            Changed?.Invoke();
            return;
        }

        if (count > 0 || Settings.Metronome || Settings.LoopBars > 0)
        {
            free = TakeClock.Fixed(frequency, startTicks + Ticks(count), 0, tempo);
            frame = frame with { LoopTo = Settings.LoopBars * bar };
            StartClicks(-count, Settings.Metronome ? double.PositiveInfinity : 0);
            byClick = true;
            State = count > 0 ? TakeState.CountIn : TakeState.Recording;
            TellCount();
            Changed?.Invoke();
            return;
        }

        State = TakeState.Waiting;
        Changed?.Invoke();
    }

    /// <summary>Ends the take. What was played waits in <see cref="Pending"/>.</summary>
    public void Stop()
    {
        if (!IsOn) return;
        Pump();
        if (IsOn) End(now());
    }

    /// <summary>Reads what was played since the last time, follows the song and moves the state on.</summary>
    public void Pump()
    {
        long at = now();
        fresh.Clear();
        ring.Drain(fresh);
        history.AddRange(fresh);
        long oldest = at - (HistorySeconds * frequency);
        int gone = history.FindIndex(m => m.Message.Ticks >= oldest);
        gone = Math.Max(gone < 0 ? history.Count : gone, history.Count - MostHistory);
        if (gone > 0) history.RemoveRange(0, gone);
        if (IsOn) recorded.AddRange(fresh);
        Remember(oldest);

        bool playing = transport is { IsPlaying: true }, remade = transport is { IsRemaking: true };
        if (transport is not null && transport.Jumps != jumps)
        {
            jumps = transport.Jumps;
            lands = true;
            if (InSongNow) End(at);   // the person went to another place: the notes until now are the take
            song.Break();
        }

        lands &= remade;   // the place is the new one as soon as nothing is being made any more
        if (InSongNow && transport!.Song is { } plays && songOfTake is not null && !ReferenceEquals(plays, songOfTake)) End(at);   // another song plays
        bool goesOn = InSongNow && jumps is not null;   // a jump and a stop are told, so another place or a gap without one is a sound that was made again
        if (playing && (holdsSong || songFrom is not null))
        {
            song.Break();   // it stands at its first frame
        }
        else if (playing)
        {
            double heardTempo = transport!.Tempo * PlaySpeed();
            song.Sample(at, transport.PositionBeats, heardTempo, Loop(), goesOn);
            if (State == TakeState.Recording && frame.InSong) Clicks?.Follow(transport.PositionBeats, at, heardTempo);
        }
        else if (goesOn && remade)
        {
            held = true;   // the clock goes on at the last tempo until the song is heard again
        }
        else
        {
            song.Break();
        }

        if (!IsOn) song.Forget(oldest);
        Advance(at, playing);
        TellCount();
        TimeSpan pace = TimeSpan.FromMilliseconds(State == TakeState.CountIn ? 5 : 100);   // the song starts on the beat after a count-in
        if (timer is { } running && running.Interval != pace) running.Interval = pace;
    }

    // the song that is shown when a note is struck, once for each text of it
    private void Remember(long oldest)
    {
        int strike = fresh.FindIndex(IsStrike);
        if (strike < 0) return;
        object? shown = ShownSong?.Invoke();
        TakeOrigin? origin = (shown as SongDocument)?.AsOrigin();
        if (played.Count > 0 && ReferenceEquals(played[^1].Song, shown) && played[^1].Origin?.Text == origin?.Text) return;
        if (IsOn && played.Count >= MostSongs) return;   // the first notes of the take have theirs
        if (!IsOn)
        {
            while (played.Count > 1 && played[1].Ticks < oldest) played.RemoveAt(0);
        }

        played.Add((fresh[strike].Message.Ticks, shown, origin));
    }

    // the song as it was at a note
    private (object? Song, TakeOrigin? Origin) PlayedAt(long ticks)
    {
        int at = played.FindLastIndex(p => p.Ticks <= ticks);
        return at < 0 ? (null, null) : (played[at].Song, played[at].Origin);
    }

    // where the notes of the last song begin: a take belongs to one song
    private long LastSongFrom(long lastNote)
    {
        int at = played.FindLastIndex(p => p.Ticks <= lastNote);
        while (at > 0 && IsSame(played[at - 1].Song, played[at].Song)) at--;
        return at > 0 ? played[at].Ticks : long.MinValue;
    }

    private static bool IsSame(object? one, object? other) =>
        ReferenceEquals(one, other) || (one is SongDocument a && other is SongDocument b && a.Path == b.Path);   // closed and opened again

    /// <summary>Makes a take of what was played in the last two minutes in one song, the last one that was played in, without a recording; it waits in <see cref="Pending"/>.</summary>
    /// <returns>True when something was played.</returns>
    public bool KeepPlayed()
    {
        if (IsOn) return false;
        Pump();
        int lastStrike = history.FindLastIndex(IsStrike);
        if (lastStrike < 0) return false;
        long from = LastSongFrom(history[lastStrike].Message.Ticks);
        int at = history.FindIndex(m => IsStrike(m) && m.Message.Ticks >= from);
        // of the songs before it only where the wheel and the pedal stood
        List<RoutedMidi> heard = [.. history.Where(m => m.Message.Ticks >= from || m.Message.Kind is not (LiveMidiKind.NoteOn or LiveMidiKind.NoteOff))];
        long first = history[at].Message.Ticks, last = now();
        long end = history.FindLast(m => m.Message.Kind is LiveMidiKind.NoteOn or LiveMidiKind.NoteOff).Message.Ticks;
        (tempo, double bar) = Meter?.Invoke() ?? (120, 4);
        PutAside();
        playedFor = played.Exists(p => p.Ticks <= first) ? PlayedAt(first).Song : ShownSong?.Invoke();   // another song may be shown by now
        long latency = LatencyTicks();
        Take take;
        if (song.Known && song.Covers(first - latency, Math.Min(last, end)))
        {
            TakeFrame inSong = InSong(new TakeFrame(bar, 0, true) { LatencyTicks = latency }, first - latency);
            take = TakeBuilder.Build(heard, song, inSong, last);
            if (Settings.KnobMoves && playedFor is SongDocument turnedIn)
            {
                // the song has the last value of each knob already; Keep makes a curve of the turns that were heard with the song
                List<KnobTurn> turned = [.. KnobTape.Played(turnedIn).Where(t => t.Ticks >= first && song.Covers(first - latency, t.Ticks - latency))];
                take = take with { Knobs = TakeBuilder.Knobs(turned, song, inSong, last) };
            }
        }
        else
        {
            take = TakeBuilder.Build(heard, TakeClock.Fixed(frequency, first, 0, tempo), new TakeFrame(bar, 0, false), last);
        }

        IsCaptured = true;
        Offer(take, first);
        return Pending is not null;
    }

    /// <summary>Throws the take that waits away; it stays in <see cref="Discarded"/>. A take that is in the song already is only closed.</summary>
    internal void Discard()
    {
        if (Pending is { } take && !kept.Exists(k => ReferenceEquals(k.Take, take) && k.IsWritten))
        {
            kept.RemoveAll(k => ReferenceEquals(k.Take, take));
            discarded.Remove(take);
            discarded.Add(take);
            if (discarded.Count > TakeStore.MostTakes) discarded.RemoveAt(0);
        }

        Pending = null;
        Store();
    }

    /// <summary>Takes a kept or a discarded take back for another choice.</summary>
    /// <param name="take">The take.</param>
    /// <returns>False while a recording runs, and for a take that is not there any more.</returns>
    internal bool Open(Take take)
    {
        if (IsOn || (!discarded.Contains(take) && !kept.Exists(k => ReferenceEquals(k.Take, take)))) return false;
        if (!ReferenceEquals(Pending, take)) PutAside();
        (Pending, IsNew) = (take, false);
        files.Forget();
        playedFor = kept.Find(k => ReferenceEquals(k.Take, take))?.Song ?? ShownSong?.Invoke();
        return true;
    }

    /// <summary>The take that waits went into the song; its own timing stays here.</summary>
    /// <param name="take">The take.</param>
    /// <param name="clips">What it wrote.</param>
    /// <param name="into">The song it went into.</param>
    /// <param name="came">The blocks that came along.</param>
    /// <param name="curves">The curves it wrote.</param>
    /// <param name="cameFrom">The sound set each block that came along came from, by its name here; none for the song of the take.</param>
    internal void Keep(
        Take take, IReadOnlyList<WrittenClip> clips, object into, IReadOnlyList<(string Block, string Name, string Type)>? came = null, IReadOnlyList<WrittenCurve>? curves = null,
        IReadOnlyDictionary<string, string>? cameFrom = null)
    {
        if (came is { Count: > 0 } && into is SongDocument song)
        {
            string? usual = (take.Origin ?? OriginNow(song))?.Song;   // a block of a sound set came from that set
            Remember([.. came.Select(c => (From: cameFrom?.GetValueOrDefault(c.Name) ?? usual, Block: c))
                .Where(c => c.From is not null).Select(c => new BroughtBlock(KeyOf(c.From!), c.Block.Block, KeyOf(song.Path), c.Block.Name, c.Block.Type))]);
        }

        // bars with only a knob write no clip: the one of an earlier Keep is still in the song, and the next Keep has to know it
        if (clips.Count == 0) clips = WrittenBefore(take, into) ?? clips;
        files.Forget();
        kept.RemoveAll(k => ReferenceEquals(k.Take, take));
        discarded.RemoveAll(d => ReferenceEquals(d, take));
        Hold(new KeptTake(take, clips, into, PathOf(into)) { Curves = curves ?? [] });
        if (ReferenceEquals(Pending, take)) Pending = null;
        Store();
    }

    // the oldest take that is in a song goes first: what is in no song yet is nowhere else
    private void Hold(KeptTake take)
    {
        kept.Add(take);
        if (kept.Count <= TakeStore.MostTakes) return;
        int oldest = kept.FindIndex(k => k.IsWritten);
        kept.RemoveAt(Math.Max(0, oldest));
    }

    // also the take that waits: it is there again when the Studio ends without a choice
    private void Store()
    {
        if (project is not { } root) return;
        List<KeptTake> all = [.. kept];
        if (Pending is { } waits && !kept.Exists(k => ReferenceEquals(k.Take, waits)))
        {
            all.Add(new KeptTake(waits, [], TakeStore.NoSong, PathOf(playedFor ?? TakeStore.NoSong) ?? TakeStore.NoSong));
        }

        if (TakeStore.Save(root, all, brought) is { } why) Said?.Invoke("The timing of the take is not kept with the project: " + why);
    }

    /// <summary>What a take wrote into a song before, also in an earlier run of the Studio, or null.</summary>
    /// <param name="take">The take.</param>
    /// <param name="into">The song.</param>
    /// <returns>The clips.</returns>
    internal IReadOnlyList<WrittenClip>? WrittenBefore(Take take, object into) => KeptBefore(take, into)?.Clips;

    /// <summary>The curves a take wrote into a song before, or null.</summary>
    /// <param name="take">The take.</param>
    /// <param name="into">The song.</param>
    /// <returns>The curves.</returns>
    internal IReadOnlyList<WrittenCurve>? CurvesBefore(Take take, object into) => KeptBefore(take, into)?.Curves;

    private KeptTake? KeptBefore(Take take, object into) =>
        kept.Find(k => ReferenceEquals(k.Take, take) && k.IsWritten && (ReferenceEquals(k.Song, into) || (k.Path is { } path && path == PathOf(into))));

    // the song as the project names it; a song outside the project is not kept with it
    private string? PathOf(object into)
    {
        if (project is not { } root || into is not SongDocument song) return into as string;
        string path = System.IO.Path.GetRelativePath(root, song.Path).Replace('\\', '/');
        return path.StartsWith("../", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(path) ? null : path;
    }

    /// <summary>The song the take that waits was played for, when that is another one.</summary>
    /// <param name="shown">The song it would go into.</param>
    /// <returns>The name of its own song, or null when it is the same one or belongs to none.</returns>
    internal string? OtherSong(object shown)
    {
        if (Pending is null || playedFor is null || ReferenceEquals(playedFor, shown)) return null;
        if (playedFor is SongDocument of && shown is SongDocument to && of.Path == to.Path) return null;   // closed and opened again
        string? path = PathOf(playedFor);
        if (path == TakeStore.NoSong || (path is not null && path == PathOf(shown))) return null;
        return System.IO.Path.GetFileName(path ?? (playedFor as SongDocument)?.Path);
    }

    /// <summary>Takes the last kept take back for another choice.</summary>
    /// <param name="song">The song whose take is wanted, or null for the last one of any song.</param>
    /// <returns>The take and what it wrote, or null.</returns>
    internal KeptTake? Reopen(object? song = null)
    {
        KeptTake? last = song is null ? kept.LastOrDefault() : kept.FindLast(k => WrittenBefore(k.Take, song) is not null);
        if (last is null) return null;
        Pending = last.Take;
        return last;
    }

    private bool InSongNow => State == TakeState.Recording && frame.InSong;

    private static bool IsStrike(RoutedMidi m) => m.Message.Kind == LiveMidiKind.NoteOn && m.Message.Value > 0;

    private void Advance(long at, bool playing)
    {
        if (IsOn && byClick && Clicks is { ZeroTicks: > 0 } clicks)
        {
            byClick = false;
            free = TakeClock.Fixed(frequency, clicks.ZeroTicks, 0, tempo);   // the click is the beat: when the output really began
        }

        switch (State)
        {
            case TakeState.Waiting when holdsSong:
                if (!playing || Clicks is not { SongWaits: true } ready) break;
                holdsSong = false;
                songFrom = Math.Max(0, transport!.PositionBeats);
                State = TakeState.CountIn;
                ready.CountIn(tempo, frame.BeatsPerBar, Settings.CountInBars * frame.BeatsPerBar, songFrom.Value, Settings.Metronome);
                Changed?.Invoke();
                break;
            case TakeState.CountIn when songFrom is { } begin:
                // the place of the song says something from a few buffers after its first frame on
                if (!playing) End(at);
                else if (Clicks is { ZeroTicks: > 0 } counted && at >= counted.ZeroTicks + (long)(0.05 * frequency))
                {
                    songFrom = null;
                    BeginWithSong(transport!, begin);
                }

                break;
            case TakeState.CountIn when free is null && at >= songStarts:
                StartSong();
                break;
            case TakeState.CountIn when free is not null && free.BeatAt(at) >= 0:
                State = TakeState.Recording;
                Changed?.Invoke();
                break;
            case TakeState.Waiting when frame.InSong:
                if (playing && !lands) BeginWithSong(transport!);
                break;
            case TakeState.Waiting when recorded.FindIndex(m => IsStrike(m) && m.Message.Ticks >= startTicks) is var first and >= 0:
                free = TakeClock.Fixed(frequency, recorded[first].Message.Ticks, 0, tempo);
                frame = frame with { LatencyTicks = 0 };   // the first note is the start: nothing was heard to play along with
                State = TakeState.Recording;
                Changed?.Invoke();
                break;
            case TakeState.Recording when frame.InSong && !playing:
                if (jumps is not null && transport is { IsRemaking: true }) break;   // nobody stopped: the song comes back
                End(held && song.LastTicks < at ? at : Math.Max(song.LastTicks, startTicks));   // what was played while it was made again counts too
                break;
            case TakeState.Recording when frame.InSong && song.Stretch != stretch:
                End(Math.Max(song.EndOf(stretch), startTicks));   // a jump of the song: what comes after it is another place
                break;
            case TakeState.Recording when recorded.Count >= MostMessages:
                End(at);
                break;
        }
    }

    private void TellCount()
    {
        if (CountIn == counted) return;
        counted = CountIn;
        Counted?.Invoke(counted);
    }

    private void StartSong()
    {
        if (transport is null) return;
        State = TakeState.Waiting;   // the take begins when the song really plays
        frame = frame with { InSong = true };
        transport.Play();
    }

    private void BeginWithSong(IStudioTransport playing, double? begin = null)
    {
        long at = now();
        song.Sample(at, playing.PositionBeats, playing.Tempo * PlaySpeed(), Loop());
        stretch = song.Stretch;
        songOfTake = playing.Song;
        playedFor = songOfTake ?? playedFor;
        double bar = frame.BeatsPerBar;
        frame = InSong(frame, at) with
        {
            PunchIn = Settings.PunchInBar > 0 ? (Settings.PunchInBar - 1) * bar : null,
            PunchOut = Settings.PunchOutBar > 0 ? (Settings.PunchOutBar - 1) * bar : null,
        };
        if (begin is { } first)
        {
            frame = frame with { From = first };   // the clicks of the count-in go on when the metronome is on
        }
        else if (Settings.Metronome)
        {
            StartClicks(frame.From, double.PositiveInfinity);
        }
        else
        {
            Clicks?.Stop();
        }

        if (playedFor is SongDocument heard)
        {
            KnobLearn.Song?.Land();   // what was turned before the take is written as always
            KnobTape.Wanted = () => Settings.KnobMoves;
            KnobTape.Open(heard);
        }

        State = TakeState.Recording;
        Changed?.Invoke();
    }

    private void End(long at)
    {
        KnobTape.Loose = null;
        IReadOnlyList<KnobTurn> turned = KnobTape.Close();   // also when it ends before the recording really began
        bool played = State == TakeState.Recording;
        TakeClock clock = ClockNow();
        State = TakeState.Off;
        Clicks?.Stop();
        if (holdsSong || songFrom is not null)
        {
            Clicks?.LetSongGo();
            transport?.Stop();   // ended before the song began
        }

        holdsSong = false;
        songFrom = null;
        Take? take = null;
        if (played)
        {
            take = TakeBuilder.Build(before.Concat(recorded), clock, frame, at);
            if (turned.Count > 0)
            {
                IReadOnlyList<KnobLane> knobs = TakeBuilder.Knobs(turned, clock, frame, at);
                take = take with { Knobs = knobs };
                // a knob that was turned outside the punch only is in no curve: its value is written as without a take
                (playedFor as SongDocument)?.EditSong((text, context) => Ample.Language.SongEditResult.Of(KnobValues.Beside(text, context, turned, knobs)), "Knobs outside the recorded bars.");
            }
        }

        long first = recorded.Find(m => IsStrike(m) && m.Message.Ticks >= startTicks).Message.Ticks;
        recorded.Clear();
        before.Clear();
        TellCount();
        IsCaptured = false;
        Offer(take, first);
        Changed?.Invoke();
    }

    // a take without the song has no bars a curve could stand on
    private void SayLoose()
    {
        if (saidLoose || !Settings.KnobMoves || State != TakeState.Recording || frame.InSong) return;
        saidLoose = true;
        Said?.Invoke("The song does not play: knobs are written as values, not as curves.");
    }

    private void Offer(Take? take, long first)
    {
        (object? heardIn, TakeOrigin? origin) = PlayedAt(first);
        if (!ReferenceEquals(heardIn, playedFor)) origin = (playedFor as SongDocument)?.AsOrigin();
        Pending = take is { HasContent: true } ? take with { Made = Clock(), Origin = origin } : null;
        IsNew = Pending is not null;
        if (Pending is not null) Store();
        Finished?.Invoke(Pending);
    }

    // the beats until the first beat of the take
    private double CountLeft(long at)
    {
        if (songFrom is not null) return Clicks is { ZeroTicks: > 0 } counted ? Beats(counted.ZeroTicks - at) : Settings.CountInBars * frame.BeatsPerBar;
        return free is { } clock ? -clock.BeatAt(at) : Beats(songStarts - at);
    }

    private double Beats(long ticks) => ticks / (double)frequency * tempo / 60;

    private TakeClock ClockNow() => free ?? (song.Known ? song : TakeClock.Fixed(frequency, startTicks, 0, tempo));

    private (double From, double To)? Loop() => SongLoop?.Invoke();

    // a frame that starts at the place the song has at a moment, with the loop that plays there
    private TakeFrame InSong(TakeFrame of, long at)
    {
        double laps = song.LapsAt(at), from = Math.Max(0, song.BeatAt(at) - laps);
        TakeFrame made = of with { From = from, InSong = true, Earlier = laps };
        return Loop() is { } l && l.To > l.From && from < l.To ? made with { LoopFrom = l.From, LoopTo = l.To } : made;
    }

    private void StartClicks(double from, double until) => Clicks?.Start(tempo, frame.BeatsPerBar, from, until);

    private long Ticks(double beats) => (long)Math.Round(beats * 60 / tempo * frequency);

    private long LatencyTicks() => (long)Math.Round((MeasuredLatency() + (Settings.LatencyOffsetMs / 1000)) * frequency);

    private double MeasuredLatency() => OutputLatencyMs?.Invoke() is { } ms && double.IsFinite(ms) ? Math.Clamp(ms, 0, 1000) / 1000 : 0;
}
