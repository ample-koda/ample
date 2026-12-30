using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>
/// A song opened for playing through the segment engine, with no build first (plan/pulse/quick-start.md): it builds only the notes and the curves, makes the
/// planner, the store and the jobs, and hands out the <see cref="SegmentInput"/> of the master for an audio thread to pull. It holds no UI and no device. How it
/// starts where the exact sound is not ready is the song's <see cref="PulseOptions"/>.
/// </summary>
public sealed partial class PulseSession : IDisposable
{
    private readonly SegmentScheduler scheduler;
    private readonly SegmentJobs jobs;
    private readonly IDisposable attachment;
    private readonly CancellationTokenSource closing = new();
    private readonly Task background;
    private readonly CheckpointDisk disk;
    private readonly string master;
    private readonly SegmentPlanner planner;
    private readonly HashSet<string> heard;

    private long tailEnd = -1;

    // the frames the segments cover: whole cells, at least Length
    private readonly long covered;

    // the follows measured during the bake: stopped and waited for when the session closes
    private readonly Early? early;

    // works out where the song ends behind its last bar
    private readonly Task tailWork;

    private PulseSession(SegmentPlanner planner, SegmentStore store, CheckpointDisk disk, string master, HashSet<string> heard, PulseOptions options, long? songEnd, Early? early, Action<string>? log,
        long? exactLength = null)
    {
        this.early = early;
        this.heard = heard;
        SongEnd = songEnd;
        this.disk = disk;
        this.master = master;
        this.planner = planner;
        Options = options;
        SampleRate = SegmentPlanner.Rate;
        covered = planner.Length(master);
        Length = exactLength ?? covered;
        scheduler = new SegmentScheduler(2);
        jobs = new SegmentJobs(scheduler, store, planner, (block, from, to, obsolete) => planner.SegKey(block, from, to, obsolete)) { AdaptiveLog = Told(log) };
        (int threads, string? warning) = options.Threads(PulseCores.Physical, PulseCores.Logical);
        if (warning is not null) log?.Invoke(warning);
        jobs.AdaptiveLive = RoughSound(options, threads);
        // a plugin that plays live can be turned while the song plays: what was heard before is then not what it gives now
        if (planner.HasLivePlugins && jobs.AdaptiveLive is { } rough) jobs.AdaptiveLive = rough with { KeepPlayedBytes = 0 };
        jobs.FeederFailed += (block, e) => log?.Invoke(jobs.AdaptiveLive is null
            ? $"Pulse: {block} cannot be played: {e.Message}"
            : $"Pulse: the exact sound of {block} cannot be made, so the approximation plays on: {e.Message}");
        long reserve = (long)options.BufferMilliseconds * SampleRate / 1000;   // pulse.buffer: the ring and the lead can hold it, so the start can reach it
        Input = new SegmentInput(store, (from, to, obsolete) => jobs.KeyOf(master, from, to, obsolete), covered, windowBars: 4, reserveFrames: reserve, floatSource: planner.FloatSourceOf(master));
        if (exactLength is { } exact) Input.CutAt(exact);   // a take that ends inside a cell
        // dynamic starts as quick does: what the exact frames must measure over the whole song waits until the approximation has started, or it would take the cores that
        // the start needs (Transcendence on 4 cores: 18.7 s against 7.8 s in quick, 2026-12-22). Where an earlier session measured it all, nothing waits
        TaskCompletionSource exactStart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (options.Mode is not (PulseMode.Dynamic or PulseMode.Quick)) exactStart.SetResult();
        jobs.ExactStart = exactStart.Task;
        // where a plugin plays live the end of what rings on is not worked out ahead: the plugin would be sent to the end of the song and back. It is found in the frames that play
        if (planner.PluginPlays.Count > 0 && songEnd is { } bars && jobs.AdaptiveLive is { } live)
        {
            PlayedTail tail = new(bars, Length, SampleRate);
            jobs.AdaptiveLive = live with { Made = (from, steps, floats) => { if (tail.Heard(from, steps, floats) is { } cut) EndAt(cut); } };
        }

        attachment = jobs.Attach(master, Input, [master], SegmentClass.Interactive, 0);

        // the follows, the checkpoint walk and the whole gm measures take seconds on a big song: play does not wait for them, and they start only once the first start
        // is ready, so they do not take the cores the start needs (a request that needs a follow before that works it out itself). Where the song ends is worked out apart
        // (TailWait): it makes the master at the end of the song, so it needs the state of every block there
        TaskCompletionSource quickMeasured = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tailWork = songEnd is { } end ? Task.Run(async () =>
        {
            await exactStart.Task.ConfigureAwait(false);
            bool shortSong = end <= (long)ShortSongSeconds * SampleRate;
            await TailWait(shortSong, options.Mode, jobs.Pool is not null, Input.FirstPrimed, quickMeasured.Task, LongestHold, closing.Token).ConfigureAwait(false);
            if (planner.PluginPlays.Count == 0) Guarded(() => FindTail(end), log);
        }) : Task.CompletedTask;

        void FindTail(long end)
        {
            // tail on: the exact frames after the last bar say where the build cuts its master take; play ends there
            SegmentPlanner fork = planner.Fork();
            // the first piece makes the master up to the end of the song: the close stops it inside that work, not only between pieces
            long cut = FindTailEnd((a, b) => fork.RangeAsBuilt(master, a, b, closing.Token), end, Length, SampleRate, closing.Token);
            EndAt(cut);
        }

        void EndAt(long cut)
        {
            Interlocked.Exchange(ref tailEnd, cut);
            Input.CutAt(cut);
        }

        // quick guesses a follow from the part played, so its follows wait for the start; exact needs them for the first segment: at once, several at a time;
        // dynamic measures them behind the approximation that starts the song
        Task measures = options.Mode switch
        {
            PulseMode.Quick => Task.Run(() => HoldForQuick(exactStart, log)),
            PulseMode.Dynamic => Task.Run(() => MeasureBehind(exactStart, log)),
            _ => MeasureAtOnce(log),
        };
        Task later = Task.Run(async () =>
        {
            await Task.WhenAny(Input.FirstPrimed, Task.Delay(Timeout.Infinite, closing.Token)).ConfigureAwait(false);
            await exactStart.Task.ConfigureAwait(false);
            Guarded(
                () =>
                {
                    closing.Token.ThrowIfCancellationRequested();
                    // quick: the follows, and the gm levels that were guessed, measured whole for the next open; the log says how far each guess was. The song plays now, so
                    // they stay on a few threads: on every core they left Transcendence without frames (113,378 missing in 20 s on 4 cores, 2026-12-22)
                    OnFewThreads(() =>
                    {
                        if (options.Mode == PulseMode.Quick) planner.MeasureFollows(false, BehindThreads, closing.Token);
                        planner.MeasureTwinsLater(closing.Token, (guess, whole) => log?.Invoke(GuessLine(guess, whole)));
                    });
                    if (options.Mode != PulseMode.Quick && !closing.IsCancellationRequested) jobs.StartCheckpointWalk();
                },
                log);
            quickMeasured.TrySetResult();
        });
        background = Task.WhenAll(tailWork, measures, later);
    }

