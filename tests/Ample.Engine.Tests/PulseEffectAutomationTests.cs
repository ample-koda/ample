using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 5, T3: an effect with a placement (<c>at N for M</c>), an automated parameter (<c>auto(...)</c>) or a control on a parameter is planned by the segment
/// path and sounds as Build's take. The compare is bit for bit against a fresh Build, over the whole take and over a range that starts in the middle of a curve;
/// the key must cover the curve (every point), the placement and the control, and must not move for a change that cannot reach the block.
/// </summary>
public sealed class PulseEffectAutomationTests(ITestOutputHelper output)
{
    private const int Bars = 12;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // a synth at bar 1 and one placed at bar 5, an automated filter and volume after the first, a placed filter after the second, a mixer and the master
    private static string Song(string cutoff = "auto(1:220, 3:220, 5:2500, 7.5:14000, 9:900)", string gain = "auto(1:-12, 4:-3, 6:-20, 8:0)",
        string placed = "5 for 8", string chords = "Am F C G Am F C G", string placedCutoff = "auto(1:300, 4:6000, 8:500)", string post = "", string masterFrom = "mix") => P.Header()
        + $"midi-clip chords at 1 for 8 {{\n  chords {chords}\n}}\n"
        + "midi-clip line at 5 for 8 {\n  chords Dm G C Am\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "synth pad at 5 for 8 {\n  from line.notes -> notes\n}\n"
        + $"filter lp {{\n  type lowpass\n  slope 24\n  resonance 40 %\n  cutoff {cutoff}\n  from lead.audio -> audio\n}}\n"
        + $"volume duck {{\n  gain {gain}\n  from lp.audio -> audio\n}}\n"
        + $"filter door at {placed} {{\n  type lowpass\n  cutoff {placedCutoff}\n  from pad.audio -> audio\n}}\n"
        + "mixer mix {\n  gains 0 -3\n  from duck.audio -> audio1\n  from door.audio -> audio2\n}\n"
        + post
        + $"master master {{\n  from {masterFrom}.audio -> audio\n}}\n";

