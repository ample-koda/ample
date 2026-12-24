using System.Runtime.CompilerServices;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>The storage overview and the clean-up for the studio: dry run first, then a background run with progress events that can be cancelled.</summary>
internal static class StorageApi
{
    private static readonly ConditionalWeakTable<ProjectSession, Runner> Runners = [];
    private static readonly ConditionalWeakTable<ProjectSession, OverviewMemo> OverviewMemos = [];
    private const long OverviewMemoMilliseconds = 15_000;

    private sealed class OverviewMemo
    {
        public object? Result;
        public long At;
        public string State = string.Empty;
        public bool Refreshing;
    }

    /// <summary>The state of the single clean-up that may run at a time.</summary>
    private sealed class Runner
    {
        public readonly object Lock = new();
        public CancellationTokenSource? Cancel;
        public Task? Task;
        public string State = "idle";
        public StorageProgress Progress = new(0, 0, 0, 0);
        public string? Error;
        public string Fingerprint = string.Empty;
    }

    private static StorageService Service(ProjectSession s) => new(s.Bank, s.Root, Path.Combine(s.Root, ".ample", "history.db"), s.Clock);

    /// <summary>Formats a number of bytes (12.4 GB).</summary>
    public static string Size(long b) => b >= GbBytes ? $"{b / (double)GbBytes:0.0} GB" : b >= 1024L * 1024 ? $"{b / (1024.0 * 1024):0} MB" : $"{Math.Max(0, b / 1024)} KB";

    private const long GbBytes = 1024L * 1024 * 1024;

    /// <summary>How many blocks a build of this project renders at once.</summary>
    private static int Workers(ProjectSession s) => Ample.Engine.Engine.BuildParallelism.Effective(0, Ample.Engine.Engine.BuildParallelism.OfProject(s.Root));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProjectSession, EstimateMemory> EstimateMemories = new();

    /// <summary>
    /// The estimate for a build, from the memory of the last one when it was made for the same song text, intent, range and block a moment ago: the page asks for the
    /// estimate first and the build that follows needs it again, and the plan-only pass (a scan of the takes) is then done once. Any build or clean-up forgets it.
    /// </summary>
    public static async Task<BuildEstimateReport> EstimateRememberedAsync(ProjectSession s, string key, Func<Task<BuildEstimateReport>> make)
    {
        EstimateMemory memory = EstimateMemories.GetOrCreateValue(s);
        DateTimeOffset now = s.Clock.UtcNow;
        if (memory.TryGet(key, now, out BuildEstimateReport? kept) && kept is not null)
        {
            return kept;
        }

        BuildEstimateReport made = await make().ConfigureAwait(false);
        memory.Put(key, made, now);
        return made;
    }

    /// <summary>Forgets the remembered estimate: the takes changed (a build, a clean-up).</summary>
    public static void ForgetEstimate(ProjectSession s) => EstimateMemories.GetOrCreateValue(s).Clear();

