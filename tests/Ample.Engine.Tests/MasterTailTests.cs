using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary><c>tail on</c>: a reverb after the mixer dies out after the last bar instead of being cut there; <c>tail off</c> keeps the song's length.</summary>
[Trait("Category", "Engine")]
public sealed class MasterTailTests
{
    private static string Song(string tail, int ample = 2) =>
        "composition \"demo\" { ample " + ample + "  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "piano keys at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "mixer mix {\n  from keys.audio -> audio1\n}\n"
        + "reverb room {\n  from mix.audio -> audio\n  mix 60\n  size 95\n}\n"
        + "master master bake {\n  from room.audio -> audio\n" + tail + "}\n";

    private static (int Frames, int Rate, short[] Left) Read(byte[] wav)
    {
        (StereoBuffer both, int rate) = ChannelAudio.Decode(wav);
        return (both.Left.Length, rate, both.Left);
    }

    [Fact]
    public async Task Tail_on_lets_the_reverb_die_out_after_the_last_bar_and_tail_off_ends_at_it()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport off = await r.Engine.BuildAsync(EngineRig.Parse(Song("  tail off\n")), new BuildOptions());
        BuildReport on = await r.Engine.BuildAsync(EngineRig.Parse(Song("  tail on\n")), new BuildOptions());
        Assert.DoesNotContain(on.Blocks, b => b.Status == "failed");

        (int offFrames, int rate, short[] offLeft) = Read(r.Master(off));
        (int onFrames, _, short[] onLeft) = Read(r.Master(on));
        int songEnd = 2 * 2 * rate;   // two bars of two seconds
        Assert.Equal(songEnd, offFrames);
        Assert.True(onFrames > songEnd + rate / 10, $"the tail is {onFrames - songEnd} frames");
        Assert.True(onFrames < songEnd + (int)(MasterTail.CapSeconds * rate), "the tail is cut where it is quiet, before the cap");
        Assert.Equal(offLeft, onLeft[..songEnd]);   // the song itself does not change
        Assert.Contains(onLeft[songEnd..(songEnd + rate / 10)], s => Math.Abs((int)s) > 4);   // the reverb rings on
    }

    private static async Task<(int Frames, short[] Left)> Frames(EngineRig r, string song)
    {
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(song), new BuildOptions());
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (int frames, _, short[] left) = Read(r.Master(report));
        return (frames, left);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Ample_2_without_the_option_has_the_tail_and_tail_off_is_the_old_length()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        (int none, short[] noneLeft) = await Frames(r, Song(string.Empty));
        (int on, short[] onLeft) = await Frames(r, Song("  tail on\n"));
        (int off, short[] offLeft) = await Frames(r, Song("  tail off\n"));
        int songEnd = 2 * 2 * 44100;
        Assert.Equal(on, none);
        Assert.Equal(onLeft, noneLeft);
        Assert.True(none > songEnd + 4410, $"the tail is {none - songEnd} frames");
        Assert.Equal(songEnd, off);
        Assert.Equal(offLeft, noneLeft[..songEnd]);
    }

    [Fact]
    public async Task Ample_1_has_no_tail_and_renders_as_tail_off()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        (int one, short[] oneLeft) = await Frames(r, Song(string.Empty, 1));
        (int off, short[] offLeft) = await Frames(r, Song("  tail off\n", 1));
        Assert.Equal(2 * 2 * 44100, one);
        Assert.Equal(off, one);
        Assert.Equal(offLeft, oneLeft);   // bit-identical to the song before the default changed
        (int forced, _) = await Frames(r, Song("  tail on\n", 1));
        Assert.True(forced > one, "tail on in ample 1 still asks for the tail");
    }

    [Fact]
    public void The_upgrade_step_writes_tail_off_only_where_no_tail_is_written()
    {
        Ample.Language.BlockNode Master(string tail) => EngineRig.Parse(Song(tail, 1)).Blocks.Single(b => b.Type == "master");
        Assert.Equal("off", Ample.Language.AmpleVersions.UpgradeBlock(Master(string.Empty), 1).Parameters.Single(p => p.Name == "tail").Value);
        Assert.Equal("on", Ample.Language.AmpleVersions.UpgradeBlock(Master("  tail on\n"), 1).Parameters.Single(p => p.Name == "tail").Value);
    }

    [Fact]
    public void The_end_is_where_every_channel_stays_quiet_for_the_window()
    {
        const int rate = 1000;
        short[] loud = new short[5000];
        for (int i = 0; i < 1500; i++) loud[i] = 1000;   // the song (1000 samples) and 500 samples of tail
        short[] quiet = new short[5000];
        quiet[1700] = 3000;   // one click later in the other channel: that channel is not quiet before it
        Assert.Equal(1500, MasterTail.End([loud], 1000, rate));
        Assert.Equal(1701, MasterTail.End([loud, quiet], 1000, rate));
        Assert.Equal(1000, MasterTail.End([new short[5000]], 1000, rate));
        short[] never = [.. Enumerable.Repeat((short)500, 60_000)];
        Assert.Equal(1000 + (long)(MasterTail.CapSeconds * rate), MasterTail.End([never], 1000, rate));
    }
}
