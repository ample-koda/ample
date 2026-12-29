using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The delay locked to the tempo (<c>sync</c>): the echo comes one note value after the sound, in whole samples of the bar.</summary>
public sealed class DelaySyncTests
{
    private const int Bar = 88200;   // a bar at 120 BPM and 44100 Hz

    private static async Task<StereoBuffer> RenderAsync(string delayLines, string meter = "", int ample = 1)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", "kick.wav"), Wav.Encode(new short[] { 30000, 20000, 10000 }, 44100));
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "sequences"));
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "sequences", "a.seq"), "sequencer 1\nchannel kick drum sample=samples/kick.wav vol=0\npattern p bars=1\n  kick x...............\nplaylist\n  clip p track=1 at=1 for=1\n");
        string song = $"composition \"s\" {{ ample {ample}  tempo 120" + meter + "  master-seed 1 }\n"
            + "sequencer sq at 1 for 1 {\n  file sequences/a.seq\n}\ndelay d {\n" + delayLines + "  from sq.audio -> audio\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "d").TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return StereoWav.Decode(ms.ToArray()).Buffer;
    }

    // the sound itself is the first three samples
    private static int FirstEcho(StereoBuffer heard) => Enumerable.Range(100, heard.Left.Length - 100).First(i => heard.Left[i] != 0);

    [Fact]
    public async Task Sync_puts_the_echo_one_note_value_after_the_sound()
    {
        StereoBuffer echoed = await RenderAsync("  time 250 ms\n  sync 1/4\n  feedback 0 %\n  mix 100 %\n");
        Assert.NotEqual(0, echoed.Left[Bar / 4]);       // a quarter note at 120 BPM
        Assert.Equal(0, echoed.Left[11025 + 5]);        // time is not read while sync is on
    }

    [Fact]
    public async Task Sync_off_keeps_the_time_in_milliseconds()
    {
        StereoBuffer echoed = await RenderAsync("  time 250 ms\n  feedback 0 %\n  mix 100 %\n");
        Assert.NotEqual(0, echoed.Left[11025]);
        Assert.Equal(0, echoed.Left[Bar / 4 + 5]);
    }

    [Fact]
    public async Task Triplets_divide_the_bar_by_the_number_of_triplets()
    {
        StereoBuffer echoed = await RenderAsync("  sync 1/8t\n  feedback 0 %\n  mix 100 %\n");
        Assert.NotEqual(0, echoed.Left[Bar / 12]);
    }

    [Theory]
    [InlineData("1/2d", 66150)]   // three quarter notes of 22050 samples
    [InlineData("1/4d", 33075)]
    [InlineData("1/8d", 16538)]   // 16537.5
    [InlineData("1/16d", 8269)]   // 8268.75
    [InlineData("1/8d step", 16538)]
    public async Task A_dotted_note_is_one_and_a_half_times_as_long(string sync, int samples)
    {
        StereoBuffer echoed = await RenderAsync($"  sync {sync}\n  feedback 0 %\n  mix 100 %\n", ample: 4);
        Assert.Equal(samples, FirstEcho(echoed));
    }

    // ample 1 read a word it did not know as off, and still does
    [Fact]
    public async Task In_an_ample_1_song_a_dotted_note_plays_the_time_as_before()
    {
        StereoBuffer echoed = await RenderAsync("  time 250 ms\n  sync 1/8d\n  feedback 0 %\n  mix 100 %\n");
        Assert.Equal(11025, FirstEcho(echoed));
    }

    [Fact]
    public async Task In_three_four_an_eighth_is_still_an_eighth_note()
    {
        // bug 26 (Studio bug hunt 2026-11-24): the note value was a part of the bar, so in 3/4 the echo of 1/8 came after 8269 samples instead of 11025 (delay 2)
        StereoBuffer echoed = await RenderAsync("  sync 1/8\n  feedback 0 %\n  mix 100 %\n", "  meter 3/4");
        int[] heard = [.. Enumerable.Range(100, echoed.Left.Length - 100).Where(i => echoed.Left[i] != 0).Take(5)];
        Assert.True(heard.Length > 0 && heard[0] == 11025, "first echo samples: " + string.Join(",", heard) + " of " + echoed.Left.Length);
        Assert.Equal(0, echoed.Left[8269 + 5]);
    }
}