    /// <summary>Works out the estimate of a build (a plan-only pass that lists the blocks that have to render) and whether it fits on the drive.</summary>
    public static async Task<BuildEstimateReport> EstimateAsync(ProjectSession s, Ample.Language.AmpleDocument parsed, IReadOnlyList<Ample.Audio.Engine.IBlockRenderer> renderers, Ample.Engine.Control.ControlService control, string intent, Ample.Engine.Engine.BarRange? range, string? only, CancellationToken ct)
    {
        Ample.Engine.Engine.BuildReport plan = await s.Engine.BuildAsync(parsed, new Ample.Engine.Engine.BuildOptions(intent, range, only, 0, renderers, null, control, null, null) { PlanOnly = true }, ct).ConfigureAwait(false);
        HashSet<string> rendering = [.. plan.Blocks.Where(b => BuildStats.WillRender(b.Status)).Select(b => b.Block)];   // a waiting block renders after its stale input does
        int waiting = plan.Blocks.Count(b => b.Status == "waiting");
        IReadOnlyList<RenderStep> steps = BuildStats.StepsOf(parsed.Blocks.Select(b => (b.Name, b.Type, (IReadOnlyList<string>)[.. b.Froms.Select(f => f.Block)])), rendering);
        // a range build makes every block over the whole song (BuildEngine, range-cut) and only cuts the master: the plan above already counts the takes a full
        // build left (same plans), so what renders is the whole song
        double seconds = s.Engine.SongSeconds(parsed);

        BuildEstimate estimate = BuildStats.Load(s.Root).Estimate(steps, seconds, Workers(s));
        StorageService service = Service(s);
        long free = 0;
        try
        {
            string folder = service.Settings.DataPath ?? Path.Combine(s.Root, ".ample");
            free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            free = long.MaxValue;   // an unknown drive is not a reason to refuse
        }

        // a small build never needs the check; a big one needs its bytes and a margin
        bool fits = estimate.Bytes < 50L * 1024 * 1024 || free >= (long)(estimate.Bytes * 1.2);
        long reclaimable = fits ? 0 : service.Overview().ReclaimableBytes;
        string text = estimate.Blocks == 0
            ? "Nothing to render: every block is cached."
            : $"{estimate.Blocks} block(s) to render: about {Size(estimate.Bytes)} and {BuildStats.Pretty(estimate.Seconds)} ({(estimate.Basis == "learned" ? $"from {estimate.Builds} earlier build(s)" : "a first guess, it gets better with every build")}).";
        // a waiting block renders only if the block before it comes out different: the plan cannot know, so the numbers are the worst case
        if (waiting > 0 && estimate.Blocks > 0)
        {
            text += $" {waiting} of them only render if the block before them changes the sound, so this is the most it can be.";
        }

        return new BuildEstimateReport(estimate, free, reclaimable, fits, text);
    }

    /// <summary>Learns from a finished build: the real size of every block that rendered and the time the build took.</summary>
    public static void RecordBuild(ProjectSession s, Ample.Language.AmpleDocument parsed, Ample.Engine.Engine.BuildReport report, double elapsedSeconds)
    {
        try
        {
            Dictionary<string, string> types = [];
            foreach (Ample.Language.BlockNode block in parsed.Blocks)
            {
                types[block.Name] = block.Type;
            }

            List<(string Type, long Bytes)> rendered = [.. report.Blocks.Where(b => b.Status == "rendered" && b.TakeId is not null).Select(b => (types.GetValueOrDefault(b.Block, "mixer"), s.Bank.SizeOfTake(b.TakeId!)))];
            BuildStats stats = BuildStats.Load(s.Root);
            HashSet<string> done = [.. report.Blocks.Where(b => b.Status == "rendered").Select(b => b.Block)];
            IReadOnlyList<RenderStep> steps = BuildStats.StepsOf(parsed.Blocks.Select(b => (b.Name, b.Type, (IReadOnlyList<string>)[.. b.Froms.Select(f => f.Block)])), done);
            double songSeconds = Math.Max(1, s.Engine.SongSeconds(parsed));
            List<Ample.Engine.Engine.BlockResult> renderedBlocks = [.. report.Blocks.Where(b => b.Status == "rendered" && b.TakeId is not null)];
            if (renderedBlocks.Count > 0 && renderedBlocks.All(b => b.Seconds is not null))
            {
                // every block says how long it really worked: learn a pace per block type from that (waiting and the guessed concurrency play no part)
                stats.Record([.. renderedBlocks.Select(b => (types.GetValueOrDefault(b.Block, "mixer"), s.Bank.SizeOfTake(b.TakeId!), b.Seconds!.Value))], songSeconds);
            }
            else
            {
                stats.Record(rendered, songSeconds, elapsedSeconds, stats.Concurrency(steps, Workers(s)));   // an older report has no times: how many blocks really ran at once decides how much work the elapsed time stands for
            }
        }
        catch (Exception ex) when (ex is IOException or AmpleException)
        {
            // learning is optional
        }
    }

