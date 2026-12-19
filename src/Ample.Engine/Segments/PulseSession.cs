using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>
/// A song opened for playing through the segment engine, with no build first (plan/pulse/quick-start.md): it builds only the notes and the curves, makes the
/// planner, the store and the jobs, and hands out the <see cref="SegmentInput"/> of the master for an audio thread to pull. It holds no UI and no device. How it
/// starts where the exact sound is not ready is the song's <see cref="PulseOptions"/>.
/// </summary>
public sealed class PulseSession : IDisposable
{
    private readonly SegmentScheduler scheduler;
    private readonly SegmentJobs jobs;
    private readonly IDisposable attachment;
    private readonly CancellationTokenSource closing = new();
    private readonly Task background;
    private readonly CheckpointDisk disk;
    private readonly string master;
    private readonly SegmentPlanner planner;

    private long tailEnd = -1;

    private PulseSession(SegmentPlanner planner, SegmentStore store, CheckpointDisk disk, string master, PulseOptions options, long? songEnd, Action<string>? log)
    {
        SongEnd = songEnd;
        this.disk = disk;
        this.master = master;
        this.planner = planner;
        Options = options;
        SampleRate = SegmentPlanner.Rate;
        Length = planner.Length(master);
        scheduler = new SegmentScheduler(2);
        jobs = new SegmentJobs(scheduler, store, planner, (block, from, to, obsolete) => planner.SegKey(block, from, to, obsolete)) { AdaptiveLog = Told(log) };
        jobs.AdaptiveLive = AdaptiveLiveOptions.From(options);
        (int threads, string? warning) = options.Threads(PulseCores.Physical, PulseCores.Logical);
        if (warning is not null) log?.Invoke(warning);
        // the rough sound too: two threads unless the song or the project asks for parallel rendering
        if (jobs.AdaptiveLive is { } rough && threads > 1) jobs.AdaptiveLive = rough with { Parallelism = threads };
        jobs.FeederFailed += (block, e) => log?.Invoke(jobs.AdaptiveLive is null
            ? $"Pulse: {block} cannot be played: {e.Message}"
            : $"Pulse: the exact sound of {block} cannot be made, so the approximation plays on: {e.Message}");
        long reserve = (long)options.BufferMilliseconds * SampleRate / 1000;   // pulse.buffer: the ring and the lead can hold it, so the start can reach it
        Input = new SegmentInput(store, (from, to, obsolete) => jobs.KeyOf(master, from, to, obsolete), Length, windowBars: 4, reserveFrames: reserve, floatSource: planner.FloatSourceOf(master));
        attachment = jobs.Attach(master, Input, [master], SegmentClass.Interactive, 0);

        // the follows and the checkpoint walk take seconds on a big song: play does not wait for them
        background = Task.Run(() =>
        {
            try
            {
                planner.MeasureFollows(closing.Token);
                if (options.Mode != PulseMode.Quick && !closing.IsCancellationRequested) jobs.StartCheckpointWalk();
                if (songEnd is { } end && !closing.IsCancellationRequested)
                {
                    // tail on: the exact frames after the last bar say where the build cuts its master take; play ends there
                    SegmentPlanner fork = planner.Fork();
                    long cut = FindTailEnd((a, b) => fork.Range(master, a, b), end, Length, SampleRate, closing.Token);
                    Interlocked.Exchange(ref tailEnd, cut);
                    Input.CutAt(cut);
                }
            }
            catch (OperationCanceledException)
            {
                // closed
            }
            catch (Exception e)
            {
                log?.Invoke("Pulse: the preparation in the background failed: " + e.Message);
            }
        });
    }

