using System.Collections.Concurrent;
using System.Globalization;

namespace Ample.Language.Tests;

/// <summary>
/// The one debugger of a build (BuildDebugger), used by <c>ample dap</c> and other hosts: breakpoints, the three steps, stopping, the frames and
/// what happens when blocks are evaluated on two threads. The statements are made by hand, so every case says exactly where it is.
/// </summary>
public sealed class BuildDebuggerTests
{
    private const string SongFile = "C:/project/song.amplet";

    private static string Resolve(string origin) => origin == "song" ? SongFile : origin;

    // a statement at a line, inside as many helper calls as the depth says (the call sites are on lines 100, 101, ...)
    private static NotePipeline.DebugStop At(int line, int depth, string origin = "song")
    {
        List<StackFrameInfo> stack = [];
        for (int k = 0; k < depth; k++) stack.Add(new StackFrameInfo("h" + k.ToString(CultureInfo.InvariantCulture), new SourceSite(origin, 100 + k, 3, 9), null));
        return new NotePipeline.DebugStop(0, 1, new SourceSite(origin, line, 1, 5), stack);
    }

    private sealed class Build : IDisposable
    {
        public Build() => Debugger = new BuildDebugger(Resolve, Pauses.Add);

        public BlockingCollection<DebugPause> Pauses { get; } = [];

        public BuildDebugger Debugger { get; }

        // the build's thread runs the statements one after the other through the hook
        public Task Run(params NotePipeline.DebugStop[] statements) => Task.Run(() =>
        {
            foreach (NotePipeline.DebugStop statement in statements) Debugger.Hook(statement);
        });

        public DebugPause Next()
        {
            Assert.True(Pauses.TryTake(out DebugPause? pause, TimeSpan.FromSeconds(10)), "the build did not wait");
            return pause!;
        }

        public bool NoPauseWithin(int milliseconds) => !Pauses.TryTake(out _, TimeSpan.FromMilliseconds(milliseconds));

        public void Dispose()
        {
            Debugger.Dispose();
            Pauses.Dispose();
        }
    }

    private static async Task Ends(Task build)
    {
        Task first = await Task.WhenAny(build, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(build, first);
        await build;
    }

    [Fact]
    public async Task A_breakpoint_makes_the_build_wait_there_and_continue_runs_to_the_end()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [5]);
        Task running = build.Run(At(3, 0), At(5, 0), At(7, 0));