    /// <summary>Gets the overview, the settings and the state of a running clean-up.</summary>
    public static object Overview(ProjectSession s)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        OverviewMemo memo = OverviewMemos.GetOrCreateValue(s);
        lock (memo)
        {
            // adding up a big takebank takes seconds and the page asks at every start: the answer is kept for a short while, and dropped when a clean-up changes state or the options are saved
            long now = Environment.TickCount64;
            if (memo.Result is not null && memo.State == runner.State && runner.State != "running")
            {
                if (now - memo.At < OverviewMemoMilliseconds) return memo.Result;

                // an older answer is given at once and made again in the background, so the page never waits for the adding up after the first time
                if (!memo.Refreshing)
                {
                    memo.Refreshing = true;
                    _ = Task.Run(() => { try { Refresh(s, memo); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException) { } finally { lock (memo) memo.Refreshing = false; } });
                }

                return memo.Result;
            }

            StorageService service = Service(s);
            IReadOnlyList<(string DataId, long Bytes)> plain = service.PlainBlobs();
            object result = new
            {
                overview = service.Overview(),
                settings = StorageSettings.LoadProject(s.Root),
                clean = State(runner),
                plain = new { files = plain.Count, bytes = plain.Sum(p => p.Bytes) },
            };
            memo.Result = result;
            memo.At = now;
            memo.State = runner.State;
            return result;
        }
    }

    /// <summary>Adds up the takebank once in the background when the project opens, so the first request of the page is not the one that waits.</summary>
    public static void Warm(ProjectSession s) => _ = Task.Run(() => { try { Overview(s); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException) { } });

    private static void Refresh(ProjectSession s, OverviewMemo memo)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        StorageService service = Service(s);
        IReadOnlyList<(string DataId, long Bytes)> plain = service.PlainBlobs();
        object result = new
        {
            overview = service.Overview(),
            settings = StorageSettings.LoadProject(s.Root),
            clean = State(runner),
            plain = new { files = plain.Count, bytes = plain.Sum(p => p.Bytes) },
        };
        lock (memo)
        {
            memo.Result = result;
            memo.At = Environment.TickCount64;
            memo.State = runner.State;
        }
    }

    /// <summary>Forgets the kept overview (the options changed, so the next answer is made again).</summary>
    public static void ForgetOverview(ProjectSession s)
    {
        ForgetEstimate(s);
        OverviewMemo memo = OverviewMemos.GetOrCreateValue(s);
        lock (memo)
        {
            memo.Result = null;
        }
    }

    /// <summary>Makes the dry run: exactly what a clean-up would do, with its fingerprint.</summary>
    public static object Plan(ProjectSession s, IReadOnlySet<string>? reasons, bool includeTemp)
    {
        StorageService service = Service(s);
        List<(string Path, long Bytes)> temp = includeTemp ? TempFolders(s) : [];
        StorageCleanPlan plan = service.Plan(reasons, temp);
        return new { plan = new { plan.Bytes, plan.ByReason, plan.ByBlock, plan.ProtectedBytes, plan.FreeBefore, plan.FreeAfter, plan.TempBytes, plan.Fingerprint, takes = plan.TakeIds.Count, blobs = plan.DataIds.Count, tempItems = plan.TempFolders.Count } };
    }

    /// <summary>Starts the clean-up of a dry run (the fingerprint must still match, so what was shown is what is done).</summary>
    public static object Start(ProjectSession s, IReadOnlySet<string>? reasons, bool includeTemp, string fingerprint, Action<string, object> publish)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        lock (runner.Lock)
        {
            if (runner.State == "running")
            {
                throw new AmpleException("AMP5602", "A clean-up is already running.");
            }

            StorageService service = Service(s);
            List<(string Path, long Bytes)> temp = includeTemp ? TempFolders(s) : [];
            StorageCleanPlan plan = service.Plan(reasons, temp);
            if (!string.Equals(plan.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5602", "What would be cleaned up changed since the dry run. Review the dry run again, then accept it.");
            }

            runner.Cancel = new CancellationTokenSource();
            runner.State = "running";
            runner.Error = null;
            runner.Fingerprint = fingerprint;
            runner.Progress = new StorageProgress(0, plan.TakeIds.Count + plan.DataIds.Count + temp.Count, 0, plan.Bytes + plan.TempBytes);
            CancellationToken token = runner.Cancel.Token;
            runner.Task = Task.Run(async () =>
            {
                try
                {
                    Progress<StorageProgress> progress = new(p =>
                    {
                        runner.Progress = p;
                        publish("storage.progress", new { p.Done, p.Total, p.Bytes, p.TotalBytes });
                    });
                    StorageProgress result = await service.RunAsync(plan, progress, token).ConfigureAwait(false);
                    long tempFreed = 0;
                    foreach ((string path, long bytes) in temp)
                    {
                        token.ThrowIfCancellationRequested();
                        if (StorageTemp.Delete(s.Root, path))
                        {
                            tempFreed += bytes;
                        }
                    }

                    runner.Progress = new StorageProgress(result.Total + temp.Count, result.Total + temp.Count, result.Bytes + tempFreed, plan.Bytes + plan.TempBytes);
                    runner.State = "done";
                }
                catch (OperationCanceledException)
                {
                    runner.State = "cancelled";
                }
                catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
                {
                    runner.State = "failed";
                    runner.Error = ex.Message;
                }

                publish("storage.done", new { state = runner.State, runner.Progress.Bytes, error = runner.Error });
            });
        }

        return new { started = true };
    }

    /// <summary>Starts compressing the plain WAV takes in place (lossless) in the background, with the same progress and cancel as a clean-up.</summary>
    public static object StartCompress(ProjectSession s, Action<string, object> publish)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        lock (runner.Lock)
        {
            if (runner.State == "running")
            {
                throw new AmpleException("AMP5602", "A clean-up is already running.");
            }

            StorageService service = Service(s);
            IReadOnlyList<(string DataId, long Bytes)> plain = service.PlainBlobs();
            runner.Cancel = new CancellationTokenSource();
            runner.State = "running";
            runner.Error = null;
            runner.Progress = new StorageProgress(0, plain.Count, 0, plain.Sum(p => p.Bytes));
            CancellationToken token = runner.Cancel.Token;
            runner.Task = Task.Run(async () =>
            {
                try
                {
                    Progress<StorageProgress> progress = new(p =>
                    {
                        runner.Progress = p;
                        publish("storage.progress", new { p.Done, p.Total, p.Bytes, p.TotalBytes });
                    });
                    runner.Progress = await service.CompressAsync(progress, token).ConfigureAwait(false);
                    runner.State = "done";
                }
                catch (OperationCanceledException)
                {
                    runner.State = "cancelled";
                }
                catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
                {
                    runner.State = "failed";
                    runner.Error = ex.Message;
                }

                publish("storage.done", new { state = runner.State, runner.Progress.Bytes, error = runner.Error });
            });
        }

        return new { started = true, files = Service(s).PlainBlobs().Count };
    }

    /// <summary>Moves the take data to another folder or drive in the background (empty path: back into the project).</summary>
    public static object StartMove(ProjectSession s, string? path, Action<string, object> publish)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        lock (runner.Lock)
        {
            if (runner.State == "running")
            {
                throw new AmpleException("AMP5602", "A clean-up is already running.");
            }

            StorageService service = Service(s);
            runner.Cancel = new CancellationTokenSource();
            runner.State = "running";
            runner.Error = null;
            runner.Progress = new StorageProgress(0, 0, 0, 0);
            CancellationToken token = runner.Cancel.Token;
            runner.Task = Task.Run(async () =>
            {
                try
                {
                    Progress<StorageProgress> progress = new(p =>
                    {
                        runner.Progress = p;
                        publish("storage.progress", new { p.Done, p.Total, p.Bytes, p.TotalBytes });
                    });
                    runner.Progress = await service.MoveAsync(path, progress, token).ConfigureAwait(false);
                    runner.State = "done";
                }
                catch (OperationCanceledException)
                {
                    runner.State = "cancelled";
                }
                catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
                {
                    runner.State = "failed";
                    runner.Error = ex.Message;
                }

                publish("storage.done", new { state = runner.State, runner.Progress.Bytes, error = runner.Error });
            });
        }

        return new { started = true };
    }

    /// <summary>Asks the running clean-up to stop (between items, leaving a consistent store).</summary>
    public static object Cancel(ProjectSession s)
    {
        Runner runner = Runners.GetOrCreateValue(s);
        runner.Cancel?.Cancel();
        return State(runner);
    }

    /// <summary>Gets the state of the clean-up.</summary>
    public static object Status(ProjectSession s) => State(Runners.GetOrCreateValue(s));

    private static object State(Runner r) => new { r.State, r.Progress.Done, r.Progress.Total, r.Progress.Bytes, r.Progress.TotalBytes, r.Error };

    /// <summary>Temporary working folders that may go: temporary files and the files of finished AI tasks, when untouched for a day (see <see cref="StorageTemp"/>).</summary>
    private static List<(string Path, long Bytes)> TempFolders(ProjectSession s)
    {
        HashSet<string> open = [];
        bool unknown = false;
        try
        {
            AssistantSessionStore store = new(s.Root);
            foreach (AssistantSession session in store.List())
            {
                foreach (AssistantTaskSnapshot task in store.SavedTasks(session.Id))
                {
                    // an unapplied proposal can still be resumed or applied: its working folder stays until it is applied, rejected or cancelled
                    if (!task.Applied && task.Status is not ("accepted" or "rejected" or "cancelled" or "deleted"))
                    {
                        open.Add(task.Id);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or AmpleException or InvalidOperationException)
        {
            unknown = true;   // cannot tell which tasks are open: leave every AI folder alone
        }

        return StorageTemp.List(s.Root, DateTime.UtcNow, name => unknown || open.Any(id => name.StartsWith(id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>What the takebank and the working folders use and the state of a clean-up. (GET /api/storage)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetOverview(ProjectSession s)
    {
        return Ok(StorageApi.Overview(s));
    }

    /// <summary>The dry run of a clean-up. (POST /api/storage/plan)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PlanClean(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(StorageApi.Plan(s, StorageReasons(b), !(b.TryGetProperty("includeTemp", out JsonElement t) && t.ValueKind == JsonValueKind.False)));
    }

    /// <summary>Starts the clean-up of a dry run in the background. (POST /api/storage/clean)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> StartClean(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        bool includeTemp = !(b.TryGetProperty("includeTemp", out JsonElement t) && t.ValueKind == JsonValueKind.False);
        return Ok(StorageApi.Start(s, StorageReasons(b), includeTemp, Str(b, "fingerprint"), (name, data) => events.Publish(name, data)));
    }

    /// <summary>Compresses the plain WAV takes of the project in place, in the background. (POST /api/storage/compress)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static IResult Compress(ProjectSession s, EventBus events)
    {
        return Ok(StorageApi.StartCompress(s, (name, data) => events.Publish(name, data)));
    }

    /// <summary>Moves the take data to another folder or drive in the background. (POST /api/storage/move)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Move(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        return Ok(StorageApi.StartMove(s, Opt(b, "path"), (name, data) => events.Publish(name, data)));
    }

    /// <summary>The folders outside the project that it names, and what the person decided about each on this computer. (GET /api/storage/folders)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Folders(ProjectSession s)
    {
        IReadOnlyList<StorageFolder> folders = StorageFolders.List(s.Root);
        return Ok(new { pending = folders.Any(f => f.Use == StorageFolderUse.Pending), folders });
    }

    /// <summary>Keeps what the person decided about those folders, on this computer. (POST /api/storage/folders)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request: <c>choices</c>, each with <c>path</c>, <c>use</c> (accept, replace or project) and <c>target</c>.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DecideFolders(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        if (!b.TryGetProperty("choices", out JsonElement list) || list.ValueKind != JsonValueKind.Array) throw new AmpleException("AMP5285", "The field 'choices' is required.");
        List<StorageFolderChoice> choices = [];
        foreach (JsonElement e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) throw new AmpleException("AMP5285", "Each choice is an object with path and use.");
            StorageFolderUse use = Str(e, "use") switch
            {
                "accept" => StorageFolderUse.Accept,
                "replace" => StorageFolderUse.Replace,
                "project" => StorageFolderUse.Project,
                _ => throw new AmpleException("AMP5285", "The field 'use' is accept, replace or project."),
            };
            choices.Add(new StorageFolderChoice(Str(e, "path"), use, Opt(e, "target")));
        }

        StorageFolders.Decide(s.Root, choices);
        StorageApi.ForgetOverview(s);
        return Folders(s);
    }

    /// <summary>The state and progress of the clean-up. (GET /api/storage/status)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetStatus(ProjectSession s)
    {
        return Ok(StorageApi.Status(s));
    }

    /// <summary>Stops a running clean-up between items. (POST /api/storage/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult CancelClean(ProjectSession s)
    {
        return Ok(StorageApi.Cancel(s));
    }

    /// <summary>Changes the storage options of the project. (POST /api/storage/settings)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveSettings(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        StorageSettings now = StorageSettings.LoadForChange(s.Root), used = StorageSettings.Load(s.Root);
        double Num(string n, double d) => b.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : d;
        string? Txt(string n, string? d) => b.TryGetProperty(n, out JsonElement v) ? (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } x ? x : null) : d;
        StorageSettings next = new(
            Math.Clamp(Num("softLimitGb", now.SoftLimitGb), 0, 100_000), (int)Math.Clamp(Num("keepSuperseded", now.KeepSuperseded), 0, 50),
            (int)Math.Clamp(Num("keepMinutes", now.KeepMinutes), 0, 100_000),
            Txt("dataPath", now.DataPath), Txt("archivePath", now.ArchivePath), Txt("intermediates", now.Intermediates) == "wav" ? "wav" : "compressed",
            !(b.TryGetProperty("silenceRuns", out JsonElement sr) && sr.ValueKind == JsonValueKind.False) && now.SilenceRuns)
        {
            MovingFrom = now.MovingFrom,   // not an option of the page: a move that did not finish still needs them
        };
        next = next with { DataPath = Changed(next.DataPath, now.DataPath, used.DataPath), ArchivePath = Changed(next.ArchivePath, now.ArchivePath, used.ArchivePath) };
        next.Save(s.Root);
        StorageApi.ForgetOverview(s);
        return Ok(new { settings = next });
    }

    // a page sends back what it showed: the folder of the project or the one used in its place, perhaps without a space at the end. That is no change,
    // and the text of the project stays, so what the person decided about it (or did not decide yet) stays too
    private static string? Changed(string? next, string? before, string? used) =>
        next is not null && before is not null && (StorageFolders.IsSame(next, before) || (used is not null && StorageFolders.IsSame(next, used))) ? before : next;

    private static HashSet<string>? StorageReasons(JsonElement body) =>
        body.TryGetProperty("reasons", out JsonElement r) && r.ValueKind == JsonValueKind.Array
            ? [.. r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
            : null;
}

