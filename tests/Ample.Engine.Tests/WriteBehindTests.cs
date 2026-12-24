using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Takes are written behind the build (plan D step 6): the render worker hashes a take and goes on, the writer stores it, the blocks after it read it from
/// memory, and the build returns when every take is stored. The takes and their ids are those of a build that writes every take itself.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class WriteBehindTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-write-behind-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static short[] Ring() => [.. Enumerable.Range(0, 3 * Rate).Select(i => (short)(8000 * Math.Sin(i * 0.05)))];

    // a chain: the master can only render from the sampler's take, which the sampler can only render from the clip's notes
    private const string Song =
        "composition \"s\" { ample 2  tempo 120  master-seed 1 }\n"
        + "midi-clip o at 1 for 2 {\n  notes 1:0:1:46:127 2:0:1:50:100\n}\n"
        + "sampler open at 1 for 2 {\n  from o.notes -> notes\n  file samples/ring.wav\n  root 46\n}\n"
        + "master out {\n  from open.audio -> audio\n}\n";

    private async Task<(BuildEngine Engine, Takebank Bank, AmpleDocument Doc, string Root)> RigAsync(string name)
    {
        string root = Path.Combine(folder, name);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "ring.wav"), Wav.Encode(Ring(), Rate));
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return (new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank, doc, root);
    }

    private static byte[] Read(Takebank bank, string dataId)
    {
        using Stream s = bank.OpenData(dataId);
        using MemoryStream ms = new();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static string DataOf(Takebank bank, string? takeId) =>
        takeId is null ? string.Empty : string.Join(',', bank.GetTake(takeId).Data.Select(d => d.Role + '=' + d.DataId));

    /// <summary>A seam that holds every write until it is let go, and says when a given number of writes is waiting.</summary>
    private sealed class HeldWriter(int expected)
    {
        private readonly TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;

        public TaskCompletionSource AllArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Arrived => Volatile.Read(ref arrived);

        public async Task BeforeWrite()
        {
            if (Interlocked.Increment(ref arrived) == expected) AllArrived.TrySetResult();
            await go.Task.ConfigureAwait(false);
        }

        public void LetGo() => go.TrySetResult();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public async Task Every_block_renders_from_memory_while_the_writer_is_held_and_the_takes_are_those_of_a_build_without_it(int parallelism)
    {
        (BuildEngine ownEngine, Takebank ownBank, AmpleDocument ownDoc, _) = await RigAsync("own");
        BuildReport own = await ownEngine.BuildAsync(ownDoc, new BuildOptions(Parallelism: parallelism) { WriteBehind = false });
        int rendered = own.Blocks.Count(b => b.Status == "rendered");
        Assert.True(rendered >= 2, "the chain must render at least two blocks");
        Assert.All(own.Blocks, b => Assert.Null(b.WriteSeconds));

        (BuildEngine engine, Takebank bank, AmpleDocument doc, _) = await RigAsync("behind");
        HeldWriter held = new(rendered);
        // at parallelism 1 the room in the writer's queue is one take: let the writes go one at a time, or the second block waits for the first write
        Task<BuildReport> building = parallelism == 1
            ? engine.BuildAsync(doc, new BuildOptions(Parallelism: parallelism) { BeforeWrite = () => Task.CompletedTask })
            : engine.BuildAsync(doc, new BuildOptions(Parallelism: parallelism) { BeforeWrite = held.BeforeWrite });
        if (parallelism > 1)
        {
            // every block rendered, the master from the sampler's take, while none of the takes was stored yet
            await held.AllArrived.Task.WaitAsync(TimeSpan.FromMinutes(2));
            Assert.Equal(rendered, bank.PendingCount);
            Assert.Empty(bank.ListTakes());
            Assert.False(building.IsCompleted);   // the build returns when its takes are stored, not before
            held.LetGo();
        }

        BuildReport behind = await building.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(0, bank.PendingCount);
        // the same data in every block (a take id names the plan, which names the project: so the data ids are compared across the two projects)
        Assert.Equal(own.Blocks.Select(b => (b.Block, b.Status, DataOf(ownBank, b.TakeId))), behind.Blocks.Select(b => (b.Block, b.Status, DataOf(bank, b.TakeId))));
        Assert.All(behind.Blocks.Where(b => b.Status == "rendered"), b => Assert.NotNull(b.WriteSeconds));
        TakeDataRef master = bank.GetTake(behind.MasterTakeId!).Data[0];
        Assert.Equal(Read(ownBank, ownBank.GetTake(own.MasterTakeId!).Data[0].DataId), Read(bank, master.DataId));
        Assert.Equal(ownBank.ListTakes().Count, bank.ListTakes().Count);   // stored, rows and all (with the cut of the master's tail)

        // a build that writes every take itself finds the same takes on disk: the same plans and take ids
        BuildReport again = await engine.BuildAsync(doc, new BuildOptions(Parallelism: parallelism) { WriteBehind = false });
        Assert.Equal(0, again.Misses);
        Assert.Equal(behind.MasterTakeId, again.MasterTakeId);
    }

    // two builds of one project at once (the Studio): the second waits for the take of the first, also while that waits for the writer, and renders nothing again
    [Fact]
    public async Task A_second_build_of_the_same_plans_waits_for_the_writes_of_the_first_and_renders_nothing()
    {
        (BuildEngine engine, _, AmpleDocument doc, _) = await RigAsync("two");
        PlanClaims claims = new();
        HeldWriter first = new(1), second = new(1);
        Task<BuildReport> one = engine.BuildAsync(doc, new BuildOptions(Parallelism: 16) { Claims = claims, BeforeWrite = first.BeforeWrite });
        await first.AllArrived.Task.WaitAsync(TimeSpan.FromMinutes(2));
        Task<BuildReport> two = engine.BuildAsync(doc, new BuildOptions(Parallelism: 16) { Claims = claims, BeforeWrite = second.BeforeWrite });
        Task waits = Task.Run(async () =>
        {
            while (claims.Waiting == 0) await Task.Yield();   // sleep-ok: no clock, it ends on the claim
        });
        Assert.Same(waits, await Task.WhenAny(waits, second.AllArrived.Task, two).WaitAsync(TimeSpan.FromMinutes(2)));   // it did not render the take again
        first.LetGo();
        second.LetGo();
        BuildReport made = await one, found = await two;
        Assert.True(made.Blocks.Count(b => b.Status == "rendered") >= 2);
        Assert.DoesNotContain(found.Blocks, b => b.Status == "rendered");
        Assert.Equal(0, claims.Count);
    }

    [Fact]
    public async Task A_cancel_drops_the_writes_that_wait_and_leaves_no_take_and_no_temp_file()
    {
        (BuildEngine engine, Takebank bank, AmpleDocument doc, string root) = await RigAsync("cancel");
        using CancellationTokenSource stop = new();
        HeldWriter held = new(1);
        Task<BuildReport> building = engine.BuildAsync(doc, new BuildOptions(Parallelism: 16) { BeforeWrite = held.BeforeWrite }, stop.Token);
        await held.AllArrived.Task.WaitAsync(TimeSpan.FromMinutes(2));
        stop.Cancel();
        held.LetGo();

        BuildReport report = await building.WaitAsync(TimeSpan.FromMinutes(2));
        Assert.Null(report.MasterTakeId);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "rendered");
        Assert.Contains(report.Blocks, b => b.Status == "cancelled" && b.Message!.Contains("before the take of this block was stored", StringComparison.Ordinal));
        Assert.Equal(0, bank.PendingCount);
        Assert.Empty(bank.ListTakes());
        string temp = Path.Combine(root, ProjectLayout.AmpleFolder, "tmp");
        Assert.True(!Directory.Exists(temp) || Directory.GetFiles(temp).Length == 0);
    }

    [Fact]
    public async Task A_block_told_as_rendered_has_its_take_stored_also_when_the_build_is_stopped_at_that_moment()
    {
        // every write waits until a block is first told as built (Finished, which the loop calls at once); a stop comes in the first progress call. A block told as
        // rendered before its take is stored would see its write still waiting when the stop comes, and lose it. No timing: the order alone decides
        (BuildEngine engine, Takebank bank, AmpleDocument doc, _) = await RigAsync("told");
        using CancellationTokenSource stop = new();
        List<string> told = [];
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Progress(string block, string status)
        {
            lock (told)
            {
                if (status == "rendered") told.Add(block);
            }

            stop.Cancel();
            held.TrySetResult();
        }

        BuildReport report = await engine.BuildAsync(doc, new BuildOptions(Parallelism: 16) { Progress = Progress, Finished = _ => held.TrySetResult(), BeforeWrite = () => held.Task }, stop.Token).WaitAsync(TimeSpan.FromMinutes(2));
        Assert.NotEmpty(told);
        HashSet<string> stored = [.. bank.ListTakes().Select(t => t.TakeId)];
        foreach (string block in told)
        {
            BlockResult result = report.Blocks.Single(b => b.Block == block);
            Assert.Equal("rendered", result.Status);
            Assert.Contains(result.TakeId!, stored);
        }

        Assert.Equal(0, bank.PendingCount);
    }

    [Theory]
    [InlineData(false)]   // the tail of the master is cut
    [InlineData(true)]    // the range is cut from the master of the bars that were made
    public async Task A_stop_after_the_last_block_is_told_keeps_the_report_and_the_master(bool ofRange)
    {
        // the stop comes when the third and last block is told as done: every take is stored, and only the cut of the master is left. No timing: the count alone decides
        (BuildEngine engine, Takebank bank, AmpleDocument doc, _) = await RigAsync("late" + ofRange);
        BuildOptions options = ofRange ? new BuildOptions(Range: new BarRange(2, 1)) : new BuildOptions();
        using CancellationTokenSource stop = new();
        int told = 0;
        BuildReport report = await engine.BuildAsync(doc, options with
        {
            Progress = (_, _) =>
            {
                if (++told == doc.Blocks.Count) stop.Cancel();
            },
        }, stop.Token).WaitAsync(TimeSpan.FromMinutes(2));

        Assert.True(stop.IsCancellationRequested);
        Assert.All(report.Blocks, b => Assert.Equal("rendered", b.Status));
        string master = report.Blocks.Single(b => b.Block == "out").TakeId!;
        Assert.NotNull(report.MasterTakeId);
        Assert.NotEqual(master, report.MasterTakeId);   // it was cut
        Assert.Contains(bank.ListTakes(), t => t.TakeId == report.MasterTakeId);
        Assert.Equal((await engine.BuildAsync(doc, options)).MasterTakeId, report.MasterTakeId);   // the same as a build without a stop
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task No_more_takes_wait_for_the_writer_than_blocks_may_render_at_once()
    {
        // at parallelism 1 there is room for one take: while the first write is held the next block cannot hand its take to the writer.
        // The proof that something does not happen waits a bounded time for it (a second write that would arrive at once without the room)
        (BuildEngine engine, _, AmpleDocument doc, _) = await RigAsync("room");
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int arrived = 0;
        bool secondCameEarly = false;
        async Task BeforeWrite()
        {
            int n = Interlocked.Increment(ref arrived);
            if (n == 1)
            {
                secondCameEarly = await Task.WhenAny(second.Task, Task.Delay(TimeSpan.FromSeconds(1))) == second.Task;
            }
            else
            {
                second.TrySetResult();
            }
        }

        BuildReport report = await engine.BuildAsync(doc, new BuildOptions(Parallelism: 1) { BeforeWrite = BeforeWrite }).WaitAsync(TimeSpan.FromMinutes(2));
        Assert.True(arrived >= 2, "the chain must store at least two takes");
        Assert.False(secondCameEarly);
        Assert.NotNull(report.MasterTakeId);
    }
}
