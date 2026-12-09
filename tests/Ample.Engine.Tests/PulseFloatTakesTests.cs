using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// #2142/#2118, the contract of <c>takes float</c> in segment Pulse: the planner plays 16-bit steps (a mix is limited to 16 bits, a volume reads 16-bit
/// samples), while Build keeps a float mix over full scale and lets a later volume bring it down. The segment modes refuse such a song at the entry point;
/// the live tree carries the floats. The fixture: two hot pianos into a bus at +12 dB, a volume at -18 dB after it, the master.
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

    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    public async Task The_segment_modes_refuse_a_song_that_keeps_a_heard_block_in_float(PulseMode mode)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(Song(floats: true)), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, null, null,
            CancellationToken.None));
        output.WriteLine(refused.Message);
        Assert.Contains("hot keeps float", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_refusal_names_only_a_float_block_the_master_hears()
    {
        Assert.Null(PulseSession.FloatRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: false)))));   // ample 1, 16-bit: the segment modes play it
        Assert.NotNull(PulseSession.FloatRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song(floats: true)))));
        // a float bus the master does not hear is no reason to refuse
        string aside = Song(floats: true).Replace("from down.audio -> audio", "from keys.audio -> audio", StringComparison.Ordinal);
        Assert.Null(PulseSession.FloatRefusal(AmpleVersions.ForBuild(EngineRig.Parse(aside))));
    }

    // the evidence for the refusal: the 16-bit planner is Build in the control song and is not in the float song, where the bus goes over full scale
    [Fact]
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
        Assert.True(differ[1] > 0, "the float song came out as the 16-bit planner makes it: the refusal would not be needed");
    }
}