    // how the rough sound of dynamic and quick is made, or null: on two threads at least, and on more where blocks are rendered in parallel (quick, unless the song or
    // the project says otherwise)
    internal static AdaptiveLiveOptions? RoughSound(PulseOptions options, int threads) =>
        AdaptiveLiveOptions.From(options) is not { } rough ? null : threads > 1 ? rough with { Parallelism = threads } : rough;

    // the longest the exact path stands aside for an approximation that does not start
    internal static readonly TimeSpan LongestHold = TimeSpan.FromSeconds(15);

    // the threads that measure behind a song that plays: a quarter of the machine, so the approximation keeps the rest
    private static int BehindThreads => Math.Max(1, Environment.ProcessorCount / 4);

    // a song this long or shorter has its end searched at once: play can reach it before the start work is done, and it must stop there
    private const int ShortSongSeconds = 30;

    // whole-song measures while the song plays: each gm level on one thread, and a close stops it halfway
    private void OnFewThreads(Action measures)
    {
        planner.MeasureStop = closing.Token;
        planner.MeasureOnOneThread = true;
        try
        {
            measures();
        }
        finally
        {
            planner.MeasureOnOneThread = false;
        }
    }

    // when the search for the end of a longer song may begin. Quick: after its measures, or the search would make them itself on every core. Exact with no plan pool: after
    // the first start, because one caller at a time uses the planner and the first key would wait for the search (large-ample2 on 4 cores: 41.5 s against 3.6 s,
    // 2026-12-22). Exact with the pool: at once, nothing waits for it. Dynamic has waited for its exact start already
    internal static async Task TailWait(bool shortSong, PulseMode mode, bool pool, Task started, Task quickMeasured, TimeSpan longest, CancellationToken closing)
    {
        if (shortSong || mode == PulseMode.Dynamic || (mode == PulseMode.Exact && pool)) return;
        // a host that plays with no seek has no start rule, so the wait for the start has an end of its own
        await Task.WhenAny(started, Task.Delay(longest, closing)).ConfigureAwait(false);
        if (mode == PulseMode.Quick && started.IsCompleted) await quickMeasured.ConfigureAwait(false);
    }

    // quick: the exact path works out the key of the first bar too, and for that it measures over the whole song on the cores the start needs (a gm song on 4 cores: first
    // sound after 4.2 s, 2026-12-22); it begins once the approximation plays. Where an earlier session measured it all, nothing waits
    private async Task HoldForQuick(TaskCompletionSource ready, Action<string>? log)
    {
        try
        {
            bool misses = false;
            Guarded(() => misses = planner.MissesMeasures(heard), log);
            if (misses) await ApproximationStarted(log).ConfigureAwait(false);
        }
        finally
        {
            ready.TrySetResult();
        }
    }

    // dynamic: what the exact frames need is measured once the approximation has started (or cannot), on a few threads; ready tells the exact path to begin, so it finds
    // everything measured instead of asking for it on every core at once. Where an earlier session measured it all, the exact path begins at once, as in exact
    private async Task MeasureBehind(TaskCompletionSource ready, Action<string>? log)
    {
        try
        {
            bool misses = false;
            Guarded(() => misses = planner.MissesMeasures(heard), log);
            if (misses)
            {
                await ApproximationStarted(log).ConfigureAwait(false);
                long since = Environment.TickCount64;
                OnFewThreads(() =>
                {
                    Guarded(() => planner.MeasureFollows(false, BehindThreads, closing.Token), log);
                    Guarded(() => planner.PrepareInstruments(threads: BehindThreads, cancel: closing.Token), log);
                });
                if (closing.IsCancellationRequested) return;
                log?.Invoke($"Pulse: measured behind the approximation in {Seconds(since)} s; the exact sound follows");
                return;
            }
        }
        finally
        {
            ready.TrySetResult();
        }

        await MeasureAtOnce(log).ConfigureAwait(false);
    }

    // the follows, and next to them the gm instruments (their whole-take level): the last seconds of the follows run on one thread, and the start then finds the instruments
    // made (about 2 s of the first segment of Transcendence after its follows, 2026-12-21)
    private Task MeasureAtOnce(Action<string>? log) => Task.WhenAll(
        Task.Run(() => Guarded(() => planner.MeasureFollows(closing.Token), log)),
        Task.Run(() => Guarded(() => planner.PrepareInstruments(cancel: closing.Token), log)));