        DebugPause pause = build.Next();
        Assert.Equal("breakpoint", pause.Reason);
        Assert.Equal(5, pause.Line);
        Assert.Equal(SongFile, pause.File);
        Assert.Same(pause, build.Debugger.Current);
        Task first = await Task.WhenAny(running, Task.Delay(200));
        Assert.NotSame(running, first);   // it really waits

        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
        Assert.Empty(build.Pauses);
        Assert.Null(build.Debugger.Current);
    }

    [Fact]
    public async Task Step_over_runs_through_a_call_and_stops_at_the_next_line_of_the_same_helper()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [4]);
        Task running = build.Run(At(4, 1), At(10, 2), At(11, 2), At(5, 1), At(6, 1));

        Assert.Equal(4, build.Next().Line);
        build.Debugger.Resume(DebugResume.StepOver);
        DebugPause step = build.Next();
        Assert.Equal("step", step.Reason);
        Assert.Equal(5, step.Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public async Task Step_into_stops_at_the_first_statement_inside_the_called_helper()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [4]);
        Task running = build.Run(At(4, 1), At(10, 2), At(11, 2), At(5, 1));

        Assert.Equal(4, build.Next().Line);
        build.Debugger.Resume(DebugResume.StepInto);
        DebugPause inside = build.Next();
        Assert.Equal(10, inside.Line);
        Assert.Equal(3, inside.Frames.Count);   // the statement and the two calls that lead to it
        Assert.Equal("h0", inside.Frames[0].Name);
        Assert.Equal(100, inside.Frames[1].Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
    }

    [Fact]
    public async Task Step_out_stops_only_after_the_helper_has_returned()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [10]);
        Task running = build.Run(At(10, 2), At(11, 2), At(12, 2), At(5, 1), At(6, 1));

        Assert.Equal(10, build.Next().Line);
        build.Debugger.Resume(DebugResume.StepOut);
        Assert.Equal(5, build.Next().Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public async Task A_step_does_not_stop_again_on_another_statement_of_the_same_line()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [4]);
        Task running = build.Run(At(4, 1), At(4, 1), At(5, 1));

        Assert.Equal(4, build.Next().Line);
        build.Debugger.SetBreakpoints(SongFile, []);   // the breakpoint is taken away while the build waits
        build.Debugger.Resume(DebugResume.StepOver);
        Assert.Equal(5, build.Next().Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
    }

    [Fact]
    public async Task Stop_on_entry_waits_at_the_first_statement_of_helper_code()
    {
        using Build build = new();
        build.Debugger.StopOnEntry();
        Task running = build.Run(At(3, 0), At(4, 0));

        DebugPause pause = build.Next();
        Assert.Equal("entry", pause.Reason);
        Assert.Equal(3, pause.Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public async Task Disposing_while_the_build_waits_ends_it_with_a_cancellation_not_a_disposed_semaphore()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [3]);
        Task running = build.Run(At(3, 0));
        build.Next();
        build.Debugger.Dispose();
        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => running);
        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
    }

    [Fact]
    public async Task A_breakpoint_that_is_removed_and_set_again_has_no_old_condition()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [3]);
        build.Debugger.SetConditions(SongFile, new Dictionary<int, string> { [3] = "x == 1" });
        build.Debugger.SetBreakpoints(SongFile, []);
        build.Debugger.SetBreakpoints(SongFile, [3]);   // a host that sets the line again without a condition
        Task running = build.Run(At(3, 0));
        build.Next();   // x is not a variable here, so the old condition would not have stopped
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
    }

    [Fact]
    public async Task Abort_wakes_a_waiting_build_with_a_cancellation_and_nothing_waits_after_it()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [3]);
        Task running = build.Run(At(3, 0), At(3, 0));

        build.Next();
        build.Debugger.Abort();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.True(build.Debugger.Token.IsCancellationRequested);
        await build.Run(At(3, 0));   // after the stop no statement waits any more
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public async Task A_resume_while_the_build_runs_is_not_kept_for_the_next_stop()
    {
        using Build build = new();
        build.Debugger.Resume(DebugResume.Continue);   // nothing waits: this must do nothing
        build.Debugger.SetBreakpoints(SongFile, [3]);
        Task running = build.Run(At(3, 0));

        build.Next();
        Task first = await Task.WhenAny(running, Task.Delay(300));
        Assert.NotSame(running, first);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(running);
    }

    [Fact]
    public async Task Two_threads_at_a_breakpoint_wait_one_after_the_other()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [5]);
        Task one = build.Run(At(5, 0));
        Task two = build.Run(At(5, 0));

        build.Next();
        Assert.True(build.NoPauseWithin(300), "a second statement waited while the first one did");
        build.Debugger.Resume(DebugResume.Continue);
        build.Next();
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(one);
        await Ends(two);
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public void The_frames_name_a_component_by_its_id_and_carry_the_variables_of_each_frame()
    {
        NotePipeline.DebugVariable inner = new("a", "1", "Int");
        NotePipeline.DebugVariable outer = new("marker", "5", "Int");
        List<StackFrameInfo> stack =
        [
            new("__c_demo.koda.notes.echo-notes_1_0_0", new SourceSite("components/echo.amplec", 9, 5, 12), null),
            new("outer", new SourceSite("song", 20, 3, 9), null),
        ];
        NotePipeline.DebugStop at = new(0, 1, new SourceSite("components/echo.amplec", 15, 5, 30), stack)
        {
            Variables = [inner],
            FrameVariables = [[inner], [outer], []],
        };

        IReadOnlyList<DebugFrame> frames = BuildDebugger.FramesOf(at, Resolve);

        Assert.Equal(3, frames.Count);
        Assert.Equal("demo.koda.notes.echo-notes", frames[0].Name);
        Assert.Equal(("components/echo.amplec", 15), (frames[0].File, frames[0].Line));
        Assert.Equal("outer", frames[1].Name);
        Assert.Equal(9, frames[1].Line);
        Assert.Equal(SongFile, frames[2].File);
        Assert.Equal("block", frames[2].Name);
        Assert.Equal("a", Assert.Single(frames[0].Variables).Name);
        Assert.Equal("marker", Assert.Single(frames[1].Variables).Name);
        Assert.Empty(frames[2].Variables);
    }

    [Fact]
    public async Task The_debugger_waits_in_real_helper_code_of_the_evaluator()
    {
        // the evaluator's own hook: a breakpoint on the first line of the helper inner, reached through outer, stops with both frames
        const string innerHelper = "helper inner() -> Int {\n  let a = 1\n  return a\n}";
        const string outerHelper = "helper outer() -> Int {\n  let b = inner()\n  return b\n}";
        using Build build = new();
        build.Debugger.StopOnEntry();
        NotePipeline.Context plainContext = new() { Tempo = "120", Helpers = NotePipeline.HelperTable.Build([(innerHelper, 0), (outerHelper, 40)], []) };
        PipeResult plain = NotePipeline.Evaluate("outer()", plainContext);
        NotePipeline.Context context = new()
        {
            Tempo = "120",
            Helpers = NotePipeline.HelperTable.Build([(innerHelper, 0), (outerHelper, 40)], []),
            Debug = build.Debugger.Hook,
        };
        Task<PipeResult> running = Task.Run(() => NotePipeline.Evaluate("outer()", context));

        DebugPause entry = build.Next();
        Assert.Equal("entry", entry.Reason);
        build.Debugger.Resume(DebugResume.StepInto);
        DebugPause deeper = build.Next();
        Assert.True(deeper.Frames.Count >= entry.Frames.Count, "step into went into inner()");
        build.Debugger.Resume(DebugResume.Continue);
        Task first = await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(running, first);
        Assert.Equal(plain.Errors.Count, (await running).Errors.Count);   // waiting changes nothing in the result
    }

    [Fact]
    public async Task Time_spent_waiting_at_a_breakpoint_is_not_counted_against_the_time_budget_of_the_pipeline()
    {
        // a budget of 1 s and a wait of 2 s on the injected clock: without the paused clock the transpose after the helper fails with cap-time
        const string helper = "helper timed(Notes n) -> Notes { let x = n; return x |> transpose(+7) }";
        using Build build = new();
        build.Debugger.StopOnEntry();
        long now = 0;
        PipeValue notes = new() { Span = NotePipeline.Bar, Events = NotePipeline.ReadNotes("1:0:1:60:100", []) };
        NotePipeline.Context context = new()
        {
            Helpers = NotePipeline.HelperTable.Build([(helper, 0)], []),
            Budget = TimeSpan.FromSeconds(1),
            TimeSource = () => Interlocked.Read(ref now),
            Source = _ => new NotePipeline.SourceInfo(notes, "test", null),
            Debug = build.Debugger.Hook,
        };
        Task<PipeResult> running = Task.Run(() => NotePipeline.Evaluate("timed(theme.notes) |> transpose(+2)", context));

        build.Next();
        Interlocked.Add(ref now, 2 * System.Diagnostics.Stopwatch.Frequency);   // the person looks at the variables for two seconds
        build.Debugger.Resume(DebugResume.Continue);
        Task first = await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(running, first);
        PipeResult result = await running;
        Assert.DoesNotContain(result.Errors, e => e.Id == "cap-time");
    }

    [Fact]
    public async Task A_step_belongs_to_the_thread_that_was_stepped_and_another_thread_at_a_breakpoint_does_not_use_it_up()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile, [5]);
        Task one = build.Run(At(5, 0), At(6, 0));
        Task two = build.Run(At(5, 0), At(9, 0));

        DebugPause first = build.Next();
        Assert.Equal("breakpoint", first.Reason);
        build.Debugger.Resume(DebugResume.StepOver);   // meant for the thread that waits now
        DebugPause second = build.Next();
        Assert.Equal("breakpoint", second.Reason);    // the other thread reaches the same breakpoint
        Assert.Equal(5, second.Line);
        build.Debugger.Resume(DebugResume.Continue);  // that thread runs on, and its line 9 is no step of anyone
        DebugPause third = build.Next();
        Assert.Equal("step", third.Reason);           // the step of the first thread is still there
        Assert.Equal(6, third.Line);
        build.Debugger.Resume(DebugResume.Continue);
        await Ends(one);
        await Ends(two);
        Assert.Empty(build.Pauses);
    }

    [Fact]
    public async Task The_file_of_a_breakpoint_is_compared_as_the_file_system_compares_names()
    {
        using Build build = new();
        build.Debugger.SetBreakpoints(SongFile.ToUpperInvariant(), [5]);
        Task run = build.Run(At(5, 0));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("breakpoint", build.Next().Reason);   // one file on Windows, whatever the case
            build.Debugger.Resume(DebugResume.Continue);
        }
        else
        {
            Assert.True(build.NoPauseWithin(300), "another file (another case) stopped at the breakpoint");
        }

        await Ends(run);
    }
}
