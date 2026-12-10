using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse plays the master's tail (<c>tail on</c>): the mixer, the effect after it and the master run on after the last bar, and play ends at the frame the
/// build cuts its master take at, with the build's frames.
/// </summary>
[Trait("Category", "Engine")]
public sealed class PulseTailTests(ITestOutputHelper output)
{
    // ample 2 without tail: the master has its tail. Two bars of two seconds, a delay after the mixer rings on
    private const string Song = "composition \"tail\" { ample 2  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "piano keys at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "mixer mix {\n  from keys.audio -> audio1\n}\n"
        + "delay fx {\n  time 300 ms\n  feedback 40 %\n  from mix.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    [Fact]
    public async Task Exact_plays_the_tail_and_ends_where_the_build_cuts_the_master()
    {
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(Song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer take, int rate) = ChannelAudio.Decode(built.Master(report));
        long songEnd = 2L * 2 * rate;
        Assert.True(take.Left.Length > songEnd + rate / 10, $"the build's tail is {take.Left.Length - songEnd} frames");

        using EngineRig fresh = await EngineRig.CreateAsync();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(Song), fresh.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact }, output.WriteLine);
        Assert.Equal(songEnd, session.SongEnd);
        Stopwatch watch = Stopwatch.StartNew();
        while (session.TailEnd is null && watch.Elapsed < TimeSpan.FromSeconds(120)) await Task.Delay(50);
        Assert.Equal(take.Left.Length, session.TailEnd);
        Assert.Equal(take.Left.Length, session.Input.Length);

        // from one bar before the end of the song to the end: every frame as the build made it, then nothing more
        long place = songEnd - (2L * rate), got = 0, end = take.Left.Length;
        session.Input.Seek(place);
        short[] left = new short[512], right = new short[512];
        long differ = 0, first = -1;
        watch.Restart();
        while (place + got < end && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(2);
            for (int i = 0; i < n && place + got + i < end; i++)
            {
                long at = place + got + i;
                if (left[i] == take.Left[at] && right[i] == take.Right[at]) continue;
                differ++;
                if (first < 0) first = at;
            }

            got += n;
        }

        output.WriteLine($"{got} frames from {place}, {differ} differ (first at {first}), tail end {session.TailEnd}");
        Assert.Equal(end - place, got);
        Assert.Equal(0, differ);
        Assert.Equal(0, session.Input.Pull(left, right));
    }

    [Fact]
    public void Ample_1_and_tail_off_keep_the_song_length()
    {
        Assert.Null(PulseSession.TailMaster(AmpleVersions.ForBuild(EngineRig.Parse(Song.Replace("ample 2", "ample 1", StringComparison.Ordinal)))));
        Assert.Null(PulseSession.TailMaster(EngineRig.Parse(Song.Replace("from fx.audio -> audio\n", "from fx.audio -> audio\n  tail off\n", StringComparison.Ordinal))));
    }

    // a take of the master: loud song, then the signal of the case after it
    private static short[][] Signal(int length, Func<int, short> after, long songEnd, bool stereoDiffers)
    {
        short[] l = new short[length], r = new short[length];
        for (int i = 0; i < length; i++)
        {
            l[i] = i < songEnd ? (short)2000 : after(i);
            r[i] = stereoDiffers && i == length / 2 ? (short)3000 : l[i];
        }

        return [l, r];
    }

    public static TheoryData<string, int, long> Cases => new()
    {
        { "silent after the song", 200_000, 50_000 },
        { "a ring of 1.5 s", 200_000, 50_000 },
        { "never quiet, longer than the cap", 1_500_000, 10_000 },
        { "never quiet, ends before the cap", 120_000, 50_000 },
        { "a click in the other channel", 300_000, 50_000 },
        { "quiet just at the end of a piece", 200_000, 50_000 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_end_read_in_pieces_is_the_end_over_the_whole_take(string name, int length, long songEnd)
    {
        const int rate = 44100;
        Func<int, short> after = name switch
        {
            "a ring of 1.5 s" => i => i < songEnd + 66150 ? (short)(1000 - (int)((i - songEnd) * 1000 / 66150)) : (short)0,
            "never quiet, longer than the cap" or "never quiet, ends before the cap" => _ => 500,
            "quiet just at the end of a piece" => i => i < songEnd + (4 * 13230) - 13230 + 7 ? (short)400 : (short)0,   // ends near the first piece's edge
            _ => _ => 0,
        };
        short[][] take = Signal(length, after, songEnd, name == "a click in the other channel");
        long whole = MasterTail.End(take, songEnd, rate);
        int pieces = 0;
        long found = PulseSession.FindTailEnd((a, b) => { pieces++; return [take[0][(int)a..(int)b], take[1][(int)a..(int)b]]; }, songEnd, length, rate, CancellationToken.None);
        output.WriteLine($"{name}: {found} in {pieces} pieces");
        Assert.Equal(whole, found);
    }
}