/// <summary>The estimate of a build together with the room on the drive.</summary>
/// <param name="Estimate">Blocks, bytes and seconds.</param>
/// <param name="FreeBytes">Free space of the drive of the takebank.</param>
/// <param name="ReclaimableBytes">What a clean-up could give back (only worked out when the build does not fit).</param>
/// <param name="Fits">Whether it fits (a small build always does).</param>
/// <param name="Text">A sentence for the person.</param>
internal sealed record BuildEstimateReport(BuildEstimate Estimate, long FreeBytes, long ReclaimableBytes, bool Fits, string Text);

/// <summary>The last estimate of a build with what it was made for; it stays for a few seconds only.</summary>
internal sealed class EstimateMemory
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);
    private readonly object gate = new();
    private string? key;
    private BuildEstimateReport? report;
    private DateTimeOffset at;

    public bool TryGet(string wanted, DateTimeOffset now, out BuildEstimateReport? found)
    {
        lock (gate)
        {
            bool fresh = key == wanted && report is not null && now - at <= Lifetime && now >= at;
            found = fresh ? report : null;
            return fresh;
        }
    }

    public void Put(string made, BuildEstimateReport value, DateTimeOffset now)
    {
        lock (gate)
        {
            key = made;
            report = value;
            at = now;
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            key = null;
            report = null;
        }
    }
}