    private static async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> Parsed(EngineRig rig, string song, Dictionary<string, byte[]>? notes = null)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        if (notes is not null) return (doc, notes);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        return (doc, doc.Blocks.Where(b => b.Type == "midi-clip").ToDictionary(b => b.Name, b => P.NotesOf(rig, report, b.Name), StringComparer.Ordinal));
    }

    /// <summary>A control that is connected to a value stands in no text of the block: the planner refuses the block, so its take plays, and never plays the value without the control.</summary>
    /// <param name="block">The block x.</param>
    [Theory]
    [InlineData("filter x {\n  type lowpass\n  from sweep.level -> cutoff\n  from lead.audio -> audio\n}\n")]
    [InlineData("mixer x {\n  from sweep.level -> fader\n  from lead.audio -> audio1\n}\n")]
    [InlineData("send x {\n  from sweep.level -> level1\n  from lead.audio -> audio1\n}\n")]
    [InlineData("delay-llama x at 1 for 8 {\n  from sweep.level -> vowel\n  from chords.notes -> notes\n}\n")]
    [InlineData("tracker x {\n  file two.ampletracker\n  from sweep.level -> gain\n}\n")]
    public void A_connected_control_is_refused_and_never_ignored(string block)
    {
        AmpleDocument doc = EngineRig.Parse(P.Header().Replace("ample 1", "ample 4", StringComparison.Ordinal)
            + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
            + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n" + "control sweep {\n  value lfo(2, 0, 1000)\n}\n" + block);
        Assert.Contains("x", doc.Blocks.Select(b => b.Name));
        Planner planner = Keys(doc, new(StringComparer.Ordinal) { ["chords"] = [] });
        Assert.Throws<NotSupportedException>(() => planner.SegKey("x", 0, P.Bar));
    }

    private static Planner Keys(AmpleDocument doc, Dictionary<string, byte[]> notes) =>
        new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger());

    private static string Key(Planner planner, string block, int bar = -1) =>
        bar < 0 ? planner.SegKey(block, 0, Bars * (long)P.Bar) : planner.SegKey(block, bar * (long)P.Bar, (bar + 1) * (long)P.Bar);

    private static void Await(Func<bool> done)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "timed out");
            Thread.Sleep(2);
        }
    }

    private static short[][] Play(SegmentJobs jobs, SegmentInput input, string block, long length)
    {
        input.Feed();
        SegmentTicket? first = jobs.Ensure(block, input, [block], SegmentClass.Interactive, 0);
        if (first is not null)
        {
            Assert.True(first.Wait(Patience), block + ": first window");
            Assert.True(first.End == SegmentJobEnd.Done, $"{block}: {first.End} {first.Error}");
        }

        short[] l = new short[length], r = new short[length];
        int got = 0;
        Await(() =>
        {
            got += input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            jobs.Pump(block, input, [block], SegmentClass.Interactive, 0);
            return got == length;
        });
        return [l, r];
    }

    // shapes of a placement: shorter and longer than the input, away from the input's own bar, and on an effect that sits after a mixer
    private static readonly (string Name, string Song, string[] Blocks)[] Shapes =
    [
        ("shorter than its input", Song(placed: "5 for 4"), ["door", "mix", "master"]),
        ("longer and earlier than its input", Song(placed: "3 for 10"), ["door", "mix", "master"]),
        ("away from its input", Song(placed: "7 for 6"), ["door", "mix", "master"]),
        ("two effects in a row, both placed", Song(post: "reverb room at 5 for 8 {\n  from door.audio -> audio\n}\n"), ["room", "mix", "master"]),
        ("after a mixer", Song(post: "filter after at 3 for 6 {\n  type highpass\n  cutoff auto(1:100, 6:3000, 12:200)\n  from mix.audio -> audio\n}\n", masterFrom: "after"),
            ["after", "master"]),
        ("after a mixer, volume", Song(post: "volume after at 2 for 9 {\n  gain auto(1:-3, 6:-12, 11:0)\n  from mix.audio -> audio\n}\n", masterFrom: "after"), ["after", "master"]),
    ];

    public static IEnumerable<object[]> ShapeNames => Shapes.Select(s => new object[] { s.Name });

    [Theory]
    [MemberData(nameof(ShapeNames))]
    [Trait("Speed", "Slow")]
    public async Task A_placement_changes_nothing_in_the_sound_of_the_effect_or_what_reads_it(string name)
    {
        (_, string song, string[] blocks) = Shapes.Single(s => s.Name == name);
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (string block in blocks)
        {
            short[][] want = P.Take(rig, report, block);
            long length = new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Length(block);
            Assert.Equal(want[0].LongLength, length);
            foreach ((long a, long b) in new[] { (0L, length), ((P.Bar * 3L) + 99, (P.Bar * 7L) + 5), (length - P.Bar - 3, length) })
            {
                int differ = P.Differ(new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Range(block, a, b), want, a, b);
                output.WriteLine($"{name}: {block} [{a}, {b}): {differ} differ, take {length}");
                Assert.Equal(0, differ);
            }
        }
    }

    private static readonly string[] AllBlocks = ["lp", "duck", "door", "mix", "master"];

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_automated_filter_and_volume_and_a_placed_effect_are_Builds_take_over_the_whole_take_and_from_the_middle_of_a_curve()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (string block in AllBlocks)
        {
            short[][] want = P.Take(rig, report, block);
            long length = new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Length(block);
            Assert.Equal(want[0].LongLength, length);
            // the whole take, then ranges that start in the middle of a segment of a curve (odd points: 7.5, a bar line, a mid-bar frame)
            (string Label, long A, long B)[] ranges =
            [
                ("whole", 0, length), ("mid-curve", (P.Bar * 6L) + (P.Bar / 2) + 4321, (P.Bar * 8L) + 777), ("from 7.5", (long)(P.Bar * 6.5), (P.Bar * 9L) + 1),
                ("last bars", length - (P.Bar * 2L) - 5, length), ("one frame", (P.Bar * 4L) + 1, (P.Bar * 4L) + 2),
            ];
            foreach ((string label, long a, long b) in ranges)
            {
                Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
                int differ = P.Differ(planner.Range(block, a, b), want, a, b);
                output.WriteLine($"{block} {label} [{a}, {b}): {differ} differ");
                Assert.Equal(0, differ);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_chain_plays_through_the_segment_path_as_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        SegmentStore store = new(1L << 29, P.Bar);
        foreach (string block in AllBlocks)
        {
            short[][] want = P.Take(rig, report, block);
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
            using SegmentScheduler scheduler = new(2);
            SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
            long length = planner.Length(block);
            short[][] heard = Play(jobs, new SegmentInput(store, (a, z) => jobs.KeyOf(block, a, z), length, windowBars: 4), block, length);
            Assert.Equal(0, P.Differ(heard, want, 0, length));
            output.WriteLine($"{block}: {length} frames, {planner.MadeSegments.Count} segments made, bit-exact");
        }
    }

    // the controls of Transcendence's shapes: a hand-drawn curve on a filter, a follower of the sound on a filter and on a volume (gain -14 dB * level)
    private static string ControlSong(string sweep = "auto(1:0, 4:500, 8:1000, 12:200)", string cutoffText = "200 Hz + 3000 * sweep.level + 1500 * env.level",
        string gainText = "-14 dB * env.level", string release = "30 ms", string vcfAt = "", string extra = "") => P.Header()
        + "midi-clip chords at 1 for 12 {\n  chords Am F C G Am F C G Dm G C Am\n}\n"
        + $"synth lead at 1 for 12 {{\n  from chords.notes -> notes\n}}\n"
        + $"curve sweep {{\n  value {sweep}\n}}\n"
        + $"follow env {{\n  band full\n  baseline off\n  attack 1 ms\n  release {release}\n  normalize on\n  from lead.audio -> audio\n}}\n"
        + extra
        + $"filter vcf{vcfAt} {{\n  type lowpass\n  slope 24\n  resonance 30 %\n  cutoff {cutoffText}\n  from lead.audio -> audio\n}}\n"
        + $"volume duck {{\n  gain {gainText}\n  from vcf.audio -> audio\n}}\n"
        + "master master {\n  from duck.audio -> audio\n}\n";

    // the controls Build made, as the planner is given them: by ~block.output, the bytes of the take
    private static Dictionary<string, byte[]> ControlsOf(EngineRig rig, BuildReport report, AmpleDocument doc)
    {
        Dictionary<string, byte[]> controls = new(StringComparer.Ordinal);
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type is "curve" or "follow"))
        {
            TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block.Name).TakeId!);
            foreach (TakeDataRef data in take.Data.Where(d => d.Role == "level"))
            {
                using Stream stream = rig.Bank.OpenData(data.DataId);
                using MemoryStream ms = new();
                stream.CopyTo(ms);
                controls["~" + block.Name + "." + data.Role] = ms.ToArray();
            }
        }

        return controls;
    }

    private static Planner WithControls(AmpleDocument doc, Dictionary<string, byte[]> notes, Dictionary<string, byte[]>? controls, SegmentStore? store = null, bool keys = false) =>
        store is null && !keys
            ? new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart) { Controls = controls }
            : new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { Controls = controls };

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_filter_and_a_volume_that_read_a_curve_and_a_follower_are_Builds_take_over_the_whole_take_and_from_the_middle()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> controls = ControlsOf(rig, report, doc);
        Assert.Equal(2, controls.Count);
        foreach (string block in new[] { "vcf", "duck", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            long length = WithControls(doc, notes, controls).Length(block);
            Assert.Equal(want[0].LongLength, length);
            foreach ((long a, long b) in new[] { (0L, length), ((P.Bar * 4L) + 31337, (P.Bar * 6L) + 2), (length - P.Bar - 17, length), ((P.Bar * 7L) + 1, (P.Bar * 7L) + 2) })
            {
                int differ = P.Differ(WithControls(doc, notes, controls).Range(block, a, b), want, a, b);
                output.WriteLine($"{block} [{a}, {b}): {differ} differ");
                Assert.Equal(0, differ);
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_follow_the_planner_worked_out_itself_feeds_the_effects_that_read_it_and_they_are_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = ControlSong(cutoffText: "200 Hz + 1500 * env.level");   // the filter and the volume read the follow only; a first planner makes it, a second plays them
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> fromBuild = ControlsOf(rig, report, doc);
        Planner first = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
        Dictionary<string, byte[]> made = first.FollowControls();
        Assert.Equal(fromBuild["~env.level"], made["~env.level"]);   // bit for bit the control Build made
        Assert.Equal(1, first.FollowRuns);   // both outputs come from one measurement
        foreach (string block in new[] { "vcf", "duck", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            long length = WithControls(doc, notes, made).Length(block);
            foreach ((long a, long b) in new[] { (0L, length), ((P.Bar * 4L) + 31337, (P.Bar * 6L) + 2) })
            {
                Assert.Equal(0, P.Differ(WithControls(doc, notes, made).Range(block, a, b), want, a, b));
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_controlled_effect_plays_through_the_segment_path_as_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> controls = ControlsOf(rig, report, doc);
        SegmentStore store = new(1L << 29, P.Bar);
        foreach (string block in new[] { "vcf", "duck", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            Planner planner = WithControls(doc, notes, controls, store);
            using SegmentScheduler scheduler = new(2);
            SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
            long length = planner.Length(block);
            short[][] heard = Play(jobs, new SegmentInput(store, (a, z) => jobs.KeyOf(block, a, z), length, windowBars: 4), block, length);
            Assert.Equal(0, P.Differ(heard, want, 0, length));
            output.WriteLine($"{block}: {length} frames, {planner.MadeSegments.Count} segments made, bit-exact");
        }
    }

    [Fact]
    public async Task A_refusal_on_the_feeder_is_kept_and_told_and_does_not_end_the_thread()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        SegmentStore store = new(1L << 29, P.Bar);
        Planner planner = WithControls(doc, notes, null, store);   // the follow and the curve are not given: the filter is refused when its first key is made
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
        TaskCompletionSource<Exception> told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        jobs.FeederFailed += (block, e) =>
        {
            Interlocked.Increment(ref calls);
            told.TrySetResult(e);
        };
        SegmentInput input = new(store, (a, z) => jobs.KeyOf("vcf", a, z), 12L * P.Bar, windowBars: 4);
        using IDisposable attached = jobs.Attach("vcf", input, ["vcf"], SegmentClass.Interactive, 0);
        Assert.Same(told.Task, await Task.WhenAny(told.Task, Task.Delay(TimeSpan.FromSeconds(20))));   // the host is still alive to get here
        Assert.IsType<NotSupportedException>(await told.Task);
        Assert.Contains("vcf", jobs.Refused.Keys);
        // told once, not on every round: let the feeder finish five more rounds (a stalled feeder fails here instead of passing)
        long rounds = jobs.FeedRounds;
        Await(() => jobs.FeedRounds >= rounds + 5);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_control_the_planner_is_not_given_is_refused_with_its_name_and_so_is_one_on_an_instrument()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> controls = ControlsOf(rig, report, doc);
        controls.Remove("~env.level");
        NotSupportedException missing = Assert.Throws<NotSupportedException>(() => WithControls(doc, notes, controls, keys: true).SegKey("vcf", 0, P.Bar));
        Assert.Contains("the control env.level has no content", missing.Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => WithControls(doc, notes, null).Range("vcf", 0, P.Bar));
        controls["~env.level"] = [1, 2, 3];   // bytes that are not a control are no content either
        Assert.Throws<NotSupportedException>(() => WithControls(doc, notes, controls).Range("vcf", 0, P.Bar));
        // a control on an instrument is read by no twin: refused, not played as if it were not there
        AmpleDocument instrument = EngineRig.Parse(ControlSong());
        instrument.Blocks.Single(b => b.Name == "lead").ControlRefs.Add(new ControlRef("sweep", "level", "cutoff", 1));   // no template parameter of a synth reads one yet
        NotSupportedException refused = Assert.Throws<NotSupportedException>(() => WithControls(instrument, notes, ControlsOf(rig, report, doc), keys: true).SegKey("lead", 0, P.Bar));
        Assert.Contains("no control on a synth", refused.Message, StringComparison.Ordinal);
        output.WriteLine(missing.Message + " | " + refused.Message);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_controlled_effect_with_its_own_shorter_placement_is_resolved_over_the_bars_Build_gives_it()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong(vcfAt: " at 5 for 4"));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> controls = ControlsOf(rig, report, doc);
        foreach (string block in new[] { "vcf", "duck", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            long length = WithControls(doc, notes, controls).Length(block);
            Assert.Equal(want[0].LongLength, length);
            foreach ((long a, long b) in new[] { (0L, length), ((P.Bar * 3L) + 5, (P.Bar * 6L) + 5), (length - P.Bar, length) })
            {
                int differ = P.Differ(WithControls(doc, notes, controls).Range(block, a, b), want, a, b);
                output.WriteLine($"placed {block} [{a}, {b}): {differ} differ");
                Assert.Equal(0, differ);
            }
        }
    }

    private static string KeyOfAll(Planner planner, string[] blocks) => string.Join('|', blocks.Select(b => Key(planner, b)));

    // each variant moves the keys of the blocks that read the change, and leaves the others (a block that cannot hear it must keep its segments)
    [Theory]
    [InlineData("point", "lp duck mix master")]
    [InlineData("gain point", "duck mix master")]
    [InlineData("placement length", "door mix master")]
    [InlineData("placement origin", "door mix master")]
    [InlineData("other effect value", "door mix master")]
    [Trait("Speed", "Slow")]
    public async Task A_curve_point_or_a_placement_moves_the_key_of_what_reads_it_and_nothing_else(string change, string moved)
    {
        string variant = change switch
        {
            "point" => Song(cutoff: "auto(1:220, 3:230, 5:2500, 7.5:14000, 9:900)"),
            "gain point" => Song(gain: "auto(1:-12, 4:-3, 6:-20, 8:-1)"),
            "placement length" => Song(placed: "5 for 9"),
            "placement origin" => Song(placed: "6 for 6"),
            _ => Song(placedCutoff: "auto(1:300, 4:6000, 8:501)"),
        };
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        (AmpleDocument vd, _) = await Parsed(rig, variant, notes);
        Planner baseKeys = Keys(bd, notes), changed = Keys(vd, notes);
        foreach (string block in AllBlocks)
        {
            bool same = Key(baseKeys, block) == Key(changed, block);
            Assert.True(same != moved.Split(' ').Contains(block), $"{change}: the key of {block} {(same ? "stayed" : "moved")}");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_change_that_cannot_reach_an_effect_leaves_its_key()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, Song());
        string baseline = KeyOfAll(Keys(bd, notes), AllBlocks);
        string side = "synth side at 1 for 8 {\n  from chords.notes -> notes\n}\nfilter sidelp at 2 for 4 {\n  cutoff auto(1:100, 3:900)\n  from side.audio -> audio\n}\n";
        (AmpleDocument vd, _) = await Parsed(rig, Song(post: side), notes);
        Assert.Equal(baseline, KeyOfAll(Keys(vd, notes), AllBlocks));
    }

    [Theory]
    [InlineData("sweep point", "vcf duck master")]
    [InlineData("coefficient", "vcf duck master")]
    [InlineData("follower release", "vcf duck master")]
    [InlineData("gain expression", "duck master")]
    [Trait("Speed", "Slow")]
    public async Task A_control_moves_the_key_of_what_reads_it(string change, string moved)
    {
        string variant = change switch
        {
            "sweep point" => ControlSong(sweep: "auto(1:0, 4:500, 8:1000, 12:250)"),
            "coefficient" => ControlSong(cutoffText: "200 Hz + 2900 * sweep.level + 1500 * env.level"),
            "follower release" => ControlSong(release: "90 ms"),
            _ => ControlSong(gainText: "-12 dB * env.level"),
        };
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        BuildReport baseReport = await rig.Engine.BuildAsync(bd);
        (AmpleDocument vd, _) = await Parsed(rig, variant, notes);
        BuildReport variantReport = await rig.Engine.BuildAsync(vd);
        Planner baseKeys = Keys(bd, notes, ControlsOf(rig, baseReport, bd)), changed = Keys(vd, notes, ControlsOf(rig, variantReport, vd));
        foreach (string block in new[] { "vcf", "duck", "master" })
        {
            bool same = Key(baseKeys, block) == Key(changed, block);
            Assert.True(same != moved.Split(' ').Contains(block), $"{change}: the key of {block} {(same ? "stayed" : "moved")}");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_control_point_late_in_the_song_leaves_the_bars_before_it()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument bd, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong());
        BuildReport baseReport = await rig.Engine.BuildAsync(bd);
        (AmpleDocument vd, _) = await Parsed(rig, ControlSong(sweep: "auto(1:0, 4:500, 8:1000, 12:250)"), notes);
        BuildReport variantReport = await rig.Engine.BuildAsync(vd);
        Planner baseKeys = Keys(bd, notes, ControlsOf(rig, baseReport, bd)), changed = Keys(vd, notes, ControlsOf(rig, variantReport, vd));
        // the follower is the same in both songs; the sweep differs only from bar 8 on (the segment 8 to 12)
        for (int bar = 0; bar < 7; bar++) Assert.Equal(Key(baseKeys, "vcf", bar), Key(changed, "vcf", bar));
        Assert.NotEqual(Key(baseKeys, "vcf", 10), Key(changed, "vcf", 10));
    }

    private static Planner Keys(AmpleDocument doc, Dictionary<string, byte[]> notes, Dictionary<string, byte[]> controls) =>
        new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { Controls = controls };

    // what a stale segment would sound like: the store holds the base song's segments, and the variant is played through the same store; it must be Build's take of the variant
    [Theory]
    [InlineData("point", false, "lp")]
    [InlineData("point", true, "lp")]
    [InlineData("origin", true, "master")]
    [InlineData("sweep", true, "vcf")]
    [InlineData("sweep", false, "vcf")]
    [InlineData("follower", true, "duck")]
    [InlineData("follower", false, "duck")]
    [Trait("Speed", "Slow")]
    public async Task A_changed_song_played_through_the_store_of_the_old_one_is_its_own_take(string change, bool ledger, string block)
    {
        bool controlled = change is "sweep" or "follower";
        string original = controlled ? ControlSong() : Song();
        string variant = change switch
        {
            "point" => Song(cutoff: "auto(1:220, 3:230, 5:2500, 7.5:14000, 9:900)"),
            "origin" => Song(placed: "6 for 6"),
            "sweep" => ControlSong(sweep: "auto(1:0, 4:500, 8:1000, 12:250)"),
            _ => ControlSong(release: "90 ms"),
        };
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument od, Dictionary<string, byte[]> notes) = await Parsed(rig, original);
        BuildReport originalReport = await rig.Engine.BuildAsync(od);
        (AmpleDocument vd, _) = await Parsed(rig, variant, notes);
        BuildReport variantReport = await rig.Engine.BuildAsync(vd);
        SegmentStore store = new(1L << 29, P.Bar);
        foreach ((AmpleDocument doc, BuildReport report) in new[] { (od, originalReport), (vd, variantReport) })
        {
            Dictionary<string, byte[]>? controls = controlled ? ControlsOf(rig, report, doc) : null;
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger ? new StateLedger() : null) { Controls = controls };
            using SegmentScheduler scheduler = new(2);
            SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
            long length = planner.Length(block);
            short[][] want = P.Take(rig, report, block);
            if (!ledger)
            {
                // without a ledger the planner serves ranges from the store by the key of the whole block (SegmentKey): the same range request, not the jobs
                int differ = P.Differ(planner.Range(block, 0, length), want, 0, length);
                Assert.Equal(0, differ);
                continue;
            }

            short[][] heard = Play(jobs, new SegmentInput(store, (a, z) => jobs.KeyOf(block, a, z), length, windowBars: 4), block, length);
            Assert.Equal(0, P.Differ(heard, want, 0, length));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_control_expression_with_a_prefixed_unit_is_written_in_the_declared_unit_before_it_is_worked_out_as_Build_does()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong(cutoffText: "0.2 kHz + 3000 * sweep.level + 1500 * env.level"));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> controls = ControlsOf(rig, report, doc);
        short[][] want = P.Take(rig, report, "vcf");
        long length = want[0].LongLength;
        Assert.Equal(0, P.Differ(WithControls(doc, notes, controls).Range("vcf", (P.Bar * 5L) + 9, (P.Bar * 7L) + 3), want, (P.Bar * 5L) + 9, (P.Bar * 7L) + 3));
        Assert.True(length > 0);
    }

    [Fact]
    public async Task A_control_on_an_effect_whose_bars_Build_may_get_from_a_renderer_is_refused_with_its_reason()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, ControlSong().Replace("synth lead at 1 for 12", "synth lead", StringComparison.Ordinal));
        BuildReport report = await rig.Engine.BuildAsync(doc);   // Build lasts as long as the notes that feed the synth
        NotSupportedException refused = Assert.Throws<NotSupportedException>(() => WithControls(doc, notes, ControlsOf(rig, report, doc)).Range("vcf", 0, P.Bar));
        Assert.Contains("no placement or bars of its own", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_value_with_a_prefixed_unit_is_read_in_the_declared_unit_as_Build_reads_it()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await Parsed(rig, Song(cutoff: "1 kHz"));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        short[][] want = P.Take(rig, report, "lp");
        int differ = P.Differ(new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Range("lp", 0, want[0].LongLength), want, 0, want[0].LongLength);
        Assert.Equal(0, differ);
    }
}
