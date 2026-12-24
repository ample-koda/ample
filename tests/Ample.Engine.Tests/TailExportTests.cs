using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>A mixer or bus take of a song with <c>tail on</c> exported on its own ends where the build cut the master take; with <c>tail off</c> nothing is cut.</summary>
[Trait("Category", "Engine")]
public sealed class TailExportTests
{
    private static string Song(string tail) => "composition \"tail\" { ample 2  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "piano keys at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "bus drums {\n  from keys.audio -> audio1\n}\n"
        + "mixer mix {\n  from drums.audio -> audio1\n}\n"
        + "reverb room {\n  from mix.audio -> audio\n  mix 60\n  size 95\n}\n"
        + "master master {\n  from room.audio -> audio\n" + tail + "}\n";

    private static byte[] Wav(EngineRig r, string takeId)
    {
        using Stream s = r.Bank.OpenData(r.Bank.GetTake(takeId).Data[0].DataId);
        using MemoryStream copy = new();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    private static string TakeOf(BuildReport report, string block) => report.Blocks.Single(b => b.Block == block).TakeId!;

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_and_a_bus_take_end_where_the_master_take_ends()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(Song(string.Empty)), new BuildOptions());
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer master, int rate) = ChannelAudio.Decode(r.Master(report));
        (long Frames, int Rate)? cut = TailExport.Cut(r.Bank, report.MasterTakeId);
        Assert.Equal((master.Left.LongLength, rate), cut);

        foreach (string block in new[] { "mix", "drums", "room" })
        {
            byte[] whole = Wav(r, TakeOf(report, block));
            (StereoBuffer before, _) = ChannelAudio.Decode(whole);
            Assert.True(before.Left.Length > master.Left.Length, $"{block}: the take holds the tail bars ({before.Left.Length})");
            (StereoBuffer after, int afterRate) = ChannelAudio.Decode(TailExport.CutTo(whole, cut!.Value));
            Assert.Equal(master.Left.Length, after.Left.Length);
            Assert.Equal(rate, afterRate);
            Assert.True(before.Left.AsSpan(0, after.Left.Length).SequenceEqual(after.Left), $"{block}: the kept frames are the take's");
            Assert.True(before.Right.AsSpan(0, after.Right.Length).SequenceEqual(after.Right), $"{block}: the kept frames are the take's (right)");
        }

        byte[] keys = Wav(r, TakeOf(report, "keys"));
        Assert.Same(keys, TailExport.CutTo(keys, cut!.Value));   // an instrument take is not longer than the song
    }

    [Fact]
    public async Task With_tail_off_or_no_master_take_nothing_is_cut()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(Song("  tail off\n")), new BuildOptions());
        Assert.Null(TailExport.Cut(r.Bank, report.MasterTakeId));
        Assert.Null(TailExport.Cut(r.Bank, null));
        Assert.Null(TailExport.Cut(r.Bank, TakeOf(report, "mix")));   // a take that is not the build's tail cut
    }
}
