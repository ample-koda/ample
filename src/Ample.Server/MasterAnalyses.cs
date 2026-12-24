using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Plugins;
using Ample.Plugins.Analysis;

namespace Ample.Server;

/// <summary>What to analyse.</summary>
/// <param name="Path">The song.</param>
/// <param name="TakeId">The take.</param>
/// <param name="Stale">Whether the song changed since that take was built.</param>
/// <param name="Kinds">The analyses, in order.</param>
/// <param name="OptionsJson">The options, made by the server (never text of the request).</param>
/// <param name="Plugin">The approved plugin, or null for the built-in analysers.</param>
internal sealed record MasterAnalysisRequest(string Path, string TakeId, bool Stale, IReadOnlyList<string> Kinds, string OptionsJson, DiscoveredPlugin? Plugin);

/// <summary>
/// The analysis jobs of one project: at most one runs at a time, each has a limit on the size and length of the audio and on its time, and it can be stopped. A job
/// counts as running until its work really ended, so a stopped one never overlaps the next. The last few finished jobs are kept in memory for the page.
/// </summary>
internal sealed class MasterAnalyses(ProjectSession s) : IAsyncDisposable
{
    private const int KeptJobs = 8;
    private readonly object gate = new();
    private readonly List<Job> jobs = [];
    private bool closed;

    /// <summary>Gets or sets how much audio one job may read.</summary>
    internal AnalysisLimits Limits { get; set; } = new(256L * 1024 * 1024, 600);

