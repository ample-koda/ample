using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A range build of a song with no master cuts the range from the take of its last audio block. That block is not arranged, so its take starts at its own
/// origin (its placement, or bar 1), not at the first bar a fast draft makes the arranged blocks over: the cut reads the bars of the range from there.
/// </summary>
public sealed class RangeCutOriginTests
{
    // a different chord in each of 10 bars, so a cut from the wrong bar is another sound
    private static string Song(string placed) => "composition \"cut\" { ample 1  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 10 {\n  chords Am F C G Dm Em Bb E A D\n}\n"
        + $"synth lead{placed} {{\n  from chords.notes -> notes\n}}\n";

    private static short[][] Samples(EngineRig rig, string takeId)
    {
        TakeRecord take = rig.Bank.GetTake(takeId);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "audio" or "out" or "mix" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        (StereoBuffer both, _) = ChannelAudio.Decode(ms.ToArray());
        return [both.Left, both.Right];
    }

    [Theory]
    [InlineData("", 1, 0)]
    [InlineData("", 1, 2)]
    [InlineData(" at 5 for 6", 5, 0)]
    [InlineData(" at 5 for 6", 5, 2)]
    public async Task A_range_of_a_song_without_a_master_is_the_bars_of_the_last_block_from_its_origin(string placed, int origin, int preRoll)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(placed));
        BuildReport full = await rig.Engine.BuildAsync(doc);
        short[][] whole = P.Take(rig, full, "lead");
        BuildReport range = await rig.Engine.BuildAsync(doc, new BuildOptions(Range: new BarRange(8, 1)) { PreRollBars = preRoll });
        Assert.NotNull(range.MasterTakeId);
        short[][] cut = Samples(rig, range.MasterTakeId!);
        long at = (8L - origin) * P.Bar;   // bar 8 of the song in a take that starts at bar `origin`
        Assert.True(cut[0].LongLength >= P.Bar, $"the cut has {cut[0].LongLength} frames");
        Assert.True(whole[0].Skip((int)at).Take((int)P.Bar).Any(v => v != 0), "the reference bar is silent: the fixture tests nothing");
        int differ = 0;
        for (int i = 0; i < P.Bar; i++)
        {
            for (int c = 0; c < 2; c++) differ += cut[c][i] != whole[c][at + i] ? 1 : 0;
        }

        Assert.Equal(0, differ);
    }
}
