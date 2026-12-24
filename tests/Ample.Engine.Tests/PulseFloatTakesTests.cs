using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// #2142/#2118, the contract of <c>takes float</c> in segment Pulse: the 16-bit planner alone would limit a mix to 16 bits and read a volume as 16-bit
/// samples, while Build keeps a float mix over full scale and lets a later volume bring it down. The segment modes play the take of a float block and the
/// master reads the float take of its input, so they give the samples of Build. The fixture: two hot pianos into a bus at +12 dB, a volume at -18 dB after it, the master.
/// </summary>
public sealed class PulseFloatTakesTests(ITestOutputHelper output)
{
    private const int Bars = 4;

    private static string Song(bool floats) => $"composition \"hot\" {{ {(floats ? "ample 2  takes float" : "ample 1")}  tempo 120  master-seed 7 }}\n"
        + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
        + "piano lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "piano keys at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bus hot {\n  gains 12 12\n  from lead.audio -> audio1\n  from keys.audio -> audio2\n}\n"
        + "volume down {\n  gain -18 dB\n  from hot.audio -> audio\n}\n"
        + "master master {\n  from down.audio -> audio\n}\n";

    [Fact]
    public void Float_blocks_are_the_ones_the_master_hears_and_that_keep_a_float_take()
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: true)));
        HashSet<string> heard = new(StringComparer.Ordinal) { "master", "down", "hot", "lead", "keys", "chords" };
        Assert.Equal(["down", "hot"], [.. PulseSession.FloatBlocks(doc, heard, "master").Order(StringComparer.Ordinal)]);
        Assert.Empty(PulseSession.FloatBlocks(AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: false))), heard, "master"));   // ample 1, 16 bit
        // a float bus the master does not hear is not listed
        heard.ExceptWith(["down", "hot"]);
        Assert.Empty(PulseSession.FloatBlocks(doc, heard, "master"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_segment_planner_with_the_float_takes_is_Build_in_the_float_song()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        long end = Bars * (long)P.Bar;
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: true)));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        // what PulseSession does: the float blocks play their take, the master reads the float take of its input
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { ["hot"] = P.Take(rig, report, "hot"), ["down"] = P.Take(rig, report, "down") };
        TakeRecord downTake = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "down").TakeId!);
        using MemoryStream copy = new();
        using (Stream data = rig.Bank.OpenData(downTake.Data.First(d => d.Role is "audio" or "out" or "mix").DataId)) data.CopyTo(copy);
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(copy.ToArray());
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart)
        {
            Takes = takes,
            FloatPlays = new HashSet<string>(["hot", "down"], StringComparer.Ordinal),
            FloatMixes = new Dictionary<string, float[][]>(StringComparer.Ordinal) { ["down"] = [left, right] },
        };
        int differ = P.Differ(planner.Range("master", 0, end), P.Take(rig, report, "master"), 0, end);
        output.WriteLine($"{differ} master samples differ");
        Assert.Equal(0, differ);
    }

    // the evidence for the float takes: the 16-bit planner is Build in the control song and is not in the float song, where the bus goes over full scale
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_16_bit_planner_is_Build_without_float_takes_and_differs_with_them()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        long end = Bars * (long)P.Bar;
        int[] differ = new int[2];
        foreach (bool floats in new[] { false, true })
        {
            AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song(floats)));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart);
            short[][] want = P.Take(rig, report, "master"), got = planner.Range("master", 0, end), bus = planner.Range("hot", 0, end);
            long first = -1;
            for (long i = 0; i < end && first < 0; i++)
            {
                if (got[0][i] != want[0][i] || got[1][i] != want[1][i]) first = i;
            }

            int full = bus[0].Count(v => Math.Abs((int)v) >= 32000) + bus[1].Count(v => Math.Abs((int)v) >= 32000);
            differ[floats ? 1 : 0] = P.Differ(got, want, 0, end);
            output.WriteLine($"takes float {(floats ? "on" : "off")}: {differ[floats ? 1 : 0]} master samples differ, first at frame {first}; "
                + $"the planner's bus has {full} samples at full scale (the 16-bit step that loses the headroom)");
        }

        Assert.Equal(0, differ[0]);
        Assert.True(differ[1] > 0, "the float song came out as the 16-bit planner makes it: the float takes would not be needed");
    }

    /// <summary>
    /// Pins: as PulseSession holds it, only the take the master reads (down): the bus under it is a float block whose take is not read. The master is still Build,
    /// its key does not change with the notes under the played take, and the work ahead of the master lists nothing under it (an ample 3 song of 127 blocks
    /// made every chain under its mix again ahead of the play, and played with gaps).
    /// </summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Nothing_under_a_played_take_is_read_keyed_or_made_ahead()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        long end = Bars * (long)P.Bar;
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: true)));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        TakeRecord downTake = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "down").TakeId!);
        using MemoryStream copy = new();
        using (Stream data = rig.Bank.OpenData(downTake.Data.First(d => d.Role is "audio" or "out" or "mix").DataId)) data.CopyTo(copy);
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(copy.ToArray());
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { ["down"] = P.Take(rig, report, "down") };
        Planner Make(byte[] chords) => new(
            EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = chords }, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(),
            new SegmentStore(1L << 28, P.Bar, maxSegmentBars: 1), new StateLedger())
        {
            Takes = takes,
            FloatPlays = new HashSet<string>(["hot", "down"], StringComparer.Ordinal),
            FloatMixes = new Dictionary<string, float[][]>(StringComparer.Ordinal) { ["down"] = [left, right] },
        };

        byte[] notes = P.NotesOf(rig, report, "chords");
        Planner planner = Make(notes);
        Assert.Equal(0, P.Differ(planner.Range("master", 0, end), P.Take(rig, report, "master"), 0, end));
        byte[] other = [.. notes];
        other[^1] ^= 1;   // other notes under the played take: what the master plays is the take, so its key is the same
        Assert.Equal(planner.SegKey("master", P.Bar, 2 * P.Bar), Make(other).SegKey("master", P.Bar, 2 * P.Bar));
        string[] ahead = [.. planner.ReadsOf("master", P.Bar, 2 * P.Bar).Select(r => r.Block).Where(b => b != "master").Distinct(StringComparer.Ordinal)];
        output.WriteLine("made ahead for the master: " + string.Join(", ", ahead));
        Assert.Equal(["down"], ahead);
    }
}
