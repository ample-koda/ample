using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The seconds a block really works are in the build report: only for blocks that rendered, and without the time spent waiting.</summary>
[Trait("Category", "Engine")]
[Collection("Build resource measurements (process-wide gauge)")]
public sealed class BlockSecondsTests
{
    /// <summary>A block that works the processor for a fixed number of steps: on a busy machine it slows down as much as the other blocks do,
    /// so a rule that compares its seconds with theirs holds under any load (a sleep would not slow down, and the others would).</summary>
    private sealed class BusyRenderer(string type, long steps) : IBlockRenderer
    {
        public static double Sink;

        public string BlockType => type;

        public string Id => "test.busy." + type;

        public string Version => "1";

        public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            double x = 0;
            for (long i = 0; i < steps; i++)
            {
                x = (x * 0.999999) + 1;   // each step needs the one before it: the loop cannot run faster than one step at a time
                if ((i & 0xFFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            }

            Volatile.Write(ref Sink, x);
            return [new RenderOutput("audio", Wav.Encode(new short[request.SamplesPerBar * request.BarCount], request.SampleRate, cancellationToken))];
        }
    }

    [Fact]
    public async Task A_rendered_block_reports_its_seconds_and_a_cached_one_reports_none()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport first = await r.Engine.BuildAsync(EngineRig.Parse(EngineRig.Hello));
        Assert.All(first.Blocks.Where(b => b.Status == "rendered"), b => Assert.True(b.Seconds > 0, b.Block));
        Assert.Contains(first.Blocks, b => b.Status == "rendered");

        BuildReport second = await r.Engine.BuildAsync(EngineRig.Parse(EngineRig.Hello));
        Assert.All(second.Blocks, b => Assert.Null(b.Seconds));
        Assert.Contains(second.Blocks, b => b.Status == "cached");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Blocks_that_run_at_once_report_their_own_work_and_not_the_wait_for_a_slow_one()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(EngineRig.Hello), new BuildOptions(Parallelism: 4, ExtraRenderers: [new BusyRenderer("drums", 750_000_000)]));
        BlockResult drums = report.Blocks.Single(b => b.Block == "drums");
        Assert.Equal("rendered", drums.Status);
        string all = string.Join(", ", report.Blocks.Select(b => b.Block + " " + b.Seconds)) + ", elapsed " + report.ElapsedSeconds;

        // the mixer follows the slow block and the master follows the mixer: their work comes one after the other inside the build,
        // so their seconds add up to no more than the build took; a block that counted its wait for an input would break this on any machine
        double chain = report.Blocks.Where(b => b.Block is "drums" or "mix" or "master").Sum(b => b.Seconds ?? 0);
        Assert.True(chain <= report.ElapsedSeconds + 0.05, "drums, mix and master worked longer than the build took: " + all);

        foreach (BlockResult other in report.Blocks.Where(b => b.Status == "rendered" && b.Block != "drums"))
        {
            // a block that follows the slow one (the mixer) or ran beside it (bass, piano) did not work for as long as the slow block did;
            // measured against the slow block's own seconds in the same run, so a busy machine slows both sides alike
            Assert.True(other.Seconds < drums.Seconds * 0.7, other.Block + " worked as long as the slow block: " + all);
        }
    }
}
