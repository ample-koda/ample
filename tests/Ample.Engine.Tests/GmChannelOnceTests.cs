using System.Runtime.CompilerServices;
using Ample.Audio.Engine;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

// A sequencer whose gm channel is stereo is rendered in two passes (left, right: SampledInstruments.Stereo); the second pass reads the
// gm take the first one made, so a channel is rendered once per build, in 16-bit songs and in ample 3 (float) songs alike.
[Trait("Category", "Sequencer")]
public sealed class GmChannelOnceTests
{
    // the notes differ from the other gm tests, so no other test fills the cache with this channel
    private const string Seq = "sequencer 1\nchannel solo gm file=tiny.sf2 program=5 pan=30\npattern p bars=1\n  solo 1:0:1:61:91 1:2:1:65:77\nplaylist\n  clip p track=1 at=1 for=1\n";

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task A_stereo_gm_channel_is_rendered_once_per_build(int ample)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "sequences"));
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "sequences", "a.seq"), Seq.Replace(":61:", ":" + (60 + ample) + ":", StringComparison.Ordinal));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "tiny.sf2"), PannedFont());
        string song = $"composition \"s\" {{ ample {ample}  tempo 120  master-seed 1 }}\nsequencer sq at 1 for 1 {{\n  file sequences/a.seq\n}}\n";

        StrongBox<int> renders = new(), asks = new();
        GmChannelCache.Renders.Value = renders;
        GmChannelCache.Asks.Value = asks;
        BuildReport report;
        try
        {
            report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        }
        finally
        {
            GmChannelCache.Renders.Value = null;
            GmChannelCache.Asks.Value = null;
        }

        BlockResult sq = report.Blocks.Single(b => b.Block == "sq");
        Assert.True(sq.Status == "rendered", sq.Message);
        // the take of the sequencer is stereo, and the gm take under it was too (the probe of the stereo passes saw it)
        TakeRecord take = rig.Bank.GetTake(sq.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == "mix").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        Assert.True(ChannelAudio.IsStereo(ms.ToArray()), "the gm channel of the test must be stereo");
        Assert.Equal(2, asks.Value);   // the left pass and the right pass
        Assert.Equal(1, renders.Value);
    }

    // the one sample of the font has a pan generator (17), so the gm take of the channel is stereo and the build makes a second pass
    private static byte[] PannedFont() => Sf2Fixture.Build(
        [("saw", 100, (10u, 90u), 60)],
        [("lead", [new Sf2Fixture.Zone((17, 250), (Sf2Fixture.SampleId, 0))])],
        [("Panned Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]);
}
