using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>A block that is measured for longer than a moment says so in the Build Log, and the bar stays until it is done.</summary>
[Collection(SharedChainAlone.Name)]
public sealed class MeasuringLineTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private readonly Func<string, string, BuildRun?>? before = FuseChainHost.OpenLog;
    private readonly BuildLog log = new();

    public void Dispose() => FuseChainHost.OpenLog = before;

    [Fact]
    public async Task A_long_measuring_is_a_line_and_the_bar_stays_until_it_is_done()
    {
        TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FuseChainHost.OpenLog = (block, kind) =>
        {
            BuildRun run = log.Begin(block, kind, DateTimeOffset.UnixEpoch);
            opened.SetResult();
            return run;
        };
        using (new MeasuringLine("loud", "normalize"))
        {
            await opened.Task.WaitAsync(Wait);
            Assert.Equal("Building loud…", log.Progress()!.Text);
            Assert.True(SpinWait.SpinUntil(() => log.Count >= 2, Wait), "the line is not written");
            Assert.Equal("loud (normalize): measuring the sound before it", log.LinesAfter(0)[^1].Text);
        }

        Assert.Null(log.Progress());
    }

    // the window opens the run on its own thread, and that can take until the measuring is done
    [Fact]
    public async Task A_run_that_opens_after_the_measuring_is_done_ends_at_once()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim go = new();
        BuildRun? run = null;
        FuseChainHost.OpenLog = (block, kind) =>
        {
            asked.SetResult();
            Assert.True(go.Wait(Wait));
            return run = log.Begin(block, kind, DateTimeOffset.UnixEpoch);
        };
        using (new MeasuringLine("loud", "normalize")) await asked.Task.WaitAsync(Wait);
        go.Set();
        Assert.True(SpinWait.SpinUntil(() => run?.Ended == true, Wait), "the run stays open");
        Assert.Null(log.Progress());
    }

    [Fact]
    public async Task A_short_measuring_says_nothing()
    {
        FuseChainHost.OpenLog = (block, kind) => log.Begin(block, kind, DateTimeOffset.UnixEpoch);
        new MeasuringLine("loud", "normalize").Dispose();
        await Task.Delay(MeasuringLine.After * 2);   // test-pattern-ok: nothing tells that a line does not come; it would have come within this time
        Assert.Equal(0, log.Count);
    }

    // the measuring itself opens the line: here its take comes only once that is said, and then cannot be read
    [Fact]
    public void The_measuring_of_a_block_says_so_and_ends_its_run_when_it_fails()
    {
        using ManualResetEventSlim said = new();
        FuseChainHost.OpenLog = (block, kind) =>
        {
            BuildRun run = log.Begin(block, kind, DateTimeOffset.UnixEpoch);
            said.Set();
            return run;
        };
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument song = Parser.Parse("composition \"m\" { ample 4  tempo 120  master-seed 1 }\n\nnormalize loud {\n}\n", spec);
        IFuseProject project = System.Reflection.DispatchProxy.Create<IFuseProject, SlowTake>();
        SlowTake take = (SlowTake)project;
        (take.Spec, take.Said) = (spec, said);
        Assert.Throws<IOException>(() => FuseChainHost.Measure(project, null!, song.Blocks.Single(b => b.Name == "loud"), song, null!, []));
        Assert.True(SpinWait.SpinUntil(() => log.Progress() is null, Wait), "the run stays open");   // it opened on another thread
        Assert.Equal("loud (normalize): measuring the sound before it", log.LinesAfter(0)[1].Text);
    }

    // a project of which the measuring asks two things
#pragma warning disable CA1852 // the proxy is made as a type under this one, so it cannot be sealed
    private class SlowTake : System.Reflection.DispatchProxy
#pragma warning restore CA1852
    {
        public SpecData? Spec { get; set; }

        public ManualResetEventSlim? Said { get; set; }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == "get_Spec") return Spec;
            Assert.Equal("OpenBlockSound", targetMethod.Name);
            Assert.True(Said!.Wait(Wait), "the measuring did not open a line");
            throw new IOException("the take cannot be read");
        }
    }
}
