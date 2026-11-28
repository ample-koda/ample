namespace Ample.Language;

/// <summary>How a paused build goes on.</summary>
public enum DebugResume
{
    /// <summary>Runs until the next breakpoint (or the end of the build).</summary>
    Continue,

    /// <summary>Stops at the next line of the same helper, or of a caller when this one returns; calls made on the way run through.</summary>
    StepOver,

    /// <summary>Stops at the next statement on another line, also inside a helper that the current line calls.</summary>
    StepInto,

    /// <summary>Stops at the first statement after the current helper has returned.</summary>
    StepOut,
}

/// <summary>One frame of a paused build: frame 0 is the statement that runs now, frame k the call that leads into frame k-1.</summary>
/// <param name="Id">The frame number (0 is the innermost).</param>
/// <param name="Name">The helper (a component's helper by its component name), or <c>block</c> for the expression of a block.</param>
/// <param name="File">The full path of the file (as the resolver of the debugger gives it).</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
/// <param name="Variables">What the frame had at that moment, secrets hidden.</param>
public sealed record DebugFrame(int Id, string Name, string File, int Line, int Column, IReadOnlyList<NotePipeline.DebugVariable> Variables);

/// <summary>A build that waits at a statement.</summary>
/// <param name="Reason"><c>breakpoint</c>, <c>step</c> or <c>entry</c>.</param>
/// <param name="File">The full path of the file of the statement.</param>
/// <param name="Line">The 1-based line of the statement.</param>
/// <param name="Frames">The call stack, innermost first.</param>
public sealed record DebugPause(string Reason, string File, int Line, IReadOnlyList<DebugFrame> Frames);

/// <summary>
/// The one debugger of a build: it is the hook of the evaluator
/// (<see cref="NotePipeline.AmbientDebug"/> or <see cref="NotePipeline.Context.Debug"/>) and decides before each statement of helper code whether the build
/// waits there (a breakpoint, a step). <c>ample dap</c> and other hosts use it, so a step means the same everywhere.
/// The build waits on its own thread; whoever drives the debugger (a DAP client, the Studio window) is never blocked. Only one statement waits at a
/// time: when blocks are evaluated on several threads, another thread that reaches a stop waits until the first one goes on.
/// </summary>
public sealed class BuildDebugger : IDisposable
{
    private readonly object gate = new();
    private readonly Func<string, string> resolveFile;
    private readonly Action<DebugPause> paused;
    private readonly Dictionary<string, HashSet<int>> breakpoints = new(Ample.Core.Abstractions.PathNames.Comparer);
    private readonly Dictionary<string, Dictionary<int, string>> conditions = new(Ample.Core.Abstractions.PathNames.Comparer);
    private readonly SemaphoreSlim resume = new(0);
    private readonly SemaphoreSlim single = new(1, 1);
    private readonly CancellationTokenSource abort = new();
    // a step belongs to the thread that waited when it was asked for: another thread that stops meanwhile (at a breakpoint) neither uses it up nor
    // takes it over, so after that thread runs on, the stepped thread still stops where its step leads
    private readonly Dictionary<int, Step> steps = [];
    private bool entry;
    private DebugPause? current;
    private int currentDepth;
    private int currentThread;
    private bool waiting;

    /// <summary>Initializes a new instance of the <see cref="BuildDebugger"/> class.</summary>
    /// <param name="resolveFile">Turns the origin of a statement (<c>song</c>, or a project-relative file of a component) into the full path breakpoints are set on.</param>
    /// <param name="paused">Called on the build's thread when the build waits (it must not block: post the pause to the UI, or write a message).</param>
    public BuildDebugger(Func<string, string> resolveFile, Action<DebugPause> paused)
    {
        ArgumentNullException.ThrowIfNull(resolveFile);
        ArgumentNullException.ThrowIfNull(paused);
        this.resolveFile = resolveFile;
        this.paused = paused;
    }

    /// <summary>Gets the hook to give the evaluator (it runs on the build's thread, before each statement).</summary>
    public Action<NotePipeline.DebugStop> Hook => OnStatement;

    /// <summary>Gets the pause the build waits in now, or null while it runs.</summary>
    public DebugPause? Current
    {
        get
        {
            lock (gate) return current;
        }
    }

    /// <summary>Gets a token that is cancelled when the debugging is stopped (pass it to the build, so it ends too).</summary>
    public CancellationToken Token => abort.Token;

    /// <summary>Makes the build wait at the first statement of helper code it reaches.</summary>
    public void StopOnEntry()
    {
        lock (gate) entry = true;   // the first statement of any thread
    }