    private static string Seconds(long since) => ((Environment.TickCount64 - since) / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    private async Task ApproximationStarted(Action<string>? log)
    {
        long since = Environment.TickCount64;
        while (!Input.FirstPrimed.IsCompleted && !closing.IsCancellationRequested && Environment.TickCount64 - since < LongestHold.TotalMilliseconds)
        {
            AdaptiveStats made = jobs.AdaptiveCounters;
            if (made.Failed > 0) break;
            // a host that plays from the first frame without a seek has no start rule (SegmentInput.Prime): its second unit is the start
            if (Input.SeekGeneration == 0 && made.Units >= 2) break;
            await Task.WhenAny(Input.FirstPrimed, Task.Delay(50)).ConfigureAwait(false);
        }

        log?.Invoke($"Pulse: the approximation started after {Seconds(since)} s");
    }

    // background work of the session: a close ends it quietly, any other failure is told
    private static void Guarded(Action work, Action<string>? log)
    {
        try
        {
            work();
        }
        catch (OperationCanceledException)
        {
            // closed
        }
        catch (Exception e)
        {
            log?.Invoke("Pulse: the preparation in the background failed: " + e.Message);
        }
    }

    /// <summary>Gets the frames of the master; pull them on the audio thread.</summary>
    public SegmentInput Input { get; }

    /// <summary>Gets the planner (a test seam: its counters say how much was made and how much came from the checkpoint store).</summary>
    internal SegmentPlanner CheckpointPlanner => planner;

    /// <summary>Gets a value indicating whether the end of the song is settled: <see cref="TailEnd"/> is there, or it will not come (no tail, a failure, a close). A reader that is not
    /// bound to a clock waits for it before it reads past <see cref="SongEnd"/>; else it takes frames that the build cuts off.</summary>
    public bool EndSettled => tailWork.IsCompleted;

    /// <summary>Gets the rate of the frames.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the length of the song in frames: with the master's tail (<see cref="SongEnd"/>) the song and the tail bars; <see cref="Input"/> ends at <see cref="TailEnd"/>.</summary>
    public long Length { get; }

    /// <summary>Gets the first frame after the last bar when the master has its tail (<c>tail on</c>, <see cref="Ample.Audio.Engine.MasterTail"/>), else null.</summary>
    public long? SongEnd { get; }

    /// <summary>Gets where the master's tail ends once it is known (the frame the build cuts its master take at), else null.</summary>
    public long? TailEnd => Interlocked.Read(ref tailEnd) is var end and >= 0 ? end : null;

    /// <summary>Gets the options it plays with.</summary>
    public PulseOptions Options { get; }

    // the log line of a guessed gm level against the whole measure (unity: the loudest reference sample; a higher unity plays softer)
    internal static string GuessLine(long guess, long whole) => guess <= 0 || whole <= 0
        ? $"Pulse: a gm level was guessed from the first {GuessSeconds} s ({guess}) and measured whole ({whole})"
        : $"Pulse: a gm level guessed from the first {GuessSeconds} s played {Decibels(whole, guess):+0.0;-0.0;0.0} dB against the whole measure";

    // sample-math-ok: a log line, never a sample
    private static double Decibels(long over, long under) => 20 * Math.Log10((double)over / under);

    // Quick: the seconds after its first note from which a gm twin that was never measured guesses its level (measured by PulseGmEstimateMeasureTests)
    internal const int GuessSeconds = 16;

    /// <summary>Opens a song. It blocks (the notes are built): not for a UI thread.</summary>
    /// <param name="engine">The build engine of the project.</param>
    /// <param name="bank">Its take bank.</param>
    /// <param name="spec">The language.</param>
    /// <param name="doc">The song, expanded.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="options">How to start.</param>
    /// <param name="log">Told what is approximated and what cannot be played; may be called from any thread.</param>
    /// <param name="token">Stops the opening.</param>
    public static async Task<PulseSession> OpenAsync(
        BuildEngine engine, Takebank bank, SpecData spec, AmpleDocument doc, string projectRoot, PulseOptions options, Action<string>? log = null, CancellationToken token = default) =>
        await OpenAsync(engine, bank, spec, doc, projectRoot, options, null, log, token).ConfigureAwait(false);

    /// <summary>Opens a song with the open project's memory of what its sample files hold.</summary>
    /// <param name="engine">The build engine of the project.</param>
    /// <param name="bank">Its take bank.</param>
    /// <param name="spec">The language.</param>
    /// <param name="doc">The song, expanded.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="options">How to start.</param>
    /// <param name="fingerprints">The memory, or null.</param>
    /// <param name="log">Told what is approximated and what cannot be played; any thread.</param>
    /// <param name="token">Stops the opening.</param>
    /// <param name="racks">The running plugins that trackers may play live with in dynamic and quick; the caller owns and disposes them. Null: they play their take.</param>
    /// <returns>The session.</returns>
    public static async Task<PulseSession> OpenAsync(
        BuildEngine engine, Takebank bank, SpecData spec, AmpleDocument doc, string projectRoot, PulseOptions options,
        Ample.Audio.Engine.SampleFingerprints? fingerprints, Action<string>? log, CancellationToken token, Ample.Audio.Tracker.TrackerLiveRacks? racks = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(doc);
        doc = Ample.Language.AmpleVersions.ForBuild(doc);   // the blocks of an older song as the build reads them
        ArgumentNullException.ThrowIfNull(options);
        string master = doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name ?? throw new NotSupportedException("the song has no master block");
        if (IsMapped(doc)) return await OpenMappedAsync(engine, bank, spec, doc, projectRoot, options, master, log, token).ConfigureAwait(false);
        if (MeasuredRefusal(doc) is { } measured) throw new NotSupportedException(measured);
        string[] wanted = [.. doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Input == Ample.Audio.Streaming.StreamingInstruments.NotesInput(b.Type) && !f.Disabled)).Select(f => f.Block)
            .Concat(doc.Blocks.Where(b => b.Type == "curve").Select(b => b.Name))
            // a tracker whose controls (the row, a channel's volume) steer another block
            .Concat(doc.Blocks.SelectMany(b => b.ControlRefs).Select(c => c.Block).Where(n => doc.Blocks.Any(x => x.Name == n && x.Type == "tracker")))
            // the notes that cut a sampler 2.0 are read like the notes it plays
            .Concat(doc.Blocks.SelectMany(b => Ample.Audio.Streaming.StreamingInstruments.ChokeFeeds(b, doc.Blocks)).Where(f => f.Output == "notes").Select(f => f.Block))
            .Distinct(StringComparer.Ordinal).Where(n => doc.Blocks.Any(x => x.Name == n && !x.Skipped))];
        // an instrument block with no live twin (drums with sections or a synth block, a 2.0 synth or sampler) plays its take: it is built now with the notes;
        // in Exact, so does one whose segment key is not audited (a click, an ambience, an import-audio, a guitar, a midi block): Exact would refuse its frames;
        // Dynamic and Quick start such a block at once with its twin (no take is built first)
        // only a block the master can hear: a block that is not reached from it is never played, so its take is not made (time and memory)
        HashSet<string> heard = HeardFrom(doc, master);
        IReadOnlyDictionary<string, BlockNode> voiceBlocks = Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks);
        Dictionary<string, string> fromTake = doc.Blocks.Where(b => !b.Skipped && heard.Contains(b.Name))
            .Select(b => (b.Name, Why: SegmentPlanner.PluginTakeReason(b, options.Mode == PulseMode.Exact) ?? (options.Mode == PulseMode.Exact
                ? SegmentPlanner.TakeReason(b, projectRoot, voiceBlocks, doc.Blocks)
                : Ample.Audio.Streaming.StreamingInstruments.TakeReason(b, projectRoot, voiceBlocks, doc.Blocks))))
            .Where(x => x.Why is not null).ToDictionary(x => x.Name, x => x.Why!, StringComparer.Ordinal);
        // takes float / ample 3: a block that keeps a float take plays that take (float samples do not fit the 16-bit steps of the planner); the master reads the float take of its input
        HashSet<string> floatBlocks = FloatBlocks(doc, heard, master);
        HashSet<string> liveTrackers = racks is null || options.Mode == PulseMode.Exact ? [] : LiveTrackers(doc, heard, projectRoot, racks, log);
        if (liveTrackers.Count > 0)
        {
            foreach (string name in liveTrackers) fromTake.Remove(name);
            // what is made from the live sound cannot come from a take: these blocks are worked out while it plays
            floatBlocks.RemoveWhere(n => HeardFrom(doc, n).Overlaps(liveTrackers));
        }

        // quick is an approximation: in a song that is float everywhere a block that can play live does, and only the others wait for their take (LiveInsteadOfTakes).
        // With pulse.keep on the exact frames are made after Stop, which needs the takes
        bool chooses = options.Mode == PulseMode.Quick && !options.Keep && doc.Blocks.Any(b => floatBlocks.Contains(b.Name) && FloatEverywhere(doc, b));
        if (!chooses) foreach (string name in floatBlocks) fromTake.TryAdd(name, "keeps a float take");
        HashSet<string> floatPlays = new(floatBlocks, StringComparer.Ordinal);   // with the names of the lanes of a block that is read on more than one output
        Dictionary<string, PluginPlay> plays = new(StringComparer.Ordinal);
        HashSet<string> floatFeeds = [.. doc.Blocks.First(b => b.Name == master).Froms.Where(f => !f.Disabled).Select(f => f.Block).Where(floatBlocks.Contains)];
        // the takes the session reads: a take that the master reaches only through a block that plays its own take is never read, so it is not decoded (in ample 3
        // every block keeps a float take, and decoding all of them took 0.2 s and about 180 MB each on a song of 127 blocks)
        HashSet<string> shown = HeardFrom(doc, master, fromTake);
        int hidden = 0;
        Dictionary<string, float[][]> floatMixes = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal), controls = new(StringComparer.Ordinal);
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal);
        int bars = engine.SongBars(doc), bar = BuildEngine.Clock(doc).SamplesPerBar;
        // tail on (the build's rule, BuildEngine): the mixers, buses, the effects after them and the master are made over the song and the tail bars
        long? songEnd = TailMaster(doc) == master ? (long)bars * bar : null;
        if (songEnd is not null) bars += Ample.Audio.Engine.MasterTail.Bars(SegmentPlanner.Rate, bar);
        // the host's own folder (never one a song names) when it gave one; the project's private folder otherwise
        CheckpointDisk disk = new(options.CheckpointFolder ?? Path.Combine(projectRoot, ".ample", "pulse-state"), options.CheckpointBytes ?? 8L << 30);

        PluginPlay.Start[] canPlay = [];
        // exact and dynamic: the bake in two, the notes and curves first (about a second on Transcendence), the takes after them (Plaits, STK: 6 s on one thread); the
        // follows with no take under them are measured while the takes are made (EarlyFollows). Not with a float block: a float take is read where the planner's own
        // frames would sum otherwise, and a follow must not be measured from frames the session does not play
        string[] takeBlocks = [.. fromTake.Keys.Where(k => !wanted.Contains(k, StringComparer.Ordinal))];
        bool split = options.Mode != PulseMode.Quick && floatBlocks.Count == 0 && wanted.Length > 0 && takeBlocks.Length > 0;
        Early? early = null;
        // from the start of the first plugin until the session is there, every way out of here ends the plugins: nobody else knows of them
        try
        {
            if (options.Mode != PulseMode.Exact && !chooses)
            {
                string[] plugins = [.. doc.Blocks.Where(b => !b.Skipped && SegmentPlanner.IsPluginBlock(b.Type) && heard.Contains(b.Name)).Select(b => b.Name)];
                PluginsThatCan(await MadeAsync(plugins).ConfigureAwait(false));
                await StartPlugins().ConfigureAwait(false);
            }

            if (chooses)
            {
                if (wanted.Length > 0) Read(await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = wanted }, token).ConfigureAwait(false));
                await LiveInsteadOfTakes().ConfigureAwait(false);
                string[] rest = [.. fromTake.Keys.Where(shown.Contains)];   // a take under a take that plays is not needed
                if (rest.Length > 0) Read(await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = rest }, token).ConfigureAwait(false));
            }
            else if (wanted.Length > 0 || fromTake.Count > 0)
            {
                string[] first = split ? wanted : [.. wanted.Union(fromTake.Keys)];
                Read(await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = first }, token).ConfigureAwait(false));
            }

            if (split)
            {
                early = EarlyFollows(spec, doc, notes, controls, bars, projectRoot, options, disk, fromTake, HeardFrom(doc, master), log);
                Read(await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = takeBlocks }, token).ConfigureAwait(false));
            }

            token.ThrowIfCancellationRequested();
            PulseSession session = Opened();
            if (racks is not null) session.lent = (racks.Blocks, [.. canPlay.Where(p => plays.ContainsKey(p.Block.Name))]);
            return session;
        }
        catch
        {
            early?.Dispose();   // stops and waits for the early follows
            foreach (PluginPlay play in plays.Values) play.Dispose();
            throw;
        }

        // which blocks play their take in quick: those whose take is made already (the exact sound, for nothing) and those that cannot play live
        async Task LiveInsteadOfTakes()
        {
            string[] floats = [.. floatBlocks];
            HashSet<string> made = await MadeAsync(floats).ConfigureAwait(false);
            foreach (string name in floats.Where(made.Contains)) fromTake.TryAdd(name, "its take is made already");
            PluginsThatCan(made);
            HashSet<string> plugins = [.. canPlay.Select(p => p.Block.Name)];
            foreach ((string name, string why) in KeepsItsTake(spec, doc, heard, floatBlocks, fromTake, plugins, liveTrackers, notes, controls, bars, projectRoot, token))
            {
                fromTake.TryAdd(name, why);
            }

            await StartPlugins().ConfigureAwait(false);
            shown = HeardFrom(doc, master, fromTake);
            floatPlays.Clear();
            floatPlays.UnionWith(fromTake.Keys.Where(k => !Ample.Audio.Streaming.StreamingInstruments.Types.Contains(doc.Blocks.First(b => b.Name == k).Type) || floatBlocks.Contains(k)));
            floatFeeds = [.. floatBlocks.Where(fromTake.ContainsKey)];   // here a take also plays under a live block, which reads its floats
            log?.Invoke($"Pulse: {floats.Count(f => !fromTake.ContainsKey(f))} of {floats.Length} float blocks play live, {made.Count(floatBlocks.Contains)} have their take");
        }

        // the blocks whose take is made already: a dry run looks and renders nothing
        async Task<HashSet<string>> MadeAsync(string[] names)
        {
            if (names.Length == 0) return [];
            BuildReport looked = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = names, PlanOnly = true }, token).ConfigureAwait(false);
            return [.. looked.Blocks.Where(b => b.Status == "cached" && b.TakeId is not null).Select(b => b.Block)];
        }

        // quick and dynamic: a plugin block plays with its plugin when that can be, and from its take when it cannot. It never plays with the live form of Jam, which does not wait
        void PluginsThatCan(HashSet<string> made) => canPlay = PluginsToStart(
            spec, doc, heard, fromTake, made, bars, projectRoot, options.Keep ? null : racks, PlaysItsTake);

        void PlaysItsTake(string name, string why)
        {
            if (fromTake.TryAdd(name, why)) floatPlays.Add(name);
        }

        async Task StartPlugins()
        {
            // one under a block that plays its take is not started: nobody hears it
            shown = HeardFrom(doc, master, fromTake);
            await StartPluginsAsync([.. canPlay.Where(p => shown.Contains(p.Block.Name))], racks, plays, PlaysItsTake, log, token)
                .ConfigureAwait(false);
            shown = HeardFrom(doc, master, fromTake);
        }

        void Read(BuildReport made)
        {
            token.ThrowIfCancellationRequested();   // a stopped bake gives a report with cancelled blocks: that is a stop, not a song whose notes cannot be made
            if (made.Blocks.FirstOrDefault(b => b.Status is "failed" or "skipped" or "cancelled" && !fromTake.ContainsKey(b.Block)) is { } no)
            {
                throw new InvalidOperationException($"{no.Block}: its notes could not be made");
            }

            // a plugin that is not here, and no sound of it that fits: said now with the reason of the build, not later as a take that is missing. In quick too, where
            // other plugins may play live: a song with such a block opens and then waits for it without a word
            foreach (BlockResult failed in made.Blocks.Where(b => b.Status == "failed"))
            {
                if (doc.Blocks.FirstOrDefault(b => b.Name == failed.Block) is { } plugin && SegmentPlanner.IsPluginBlock(plugin.Type))
                {
                    throw new Ample.Core.Abstractions.AmpleException("AMP5001", $"{failed.Block}: {failed.Message}");
                }
            }

            // a take found made (in the takebank, or in a cache the engine reads) was not rendered: the open is that much shorter
            log?.Invoke($"Pulse: {made.Blocks.Count(b => b.Status == "cached")} of {made.Blocks.Count} takes found made");
            log?.Invoke(BakeTimes(made, fromTake));
            hidden = 0;

            foreach (BlockResult b in made.Blocks.Where(b => b.TakeId is not null))
            {
                TakeRecord take = bank.GetTake(b.TakeId!);
                // the sound of the block as the twin names it: a click's and a silence's audio is "out" inside (StreamingInstruments.PlaysOutput)
                string type = doc.Blocks.FirstOrDefault(x => x.Name == b.Block)?.Type ?? string.Empty;
                TakeDataRef? sound = take.Data.FirstOrDefault(d => Ample.Audio.Streaming.StreamingInstruments.PlaysOutput(type, d.Role))
                    ?? (floatPlays.Contains(b.Block) ? take.Data.FirstOrDefault(d => d.Role is "mix" or "out") : null)
                    ?? (chooses && doc.Blocks.FirstOrDefault(x => x.Name == b.Block) is { } giving && SegmentPlanner.OutputsRead(doc, giving) is [{ } read]
                        ? take.Data.FirstOrDefault(d => d.Role == read) : null);   // a sound with a name of its own (the vocal of an ai-voice)
                if (fromTake.ContainsKey(b.Block) && !shown.Contains(b.Block)) hidden++;
                if (fromTake.TryGetValue(b.Block, out string? why) && shown.Contains(b.Block) && sound is { } audio)
                {
                    BlockNode? lanes = doc.Blocks.FirstOrDefault(x => x.Name == b.Block && x.Type is "sequencer" or "tracker");
                    if (lanes is null) Sound(b.Block, audio);
                    else
                    {
                        // each output that is read is a sound of its own, under the name the planner gives it (SplitSends)
                        foreach (string output in SegmentPlanner.OutputsRead(doc, lanes))
                        {
                            bool main = output is "audio" or "mix";
                            TakeDataRef? own = take.Data.FirstOrDefault(d => d.Role == output) ?? (main ? take.Data.FirstOrDefault(d => d.Role is "audio" or "mix") : null);
                            string name = SegmentPlanner.OutputName(doc, lanes, output);
                            if (own is null || !Ample.Audio.Streaming.StreamingInstruments.PlaysOutput(type, output)) continue;
                            Sound(name, own);
                            if (floatBlocks.Contains(b.Block)) floatPlays.Add(name);
                        }
                    }

                    void Sound(string name, TakeDataRef data)
                    {
                        byte[] wav = ReadAll(bank, data.DataId);
                        (Ample.Audio.Engine.StereoBuffer both, _) = Ample.Audio.Engine.ChannelAudio.Decode(wav);
                        takes[name] = Ample.Audio.Engine.ChannelAudio.IsStereo(wav) ? [both.Left, both.Right] : [both.Left];
                        if (floatFeeds.Contains(b.Block) && Ample.Audio.Engine.FloatTake.Is(wav))
                        {
                            (float[] fl, float[] fr, bool isStereo, int _) = Ample.Audio.Engine.FloatTake.Decode(wav);
                            floatMixes[name] = isStereo ? [fl, fr] : [fl];
                        }
                    }

                    log?.Invoke($"Pulse: {b.Block} plays from its take ({why})");
                }

                if (take.Data.FirstOrDefault(d => d.Role == "notes") is { } n) notes[b.Block] = ReadAll(bank, n.DataId);
                if (type == "tracker")
                {
                    BlockNode giver = doc.Blocks.First(x => x.Name == b.Block);
                    foreach (string output in SegmentPlanner.OutputsRead(doc, giver).Where(o => o.StartsWith("notes", StringComparison.Ordinal)))
                    {
                        if (take.Data.FirstOrDefault(d => d.Role == output) is { } own) notes[SegmentPlanner.OutputName(doc, giver, output)] = ReadAll(bank, own.DataId);
                    }

                    foreach (TakeDataRef control in take.Data.Where(d => d.Role.StartsWith("control", StringComparison.Ordinal)))
                    {
                        controls["~" + b.Block + "." + control.Role] = ReadAll(bank, control.DataId);
                    }
                }

                if (chooses && type == "follow")
                {
                    // the block it moves plays its take, and the planner still reads what moves it: from the take it was made with, so no sound is measured for it
                    foreach (TakeDataRef control in take.Data.Where(d => d.Role is "level" or "gate")) controls["~" + b.Block + "." + control.Role] = ReadAll(bank, control.DataId);
                }

                if (doc.Blocks.Any(x => x.Name == b.Block && x.Type == "curve"))
                {
                    foreach (TakeDataRef level in take.Data.Where(d => d.Role == "level")) controls["~" + b.Block + ".level"] = ReadAll(bank, level.DataId);
                }
            }

            if (hidden > 0) log?.Invoke($"Pulse: {hidden} takes are not read (under a take the session plays)");
        }

        PulseSession Opened()
        {
            TakebankSegmentDisk? kept = options.Keep ? new TakebankSegmentDisk(bank, SegmentPlanner.Rate, options.CacheBytes) : null;
            SegmentStore store = new(2L << 30, bar, maxSegmentBars: 1, disk: kept);
            SegmentPlanner planner = new(spec, doc, notes, bars, long.MaxValue / 4, PlannerStart.Checkpoint, new PlannerCheckpoints(), store, new StateLedger())
            {
                ProjectRoot = projectRoot,
                PortableKeys = options.CheckpointFolder is not null,
                TwinGuessFrames = options.Mode == PulseMode.Quick ? GuessSeconds * SegmentPlanner.Rate : 0,   // quick: a never-measured gm level is guessed, measured whole later
                LearnStates = true,
                AheadThreads = options.Threads(PulseCores.Physical, PulseCores.Logical) is { Threads: > 1 } ahead ? ahead.Threads : 0,
                Controls = controls,
                Disk = disk,
                MeasureMissingFollows = true,
                StreamLog = log,
                GivenFollows = early?.Given,
                SharedMeasures = early?.Measures,
                ApproximateGuessFrames = options.Mode == PulseMode.Dynamic ? GuessSeconds * SegmentPlanner.Rate : 0,   // after SharedMeasures: it guesses beside those
                Fingerprints = fingerprints,
                Takes = takes,
                FloatPlays = floatPlays,
                FloatMixes = floatMixes,
                FloatInstruments = chooses,
                LivePlugins = liveTrackers.Count > 0 ? (liveTrackers, racks!) : null,
                PluginPlays = plays,
                FloatDiskBytes = options.CacheBytes,
                FloatDisk = options.Keep ? Path.Combine(projectRoot, ".ample", "pulse-float") : null,   // the folder only where the 16-bit disk is used, with its limit
            };
            return new PulseSession(planner, store, disk, master, heard, options, songEnd, early, log);
        }
    }

    // whether a block of the song keeps float in every type (ample 3), by the song or by its own takes word; the older takes float (four types) needs its takes: the
    // planner runs those blocks in 16 bits, where a hot bus is cut
    private static bool FloatEverywhere(AmpleDocument doc, BlockNode block) => Ample.Audio.Engine.TakePrecision.BlockMode(
        Ample.Audio.Engine.TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true),
        block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value) == Ample.Audio.Engine.FloatMode.All;

    /// <summary>
    /// The blocks of a float song that play their take in quick, with the reason: a block the planner refuses would be silent there, and one that reads its whole input
    /// first (<see cref="ReadsAll"/>, a control from a follow) would play a guess. Every other block plays live. The planner itself is asked, with a silent take in the
    /// place of every other block, so nothing is rendered for the question.
    /// </summary>
    private static Dictionary<string, string> KeepsItsTake(
        SpecData spec, AmpleDocument doc, HashSet<string> heard, HashSet<string> floatBlocks, Dictionary<string, string> fromTake, HashSet<string> livePlugins, HashSet<string> liveTrackers,
        Dictionary<string, byte[]> notes, Dictionary<string, byte[]> controls, int bars, string projectRoot, CancellationToken token)
    {
        short[] none = new short[BuildEngine.Clock(doc).SamplesPerBar];
        BlockNode[] audio = [.. doc.Blocks.Where(b => !b.Skipped && heard.Contains(b.Name) && b.Type != "master"
            && spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Outputs.Any(IsSound))];
        Dictionary<string, string[]> names = audio.ToDictionary(b => b.Name, b => (string[])[.. NamesOf(b)], StringComparer.Ordinal);
        Dictionary<string, string> kept = new(StringComparer.Ordinal);
        foreach (BlockNode block in audio)
        {
            token.ThrowIfCancellationRequested();
            if (fromTake.ContainsKey(block.Name) || livePlugins.Contains(block.Name) || liveTrackers.Contains(block.Name) || HeardFrom(doc, block.Name).Overlaps(liveTrackers)) continue;
            string? why = null;
            if (floatBlocks.Contains(block.Name) && !FloatEverywhere(doc, block)) why = "keeps a float take";
            else if (SegmentPlanner.PlaysThroughPlugin(block.Type)) why = "its plugin plays in real time and cannot be worked out ahead";
            else if (Ample.Audio.Streaming.StreamingInstruments.Types.Contains(block.Type)) continue;   // its live form is known (TakeReason)
            else if (ReadsAll.Contains(block.Type)) why = "it needs all of its sound first";
            else if (block.ControlRefs.Any(c => doc.Blocks.Any(b => b.Name == c.Block && b.Type == "follow"))) why = "it is moved by a follow, which needs all of its sound first";
            why ??= Refusal(block);
            if (why is not null) kept[block.Name] = why;
        }

        // a take gives a live reader its main sound only: a block that reads another output of it plays its own take too
        bool more = true;
        while (more)
        {
            more = false;
            foreach (BlockNode reader in audio.Where(b => !fromTake.ContainsKey(b.Name) && !kept.ContainsKey(b.Name)))
            {
                if (reader.Froms.FirstOrDefault(f => !f.Disabled && OtherOutput(f)) is not { } line) continue;
                kept[reader.Name] = $"it reads {line.Block}.{line.Output}, which plays from its take";
                more = true;
            }
        }

        return kept;

        // a block with one sound has no other output, whatever the song or its template calls it
        bool OtherOutput(FromLine f) => (kept.ContainsKey(f.Block) || fromTake.ContainsKey(f.Block)) && f.Output is not ("audio" or "mix" or "mixed" or "out")
            && audio.FirstOrDefault(b => b.Name == f.Block) is { } from && spec.Templates[from.Type].Outputs.Count(IsSound) > 1
            && !Ample.Audio.Streaming.StreamingInstruments.PlaysOutput(from.Type, f.Output);

        static bool IsSound(PortSpec port) => port.Type == "audio" || port.Stream == "audio";

        IEnumerable<string> NamesOf(BlockNode block)
        {
            IReadOnlyList<string> read = SegmentPlanner.OutputsRead(doc, block);
            return read.Count == 0 ? [block.Name] : read.Select(o => SegmentPlanner.OutputName(doc, block, o)).Distinct(StringComparer.Ordinal);
        }

        string? Refusal(BlockNode block)
        {
            Dictionary<string, short[][]> others = audio.Where(b => b != block).SelectMany(b => names[b.Name]).ToDictionary(n => n, _ => (short[][])[none, none], StringComparer.Ordinal);
            SegmentPlanner planner = new(spec, doc, notes, bars, long.MaxValue / 4)
            {
                ProjectRoot = projectRoot,
                Controls = controls,
                MeasureMissingFollows = true,   // over the silent takes: a follow above is not what is asked
                Takes = others,
                FloatPlays = new HashSet<string>(others.Keys, StringComparer.Ordinal),
            };
            try
            {
                foreach (string name in names[block.Name])
                {
                    ApproximateResult made = planner.ApproxRange(name, 0, Math.Min(64, planner.Length(name)), 0, 1, null, token);
                    if (floatBlocks.Contains(block.Name) && made.FloatFrames is null) return "it has no live form with floats";
                }

                return null;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return "no live form: " + e.Message;
            }
        }
    }

    // blocks that are worked out from the whole of their input before the first frame is heard: a sound that is only there while it plays cannot give that
    private static readonly HashSet<string> ReadsAll = new(["follow", "normalize", "denoise", "vocoder", "reverse"], StringComparer.Ordinal);

    /// <summary>The trackers whose plugins play live in dynamic and quick; each is said, and so is why another one plays its take.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="heard">The blocks the master hears.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="racks">The running plugins.</param>
    /// <param name="log">Told what plays how.</param>
    /// <returns>The names.</returns>
    internal static HashSet<string> LiveTrackers(
        AmpleDocument doc, HashSet<string> heard, string projectRoot, Ample.Audio.Tracker.TrackerLiveRacks racks, Action<string>? log)
    {
        HashSet<string> live = new(StringComparer.Ordinal);
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "tracker" && !b.Skipped && heard.Contains(b.Name)))
        {
            if (Ample.Audio.Tracker.TrackerLive.TakeReason(block, projectRoot) is null) continue;   // no plugin of this machine: its twin is exact
            string? why = racks.WhyTake(block.Name) ?? Ample.Audio.Tracker.TrackerLive.WhyNotLive(block, projectRoot);
            why ??= racks.Allows?.Invoke(block.Name) == false ? "approximations are off for it" : null;
            why ??= doc.Blocks.FirstOrDefault(b => ReadsAll.Contains(b.Type) && !b.Skipped && heard.Contains(b.Name) && HeardFrom(doc, b.Name).Contains(block.Name)) is { } reader
                ? $"{reader.Name} ({reader.Type}) needs all of its sound first" : null;
            if (why is null) live.Add(block.Name);
            log?.Invoke($"Pulse: {block.Name}: " + (why is null ? Ample.Audio.Tracker.TrackerLive.ApproximateNote : "its plugins do not play live: " + why));
        }

        return live;
    }

    // the follows measured while the takes are made: those under which no block plays a take (the planner's frames of every block under them are what the session plays),
    // each on a planner of its own as FollowControl measures it, with the gm instruments of the song made beside them; their measures are shared with the session's planner
    private static Early EarlyFollows(
        SpecData spec, AmpleDocument doc, Dictionary<string, byte[]> notes, Dictionary<string, byte[]> controls, int bars, string projectRoot, PulseOptions options,
        CheckpointDisk disk, Dictionary<string, string> fromTake, HashSet<string> heard, Action<string>? log)
    {
        SegmentPlanner planner = new(spec, doc, new Dictionary<string, byte[]>(notes, StringComparer.Ordinal), bars, long.MaxValue / 4)
        {
            ProjectRoot = projectRoot,
            PortableKeys = options.CheckpointFolder is not null,
            Controls = new Dictionary<string, byte[]>(controls, StringComparer.Ordinal),
            Disk = disk,
            StreamLog = log,
        };
        CancellationTokenSource stop = new();
        Dictionary<string, Task<GivenFollow>> given = new(StringComparer.Ordinal);
        foreach (BlockNode follow in doc.Blocks.Where(b => b.Type == "follow" && !b.Skipped && heard.Contains(b.Name)))
        {
            if (HeardFrom(doc, follow.Name).Any(fromTake.ContainsKey)) continue;
            string name = follow.Name;
            given[name] = Task.Factory.StartNew(() => planner.MeasureFollowEarly(name, stop.Token), stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        HashSet<string> taken = new(fromTake.Keys, StringComparer.Ordinal);
        Task instruments = Task.Run(() => planner.PrepareInstruments(taken, Math.Max(1, Environment.ProcessorCount / 2), stop.Token), stop.Token);
        log?.Invoke($"Pulse: {given.Count} follows measured during the bake ({string.Join(", ", given.Keys)})");
        return new Early(stop, given, planner.SharedMeasures!, Task.WhenAll([.. given.Values, instruments]));
    }

    // what the bake spent per block (the render time the build reports, not when it ended: blocks run side by side): the notes and curves the start needs
    // apart from the takes the session plays, the slowest first
    private static string BakeTimes(BuildReport made, Dictionary<string, string> fromTake)
    {
        static string Of(IEnumerable<BlockResult> blocks) => string.Join(", ", blocks.Where(b => b.Seconds is > 0).OrderByDescending(b => b.Seconds).Take(8)
            .Select(b => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{b.Block} {b.Seconds:0.00} s")));
        BlockResult[] taken = [.. made.Blocks.Where(b => fromTake.ContainsKey(b.Block))], rest = [.. made.Blocks.Where(b => !fromTake.ContainsKey(b.Block))];
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Pulse: bake: {rest.Length} note and curve blocks {rest.Sum(b => b.Seconds ?? 0):0.00} s ({Of(rest)}); {taken.Length} takes {taken.Sum(b => b.Seconds ?? 0):0.00} s ({Of(taken)})");
    }

    // the early follows of one open: closing stops them and waits for them (a failure is the session's planner's to meet again: it measures that follow itself)
    private sealed class Early(CancellationTokenSource stop, Dictionary<string, Task<GivenFollow>> given, Ample.Audio.Streaming.TwinMeasures measures, Task work) : IDisposable
    {
        private int disposed;

        public IReadOnlyDictionary<string, Task<GivenFollow>> Given => given;

        public Ample.Audio.Streaming.TwinMeasures Measures => measures;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 1) return;
            stop.Cancel();
            try
            {
                work.Wait();
            }
            catch (AggregateException)
            {
                // a stopped or failed early follow: the session measures it again when it asks
            }

            stop.Dispose();
        }
    }

    /// <summary>
    /// The blocks the master hears that keep a float take (takes float, ample 3): the planner plays their take, as Build wrote it, and the master reads the float
    /// take of its input (<see cref="SegmentPlanner.FloatMixes"/>), so a float song gives the samples of Build in the segment modes too.
    /// </summary>
    /// <param name="doc">The song as the build reads it (<see cref="Ample.Language.AmpleVersions.ForBuild"/>).</param>
    /// <param name="heard">The blocks the master hears.</param>
    /// <param name="master">The master.</param>
    /// <returns>The names (empty for a 16-bit song).</returns>
    public static HashSet<string> FloatBlocks(AmpleDocument doc, HashSet<string> heard, string master)
    {
        ArgumentNullException.ThrowIfNull(doc);
        Ample.Audio.Engine.FloatMode mode = Ample.Audio.Engine.TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        int version = Ample.Language.AmpleVersions.Of(doc.Project);
        Dictionary<string, BlockNode> byName = doc.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // ample 3: an eq, bitcrusher, filter, deesser, width or duck is a float take only after a float take (Build keeps v0.3.0 here)
        bool Floats(BlockNode b, int depth)
        {
            if (!Ample.Audio.Engine.TakePrecision.MakesFloat(b, mode)) return false;
            if (!Ample.Audio.Engine.TakePrecision.NeedsFloatInput(b, version)) return true;
            try
            {
                return depth < 64 && byName.TryGetValue(SegmentPlanner.Input(b).Block, out BlockNode? before) && Floats(before, depth + 1);
            }
            catch (NotSupportedException)
            {
                return false;
            }
        }

        return [.. doc.Blocks.Where(b => !b.Skipped && b.Name != master && heard.Contains(b.Name) && Floats(b, 0)).Select(b => b.Name)];
    }

    /// <summary>
    /// Why the segment modes cannot play a song with a normalize the master hears, or null. A normalize and a denoise are played from a measurement of their whole input
    /// (<see cref="SegmentPlanner"/>, SegmentPlanner.Measured.cs); only a normalize with <c>limit on</c> has no live form (a look-ahead limiter over its whole input), so Exact
    /// never had a frame of it and Dynamic and Quick played an approximation without it. A normalize with <c>enabled off</c> passes its input on and is played.
    /// </summary>
    /// <param name="doc">The song as the build reads it (<see cref="Ample.Language.AmpleVersions.ForBuild"/>).</param>
    /// <returns>The reason, naming the first such block the master hears, or null.</returns>
    public static string? MeasuredRefusal(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string? master = doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name;
        if (master is null || IsMapped(doc)) return null;   // a song with later tempos plays what Build made of it
        HashSet<string> heard = HeardFrom(doc, master);
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && heard.Contains(b.Name) && b.Type == "normalize"))
        {
            string Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
            if (Ample.Audio.Streaming.StreamingEffects.MeasuredReason(block.Type, Value, false, 44100) is not null) return $"no normalize with limit on in Pulse ({block.Name})";
        }

        return null;
    }

    /// <summary>The name of the master whose tail the build makes (the last master that is not skipped, with <c>tail on</c>), or null.</summary>
    /// <param name="doc">The song as the build reads it (<see cref="Ample.Language.AmpleVersions.ForBuild"/>).</param>
    /// <returns>The block's name, or null.</returns>
    public static string? TailMaster(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        BlockNode? last = doc.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped);
        return last is not null && Ample.Audio.Engine.MasterTail.IsOn(last) ? last.Name : null;
    }

    /// <summary>
    /// Where the master's tail ends (<see cref="Ample.Audio.Engine.MasterTail.End"/>), read in pieces: a piece is made only while the end is not known, and an
    /// end is taken only when its whole quiet window was made, so the result is the one over the whole take.
    /// </summary>
    /// <param name="range">Frames [a, b) of the master (one or two channels).</param>
    /// <param name="songEnd">The first frame after the last bar.</param>
    /// <param name="length">The length of the master's take (the song and the tail bars).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="token">Stops the search.</param>
    /// <returns>The frame the take ends at.</returns>
    internal static long FindTailEnd(Func<long, long, float[][]> range, long songEnd, long length, int rate, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(range);
        long cap = Math.Min(length, songEnd + (long)Math.Round(Ample.Audio.Engine.MasterTail.CapSeconds * rate));
        if (songEnd >= cap) return Math.Min(songEnd, length);
        int window = Math.Max(1, (int)Math.Round(Ample.Audio.Engine.MasterTail.QuietSeconds * rate));
        int total = (int)(Math.Min(length, cap + window) - songEnd), chunk = Math.Max(4 * window, rate);   // a window that starts before the cap looks past it
        float[] left = new float[total], right = new float[total];
        int made = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int next = Math.Min(total, made + chunk);
            float[][] frames = range(songEnd + made, songEnd + next);
            Array.Copy(frames[0], 0, left, made, next - made);
            Array.Copy(frames.Length > 1 ? frames[1] : frames[0], 0, right, made, next - made);
            made = next;
            long end = Ample.Audio.Engine.MasterTail.EndFloat([left[..made], right[..made]], 0, rate);
            end = Math.Min(end, cap - songEnd);
            if (end + window <= made || made == total) return songEnd + end;
        }
    }

    // the blocks that feed the master, through audio, notes and control inputs
    private static HashSet<string> HeardFrom(AmpleDocument doc, string master, Dictionary<string, string>? played = null)
    {
        Dictionary<string, BlockNode> byName = [];
        foreach (BlockNode b in doc.Blocks) byName.TryAdd(b.Name, b);
        HashSet<string> seen = new(StringComparer.Ordinal) { master };
        Stack<string> open = new([master]);
        while (open.Count > 0)
        {
            string name = open.Pop();
            if (!byName.TryGetValue(name, out BlockNode? block) || (name != master && played is not null && played.ContainsKey(name))) continue;   // a take holds what is under it
            foreach (string from in block.Froms.Where(f => !f.Disabled).Select(f => f.Block).Concat(block.ControlRefs.Select(r => r.Block)))
            {
                if (seen.Add(from)) open.Push(from);
            }
        }

        return seen;
    }

    /// <summary>Gets why the master can never be played (making it was given up), or null.</summary>
    public string? Failure => jobs.Refused.TryGetValue(master, out Exception? why) ? why.Message : null;

    /// <summary>
    /// How much has to be played in before the frames at a place can be made: the bars of block chains not worked out yet, summed over the blocks (a block-bar counts as
    /// one, whatever it costs). It does not count the rendering of the first frames themselves. For a thread that is not the UI's or the audio device's.
    /// </summary>
    /// <param name="frame">The place.</param>
    /// <returns>The count, or null when it cannot be told.</returns>
    public long? WaitingWork(long frame)
    {
        try
        {
            if (closing.IsCancellationRequested) return null;
            return planner.Fork().WarmPlan(master, frame, Math.Min(Length, frame + Input.WindowFrames)).Sum(b => (long)b.Missing);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>Makes the exact frames of the whole song and keeps them (<c>pulse.keep</c>); for a thread of its own, after playing.</summary>
    /// <param name="token">Stops it.</param>
    public void KeepExact(CancellationToken token) => jobs.KeepExact(master, covered, token);

    /// <inheritdoc/>
    public void Dispose()
    {
        closing.Cancel();
        planner.StopBeside();
        early?.Dispose();
        attachment.Dispose();
        jobs.Dispose();   // before the wait: it stops a key pass the background work may stand in
        try
        {
            background.Wait();
        }
        catch (AggregateException)
        {
            // told when it happened
        }

        scheduler.Dispose();
        disk.Flush();
        closing.Dispose();
        foreach (PluginPlay play in planner.PluginPlays.Values) play.Dispose();   // last: nobody asks for a range any more. The next session can go on with the plugin
    }

    // the lines meant for a person; the per-unit ones stay inside
    private static Action<string>? Told(Action<string>? log) => log is null ? null : line =>
    {
        if (line.StartsWith("Pulse", StringComparison.Ordinal) || line.StartsWith("PULSE", StringComparison.Ordinal)) log(line);
    };

    private static byte[] ReadAll(Takebank bank, string dataId)
    {
        using Stream stream = bank.OpenData(dataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
