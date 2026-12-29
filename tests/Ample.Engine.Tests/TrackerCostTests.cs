using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>What a tracker costs in memory, counted and not timed: garbage while it plays, and what a render holds beside its takes (plan/tracker/TEST-MATRIX-product.md, M-04 and M-05).</summary>
public sealed class TrackerCostTests
{
    private const int Rate = 44_100, Bars = 12;
    private const long Beside = 64L << 20;

    // what the first render of a program may take more: 9 MB was measured for code that the runtime has not optimized yet (#3344)
    private const long FirstBeside = 16L << 20;
    private const string Lanes = "  lanes lane1=1..8 lane2=9..16 lane3=17..24 lane4=25..32 lane5=33..40 lane6=41..48 lane7=49..56 lane8=57..64\n";

    [Fact]
    [Trait("Tracker", "M-04")]
    [Trait("Speed", "Slow")]
    public async Task A_module_of_64_channels_plays_without_garbage()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("big", Lanes));
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        StreamTiming timing = new(1, TrackerSongs.Bar, Rate, Rate, 4, AmpleVersions.Of(doc), doc.Project!.FloatTakes, doc.Project.FloatAll) { TempoMilli = 125_000 };
        IFloatInstrument twin = Assert.IsAssignableFrom<IFloatInstrument>(StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, timing, 64, BuildEngine.RenderSeed(doc, node), rig.Root, trackers: new TrackerTileTable()));
        float[] buffer = new float[2 * 512];
        for (int i = 0; i < 200; i++) twin.RenderFloat(buffer, 512, 2);
        Assert.False(TrackerRig.Silent(buffer));
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 400; i++) twin.RenderFloat(buffer, 512, 2);   // 4.6 s: about 38 rows
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    [Fact]
    [Trait("Tracker", "M-05")]
    [Trait("Speed", "Slow")]
    public async Task A_render_with_8_lanes_holds_its_takes_and_little_beside_them()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("big", Lanes));
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        TemplateSpec template = EngineRig.Spec.Templates[node.Type];
        HashSet<int> active = [.. Enumerable.Range(1, Bars)];
        RenderRequest request = new(node, template, Rate, TrackerSongs.Bar, 1, Bars, active, new Dictionary<string, byte[]>(), 0, rig.Root)
        {
            ExactSamplesPerBar = TrackerSongs.Bar,
            FloatTakes = true,
            FloatAll = true,
        };
        TrackerRenderer renderer = new();
        IReadOnlyList<RenderOutput> outputs = [];

        // the render runs on this thread, so what it allocates here in all is more than it ever holds at once; the first render also makes garbage that
        // is only there until the runtime has optimized the code (up to 9 MB, not the same in every run), so the least of three renders counts
        long first = 0, all = SteadyAllocation.Minimum(
            () =>
            {
                TrackerModuleCache.Clear();
                TrackerPlanCache.Clear();
                long before = GC.GetAllocatedBytesForCurrentThread();
                ValueTask<IReadOnlyList<RenderOutput>> rendering = renderer.RenderAsync(request, CancellationToken.None);
                Assert.True(rendering.IsCompletedSuccessfully);
                outputs = rendering.Result;
                long now = GC.GetAllocatedBytesForCurrentThread() - before;
                if (first == 0) first = now;
                return now;
            },
            passes: 3);
        long takes = outputs.Sum(o => (long)o.Data.Length);
        Assert.Equal(9, outputs.Count(o => TrackerOutputs.SlotOf(o.Role) >= 0));
        Assert.True(takes > 9L * Bars * TrackerSongs.Bar * 8, $"the takes are {takes} bytes");
        Assert.True(all >= takes && all <= takes + Beside, $"{all} bytes for {takes} bytes of takes; {Parts()}");
        // the first one has a limit of its own, so a cost that comes once in a program (a table, a cache that is filled) is seen too
        Assert.True(first <= takes + Beside + FirstBeside, $"the first render: {first} bytes for {takes} bytes of takes, {all} once warm");

        // what a part of the work takes by itself, for the message
        static string Parts()
        {
            TrackerModuleCache.Clear();
            TrackerPlanCache.Clear();
            long at = GC.GetAllocatedBytesForCurrentThread();
            TrackerPrepared prepared = TrackerRig.Prepared("big", Bars);
            long made = GC.GetAllocatedBytesForCurrentThread() - at;
            at = GC.GetAllocatedBytesForCurrentThread();
            _ = TrackerOutputs.Data(prepared, new HashSet<string>(["notes"], StringComparer.Ordinal), 1, Bars, [], CancellationToken.None);
            return $"module and plan {made}, notes {GC.GetAllocatedBytesForCurrentThread() - at}";
        }
    }
}