    /// <summary>Sets the breakpoints of one file (replaces what it had; an empty list removes them). It may be called while the build runs or waits.</summary>
    /// <param name="file">The full path of the file.</param>
    /// <param name="lines">The 1-based lines.</param>
    public void SetBreakpoints(string file, IEnumerable<int> lines)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(lines);
        HashSet<int> set = [.. lines.Where(line => line > 0)];
        lock (gate)
        {
            if (set.Count == 0) breakpoints.Remove(file);
            else breakpoints[file] = set;

            // a line that is no longer a breakpoint takes its condition with it, so a breakpoint set there again later does not find an old condition
            if (conditions.TryGetValue(file, out Dictionary<int, string>? byLine))
            {
                foreach (int line in byLine.Keys.Where(line => !set.Contains(line)).ToList()) byLine.Remove(line);
                if (byLine.Count == 0) conditions.Remove(file);
            }
        }
    }

    /// <summary>Sets the conditions of the breakpoints of one file (replaces what it had; a breakpoint without a condition always stops). See <see cref="DebugCondition"/>.</summary>
    /// <param name="file">The full path of the file.</param>
    /// <param name="byLine">The condition per 1-based line.</param>
    public void SetConditions(string file, IReadOnlyDictionary<int, string> byLine)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(byLine);
        lock (gate)
        {
            Dictionary<int, string> kept = byLine.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value);
            if (kept.Count == 0) conditions.Remove(file);
            else conditions[file] = kept;
        }
    }

    /// <summary>Lets a waiting build go on; does nothing while it runs.</summary>
    /// <param name="how">Run on, or one of the steps.</param>
    public void Resume(DebugResume how)
    {
        lock (gate)
        {
            if (current is not { } at || !waiting) return;
            waiting = false;
            entry = false;
            if (how == DebugResume.Continue) steps.Remove(currentThread);
            else steps[currentThread] = new Step(how, at.File, at.Line, currentDepth);
        }

        resume.Release();
    }

    /// <summary>Stops the debugging: a waiting build wakes with an <see cref="OperationCanceledException"/>, and no statement waits any more.</summary>
    public void Abort() => abort.Cancel();

    /// <inheritdoc />
    public void Dispose()
    {
        // only cancel: a build thread that waits wakes with a cancellation and still releases its semaphore in its finally, so the semaphores
        // (no wait handle is ever made) and the token source are left to the collector instead of being disposed under that thread
        abort.Cancel();
    }

    /// <summary>The frames of a statement: frame 0 where it runs, then the call sites outwards; a call without a place is left out.</summary>
    /// <param name="at">The statement.</param>
    /// <param name="resolveFile">Turns an origin into a full path.</param>
    /// <returns>The frames, innermost first.</returns>
    public static IReadOnlyList<DebugFrame> FramesOf(NotePipeline.DebugStop at, Func<string, string> resolveFile)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(resolveFile);
        List<DebugFrame> frames = [];
        if (at.Site is { } site) frames.Add(Frame(at, 0, at.Stack.Count > 0 ? at.Stack[0].Name : "block", site, resolveFile));
        for (int k = 0; k < at.Stack.Count; k++)
        {
            if (at.Stack[k].Site is not { } callSite) continue;
            frames.Add(Frame(at, k + 1, k + 1 < at.Stack.Count ? at.Stack[k + 1].Name : "block", callSite, resolveFile));
        }

        return frames;
    }

    /// <summary>A component's helper has an internal name (<c>__c_&lt;id&gt;_&lt;version&gt;</c>): this gives the component's id part, other names stay.</summary>
    /// <param name="name">The name of the helper.</param>
    /// <returns>The name to show.</returns>
    public static string FriendlyName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith("__c_", StringComparison.Ordinal)) return name;
        return System.Text.RegularExpressions.Regex.Replace(
            name[4..], "_[0-9]+_[0-9]+_[0-9]+\\z", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
    }

    private static DebugFrame Frame(NotePipeline.DebugStop at, int id, string name, SourceSite site, Func<string, string> resolveFile)
    {
        IReadOnlyList<NotePipeline.DebugVariable> variables = id < at.FrameVariables.Count ? at.FrameVariables[id] : id == 0 ? at.Variables : [];
        return new DebugFrame(id, FriendlyName(name), resolveFile(site.Origin), site.Line, site.Col, variables);
    }

    // the build's thread, before each statement of helper code
    private void OnStatement(NotePipeline.DebugStop at)
    {
        if (at.Site is not { } site || abort.IsCancellationRequested) return;
        string file = resolveFile(site.Origin);
        int depth = at.Stack.Count;
        int thread = Environment.CurrentManagedThreadId;
        if (ReasonAt(thread, file, site.Line, depth, at.Variables) is null) return;
        single.Wait(abort.Token);   // one waiting statement at a time; a stop is cancelled with the debugging
        try
        {
            string? reason = ReasonAt(thread, file, site.Line, depth, at.Variables);   // again: a thread that waited first may have changed the steps meanwhile
            if (reason is null) return;
            DebugPause pause = new(reason, file, site.Line, FramesOf(at, resolveFile));
            lock (gate)
            {
                current = pause;
                currentDepth = depth;
                currentThread = thread;
                waiting = true;
                steps.Remove(thread);   // a step of this thread is used up by the stop it makes, the steps of other threads stay
                entry = false;
            }

            paused(pause);
            resume.Wait(abort.Token);
        }
        finally
        {
            lock (gate)
            {
                current = null;
                waiting = false;
            }

            single.Release();
        }
    }

    private string? ReasonAt(int thread, string file, int line, int depth, IReadOnlyList<NotePipeline.DebugVariable> variables)
    {
        lock (gate)
        {
            if (breakpoints.TryGetValue(file, out HashSet<int>? lines) && lines.Contains(line))
            {
                string? condition = conditions.TryGetValue(file, out Dictionary<int, string>? byLine) ? byLine.GetValueOrDefault(line) : null;
                if (DebugCondition.Holds(condition, variables)) return "breakpoint";
            }

            if (entry) return "entry";
            if (!steps.TryGetValue(thread, out Step? step)) return null;
            bool sameLine = depth == step.Depth && line == step.Line && string.Equals(file, step.File, Ample.Core.Abstractions.PathNames.Comparison);
            bool stops = step.Mode switch
            {
                DebugResume.StepInto => !sameLine,
                DebugResume.StepOver => depth < step.Depth || (depth == step.Depth && !sameLine),
                DebugResume.StepOut => depth < step.Depth,
                _ => false,
            };
            return stops ? "step" : null;
        }
    }

    // a step asked for at a pause: how, and where that pause was (file, line, call depth)
    private sealed record Step(DebugResume Mode, string File, int Line, int Depth);
}
