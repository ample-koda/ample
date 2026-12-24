using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The fronts of one planner in an ample 3 song: they share the float segments, and make a missing one from the state at its bar line.</summary>
public sealed class PulseFloatFrontsTests
{
    private const int Bars = 12;
    private const int Bar = P.Bar;

    // effects that carry a state over the bar lines, one after the other: a state made from rounded steps shows in every one of them
    private static string Song() =>
        "composition \"fronts\" { ample 3  tempo 120  master-seed 7 }\n"
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay echo {\n  time 333 ms\n  feedback 45 %\n  from synth.audio -> audio\n}\n"
        + "reverb room {\n  from echo.audio -> audio\n}\n"
        + "compressor squeeze {\n  threshold -24 dB\n  ratio 4\n  from room.audio -> audio\n}\n"
        + "master master {\n  from squeeze.audio -> audio\n}\n";

    // the reference is a planner without a ledger, which plays every bar from the first frame of the song. Build's own take is no bit reference here: it hands the
    // effects the synth's floats, and this planner has no takes to read them from (PulseFloatSegmentTests holds that difference under a tolerance)
    private static async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes, float[][] Whole)> SongAsync(EngineRig rig)
    {
        AmpleDocument doc = EngineRig.Parse(Song());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        return (doc, notes, new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).RangeFloat("master", 0, Bar * Bars));
    }

    private static Planner Make(AmpleDocument doc, Dictionary<string, byte[]> notes) =>
        new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 30, Bar, maxSegmentBars: 1), new StateLedger());

    private static int Differ(float[][] got, float[][] want, long a)
    {
        int count = 0;
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < got[c].Length; i++)
            {
                if (BitConverter.SingleToInt32Bits(got[c][i]) != BitConverter.SingleToInt32Bits(want[c][a + i])) count++;
            }
        }

        return count;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_front_finds_the_float_segments_another_front_made()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] _) = await SongAsync(rig);
        Planner planner = Make(doc, notes);
        float[][] first = planner.Fork().RangeFloat("master", Bar * 5, Bar * 6);
        long frames = planner.EffectFrames;
        float[][] second = planner.Fork().RangeFloat("master", Bar * 5, Bar * 6);
        Assert.Equal(frames, planner.EffectFrames);   // nothing was made again
        Assert.Equal(0, Differ(second, first, 0));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_front_that_misses_a_float_segment_starts_at_its_bar_line_and_gives_the_floats_of_the_whole_song()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] whole) = await SongAsync(rig);
        Planner planner = Make(doc, notes);
        for (int bar = 0; bar < Bars - 2; bar++) Assert.Equal(0, Differ(planner.Fork().RangeFloat("master", Bar * bar, Bar * (bar + 1)), whole, Bar * bar));

        // the next bar, on a new front with no restore point of its own: a few bars of work per effect, not the song so far
        long before = planner.EffectFrames;
        Assert.Equal(0, Differ(planner.Fork().RangeFloat("master", Bar * (Bars - 2), Bar * (Bars - 1)), whole, Bar * (Bars - 2)));
        long made = planner.EffectFrames - before;
        Assert.True(made <= 4 * 3 * Bar, $"{made / (double)Bar:0.0} bars of effects for one bar of the master");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_fronts_that_miss_the_same_float_segment_at_once_give_the_same_floats_and_one_is_kept()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] whole) = await SongAsync(rig);
        Planner planner = Make(doc, notes);
        _ = planner.RangeFloat("squeeze", 0, Bar * 5);   // the master's bar 5 is the first segment both ask for that nobody holds
        _ = planner.RangeFloat("squeeze", Bar * 5, Bar * 6);
        using Barrier meet = new(2);
        using ThreadLocal<bool> met = new();
        planner.Probe = at =>
        {
            if (at != "float-miss" || met.Value) return;
            met.Value = true;   // the first miss of each thread is the master's bar
            Assert.True(meet.SignalAndWait(TimeSpan.FromSeconds(60)), "the other front never missed");
        };
        float[][][] got = new float[2][][];
        ThreadTeam.Run(2, _ => planner.Fork(), (i, front, _) => got[i] = front.RangeFloat("master", Bar * 5, Bar * 6), TimeSpan.FromMinutes(2), CancellationToken.None);
        planner.Probe = null;

        Assert.All(got, g => Assert.Equal(0, Differ(g, whole, Bar * 5)));
        Assert.True(planner.FloatStore.Duplicates >= 1, "the two fronts did not make the same segment");
        Assert.Equal(planner.FloatStore.Count * 2L * 4 * Bar, planner.FloatStore.HeldBytes);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_front_that_gives_up_on_a_float_segment_leaves_nothing_and_takes_nothing_from_another()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] whole) = await SongAsync(rig);
        Planner planner = Make(doc, notes);
        bool gone = false;
        planner.Probe = at => gone |= at == "float-miss";   // the seek comes while the segment is being made
        Assert.ThrowsAny<OperationCanceledException>(() => planner.Fork().Range(new SegmentRequest("master", Bar * 5, Bar * 6, true, () => gone), CancellationToken.None));
        planner.Probe = null;
        Assert.Equal(0, planner.FloatStore.Count);
        Assert.Equal(0, Differ(planner.Fork().RangeFloat("master", Bar * 5, Bar * 6), whole, Bar * 5));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_warm_up_on_the_pool_makes_nothing_under_a_block_that_plays_its_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] _) = await SongAsync(rig);
        Planner made = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
        short[][] take = made.Range("room", 0, Bar * Bars);
        float[][] floats = made.RangeFloat("room", 0, Bar * Bars);
        Planner Played() => new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 30, Bar, maxSegmentBars: 1), new StateLedger())
        {
            Takes = new Dictionary<string, short[][]> { ["room"] = take },
            FloatMixes = new Dictionary<string, float[][]> { ["room"] = floats },   // a session hands both over: the steps and the floats of a float take
        };

        Planner planner = Played();
        string[] under = ["room", "echo", "synth"];
        Assert.DoesNotContain(planner.WarmPlan("master", Bar * 9, Bar * 10), b => under.Contains(b.Block));
        using PlanPool pool = new(3);
        ((IConcurrentPlanner)planner).WarmTo("master", Bar * 9, Bar * 10, pool, PlanPriority.Foreground, null, 1, CancellationToken.None);
        Assert.NotEmpty(planner.AdvancedBars);
        Assert.DoesNotContain(planner.AdvancedBars, b => under.Contains(b.Block));
        Assert.Equal(Played().SegKey("master", Bar * 9, Bar * 10), planner.SegKey("master", Bar * 9, Bar * 10));   // the key of the serial pass
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [Trait("Speed", "Slow")]
    public async Task Fronts_side_by_side_give_the_floats_of_the_whole_song_in_any_order(int workers)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes, float[][] whole) = await SongAsync(rig);
        Planner planner = Make(doc, notes);
        int[] order = [7, 2, 9, 0, 5, 10, 3, 8, 1, 6, 4];
        int[] wrong = new int[Bars];
        Parallel.ForEach(order, new ParallelOptions { MaxDegreeOfParallelism = workers }, bar =>
            wrong[bar] = Differ(planner.Fork().RangeFloat("master", Bar * bar, Bar * (bar + 1)), whole, Bar * bar));
        Assert.All(wrong, w => Assert.Equal(0, w));
    }
}