    /// <summary>Gets or sets how long one job may take.</summary>
    internal TimeSpan TimeLimit { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the built-in analysers (tests put their own in).</summary>
    internal IReadOnlyList<IAnalyzer> Analyzers { get; set; } = BuiltInAnalyzers.All;

    /// <summary>Gets or sets the file of the plugin approvals (null: the one of this machine).</summary>
    internal string? Approvals { get; set; }

    /// <summary>Starts a job.</summary>
    /// <param name="request">What to analyse.</param>
    /// <returns>The state of the job.</returns>
    /// <exception cref="AmpleException">AMP5345 when one is still running.</exception>
    internal object Start(MasterAnalysisRequest request)
    {
        lock (gate)
        {
            if (closed) throw new AmpleException("AMP5243", "The project is closing.");
            if (jobs.Any(j => j.Running)) throw new AmpleException("AMP5345", "An analysis of this project is still running. Stop it or wait until it is done.");
            Job job = new(request);
            jobs.Add(job);
            if (jobs.Count > KeptJobs) jobs.RemoveAt(0);
            job.Work = Task.Run(() => RunAsync(job));   // RunAsync ends every way in the state of the job, and DisposeAsync waits for it
            return View(job);
        }
    }

    /// <summary>The state of a job.</summary>
    /// <param name="id">The job, or empty for the newest.</param>
    /// <returns>The state, or null when there is no job yet and none was named.</returns>
    /// <exception cref="AmpleException">AMP5349 for an unknown job.</exception>
    internal object? Status(string id)
    {
        lock (gate)
        {
            return id.Length == 0 ? jobs.Count == 0 ? null : View(jobs[^1]) : View(Find(id));
        }
    }

    /// <summary>Stops a job. A job that is done stays as it is.</summary>
    /// <param name="id">The job.</param>
    /// <returns>Its state.</returns>
    /// <exception cref="AmpleException">AMP5349 for an unknown job.</exception>
    internal object Cancel(string id)
    {
        Job job;
        lock (gate)
        {
            job = Find(id);
            if (job.Running) job.State = "stopping";
        }

        job.Stop.Cancel();   // outside the lock: it runs what waits on the token
        lock (gate)
        {
            return View(job);
        }
    }

    /// <summary>Stops what runs and waits for it, so nothing reads the takebank of a closed project.</summary>
    /// <returns>When it ended.</returns>
    public async ValueTask DisposeAsync()
    {
        Job[] running;
        lock (gate)
        {
            closed = true;
            running = [.. jobs.Where(j => j.Running)];
        }

        foreach (Job job in running)
        {
            await job.Stop.CancelAsync().ConfigureAwait(false);
            await job.Work.ConfigureAwait(false);
        }
    }

    private Job Find(string id) => jobs.Find(j => j.Id == id) ?? throw new AmpleException("AMP5349", "There is no analysis with that id.");

    private async Task RunAsync(Job job)
    {
        using CancellationTokenSource late = new(TimeLimit);
        using CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(job.Stop.Token, late.Token);
        (string State, string? Code, string? Error) end = ("done", null, null);
        try
        {
            AnalysisService service = new(s.Bank, s.Root, Analyzers);
            foreach (string kind in job.Request.Kinds)
            {
                both.Token.ThrowIfCancellationRequested();
                lock (gate) job.Kind = kind;
                void Progress(double fraction)
                {
                    lock (gate) job.Fraction = fraction;
                }

                AnalysisRecord made = job.Request.Plugin is { } plugin
                    ? await service.AnalyzeWithPluginAsync(
                        s.Plugins, plugin, job.Request.TakeId, kind, job.Request.OptionsJson, Limits, TimeLimit, Progress, both.Token, Approvals).ConfigureAwait(false)
                    : service.Analyze(job.Request.TakeId, kind, job.Request.OptionsJson, Limits, Progress, both.Token);
                using JsonDocument json = JsonDocument.Parse(made.Json);
                lock (gate)
                {
                    job.Results.Add(new { kind, analyser = made.Analyzer, version = made.Version, stored = made.FromCache, result = json.RootElement.Clone() });
                    job.Fraction = 0;
                }
            }
        }
        catch (OperationCanceledException)
        {
            end = Stopped(job, late);
        }
        catch (AmpleException ex)
        {
            // a plugin that was stopped answers with its own code
            end = both.IsCancellationRequested ? Stopped(job, late) : ("failed", ex.DiagnosticCode, PathText.Clean(s, ex.Message));
        }
        catch (Exception ex)
        {
            // the text of the system can hold folders of this machine: it goes to the server window, the page gets a plain sentence
            await Console.Error.WriteLineAsync($"[AMPLE] analysis failed: {ex}").ConfigureAwait(false);
            end = ("failed", "AMP5342", "The analysis stopped on an unexpected problem. The server window has the details.");
        }

        ServerMemory.AfterWork();
        lock (gate)
        {
            (job.State, job.Code, job.Error) = end;
            job.Kind = null;
        }
    }

    private (string State, string? Code, string? Error) Stopped(Job job, CancellationTokenSource late) => late.IsCancellationRequested && !job.Stop.IsCancellationRequested
        ? ("failed", "AMP5347", $"The analysis took longer than {(TimeLimit.TotalMinutes >= 1 ? $"{TimeLimit.TotalMinutes:0} minutes" : $"{TimeLimit.TotalSeconds:0.#} seconds")} and was stopped.")
        : ("cancelled", null, null);

    private static object View(Job job) => new
    {
        job = job.Id,
        path = job.Request.Path,
        take = job.Request.TakeId,
        stale = job.Request.Stale,
        plugin = job.Request.Plugin?.Manifest.Id,
        state = job.State,
        running = job.Running,
        kinds = job.Request.Kinds,
        kind = job.Kind,
        fraction = job.State == "done" ? 1 : Math.Round((job.Results.Count + job.Fraction) / job.Request.Kinds.Count, 3),
        results = job.Results.ToArray(),
        code = job.Code,
        error = job.Error,
    };

    private sealed class Job(MasterAnalysisRequest request)
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");

        public MasterAnalysisRequest Request { get; } = request;

        public CancellationTokenSource Stop { get; } = new();

        public Task Work { get; set; } = Task.CompletedTask;

        public List<object> Results { get; } = [];

        public string State { get; set; } = "running";

        public bool Running => State is "running" or "stopping";

        public string? Kind { get; set; }

        public double Fraction { get; set; }

        public string? Code { get; set; }

        public string? Error { get; set; }
    }
}