    /// <summary>Gets the frames of the master; pull them on the audio thread.</summary>
    public SegmentInput Input { get; }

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
    /// <returns>The session.</returns>
    public static async Task<PulseSession> OpenAsync(
        BuildEngine engine, Takebank bank, SpecData spec, AmpleDocument doc, string projectRoot, PulseOptions options,
        Ample.Audio.Engine.SampleFingerprints? fingerprints, Action<string>? log, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(doc);
        doc = Ample.Language.AmpleVersions.ForBuild(doc);   // the blocks of an older song as the build reads them
        ArgumentNullException.ThrowIfNull(options);
        string master = doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name ?? throw new NotSupportedException("the song has no master block");
        if (MeasuredRefusal(doc) is { } measured) throw new NotSupportedException(measured);
        string[] wanted = [.. doc.Blocks.SelectMany(b => b.Froms).Where(f => f.Input == "notes" && !f.Disabled).Select(f => f.Block)
            .Concat(doc.Blocks.Where(b => b.Type == "curve").Select(b => b.Name))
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
            .Select(b => (b.Name, Why: options.Mode == PulseMode.Exact
                ? SegmentPlanner.TakeReason(b, projectRoot, voiceBlocks, doc.Blocks)
                : Ample.Audio.Streaming.StreamingInstruments.TakeReason(b, projectRoot, voiceBlocks, doc.Blocks)))
            .Where(x => x.Why is not null).ToDictionary(x => x.Name, x => x.Why!, StringComparer.Ordinal);
        // takes float / ample 3: a block that keeps a float take plays that take (float samples do not fit the 16-bit steps of the planner); the master reads the float take of its input
        HashSet<string> floatBlocks = FloatBlocks(doc, heard, master);
        foreach (string name in floatBlocks) fromTake.TryAdd(name, "keeps a float take");
        string[] masterInputs = [.. doc.Blocks.First(b => b.Name == master).Froms.Where(f => !f.Disabled).Select(f => f.Block).Where(floatBlocks.Contains)];
        Dictionary<string, float[][]> floatMixes = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal), controls = new(StringComparer.Ordinal);
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal);
        if (wanted.Length > 0 || fromTake.Count > 0)
        {
            BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = [.. wanted.Union(fromTake.Keys)] }, token).ConfigureAwait(false);
            if (made.Blocks.FirstOrDefault(b => b.Status is "failed" or "skipped" or "cancelled" && !fromTake.ContainsKey(b.Block)) is { } no)
            {
                throw new InvalidOperationException($"{no.Block}: its notes could not be made");
            }

            foreach (BlockResult b in made.Blocks.Where(b => b.TakeId is not null))
            {
                TakeRecord take = bank.GetTake(b.TakeId!);
                // the sound of the block as the twin names it: a click's and a silence's audio is "out" inside (StreamingInstruments.PlaysOutput)
                string type = doc.Blocks.FirstOrDefault(x => x.Name == b.Block)?.Type ?? string.Empty;
                TakeDataRef? sound = take.Data.FirstOrDefault(d => Ample.Audio.Streaming.StreamingInstruments.PlaysOutput(type, d.Role))
                    ?? (floatBlocks.Contains(b.Block) ? take.Data.FirstOrDefault(d => d.Role is "mix" or "out") : null);
                if (fromTake.TryGetValue(b.Block, out string? why) && sound is { } audio)
                {
                    byte[] wav = ReadAll(bank, audio.DataId);
                    (Ample.Audio.Engine.StereoBuffer both, _) = Ample.Audio.Engine.ChannelAudio.Decode(wav);
                    takes[b.Block] = Ample.Audio.Engine.ChannelAudio.IsStereo(wav) ? [both.Left, both.Right] : [both.Left];
                    if (masterInputs.Contains(b.Block) && Ample.Audio.Engine.FloatTake.Is(wav))
                    {
                        (float[] fl, float[] fr, bool isStereo, int _) = Ample.Audio.Engine.FloatTake.Decode(wav);
                        floatMixes[b.Block] = isStereo ? [fl, fr] : [fl];
                    }

                    log?.Invoke($"Pulse: {b.Block} plays from its take ({why})");
                }

                if (take.Data.FirstOrDefault(d => d.Role == "notes") is { } n) notes[b.Block] = ReadAll(bank, n.DataId);
                if (doc.Blocks.Any(x => x.Name == b.Block && x.Type == "curve"))
                {
                    foreach (TakeDataRef level in take.Data.Where(d => d.Role == "level")) controls["~" + b.Block + ".level"] = ReadAll(bank, level.DataId);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        int bars = engine.SongBars(doc), bar = BuildEngine.Clock(doc).SamplesPerBar;
        // tail on (the build's rule, BuildEngine): the mixers, buses, the effects after them and the master are made over the song and the tail bars
        long? songEnd = TailMaster(doc) == master ? (long)bars * bar : null;
        if (songEnd is not null) bars += Ample.Audio.Engine.MasterTail.Bars(SegmentPlanner.Rate, bar);
        CheckpointDisk disk = new(Path.Combine(projectRoot, ".ample", "pulse-state"), 8L << 30);
        TakebankSegmentDisk? kept = options.Keep ? new TakebankSegmentDisk(bank, SegmentPlanner.Rate, options.CacheBytes) : null;
        SegmentStore store = new(2L << 30, bar, maxSegmentBars: 1, disk: kept);
        SegmentPlanner planner = new(spec, doc, notes, bars, long.MaxValue / 4, PlannerStart.Checkpoint, new PlannerCheckpoints(), store, new StateLedger())
        {
            ProjectRoot = projectRoot,
            LearnStates = true,
            AheadThreads = options.Threads(PulseCores.Physical, PulseCores.Logical) is { Threads: > 1 } ahead ? ahead.Threads : 0,
            Controls = controls,
            Disk = disk,
            MeasureMissingFollows = true,
            Fingerprints = fingerprints,
            Takes = takes,
            FloatPlays = floatBlocks,
            FloatMixes = floatMixes,
            FloatDiskBytes = options.CacheBytes,
            FloatDisk = options.Keep ? Path.Combine(projectRoot, ".ample", "pulse-float") : null,   // the folder only where the 16-bit disk is used, with its limit
        };
        return new PulseSession(planner, store, disk, master, options, songEnd, log);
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
        if (master is null) return null;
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
    internal static long FindTailEnd(Func<long, long, short[][]> range, long songEnd, long length, int rate, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(range);
        long cap = Math.Min(length, songEnd + (long)Math.Round(Ample.Audio.Engine.MasterTail.CapSeconds * rate));
        if (songEnd >= cap) return Math.Min(songEnd, length);
        int window = Math.Max(1, (int)Math.Round(Ample.Audio.Engine.MasterTail.QuietSeconds * rate));
        int total = (int)(Math.Min(length, cap + window) - songEnd), chunk = Math.Max(4 * window, rate);   // a window that starts before the cap looks past it
        short[] left = new short[total], right = new short[total];
        int made = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int next = Math.Min(total, made + chunk);
            short[][] frames = range(songEnd + made, songEnd + next);
            Array.Copy(frames[0], 0, left, made, next - made);
            Array.Copy(frames.Length > 1 ? frames[1] : frames[0], 0, right, made, next - made);
            made = next;
            long end = Ample.Audio.Engine.MasterTail.End([left[..made], right[..made]], 0, rate);
            end = Math.Min(end, cap - songEnd);
            if (end + window <= made || made == total) return songEnd + end;
        }
    }

    // the blocks that feed the master, through audio, notes and control inputs
    private static HashSet<string> HeardFrom(AmpleDocument doc, string master)
    {
        Dictionary<string, BlockNode> byName = [];
        foreach (BlockNode b in doc.Blocks) byName.TryAdd(b.Name, b);
        HashSet<string> seen = new(StringComparer.Ordinal) { master };
        Stack<string> open = new([master]);
        while (open.Count > 0)
        {
            if (!byName.TryGetValue(open.Pop(), out BlockNode? block)) continue;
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
    public void KeepExact(CancellationToken token) => jobs.KeepExact(master, Length, token);

    /// <inheritdoc/>
    public void Dispose()
    {
        closing.Cancel();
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
