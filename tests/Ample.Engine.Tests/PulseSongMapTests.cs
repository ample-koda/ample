using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>Pulse over a song whose tempo or meter changes later: every frame is the build's, from the start and after a seek to each side of a change (T-15, T-16).</summary>
[Trait("Category", "Engine")]
public sealed class PulseSongMapTests(ITestOutputHelper output)
{
    // two instruments, a synced delay and a mixer that places the second one at bar 3
    private static string Song(string settings, int bars) => SongMapBuildTests.Head(settings)
        + $"midi-clip chords at 1 for {bars} {{\n  chords Am F\n}}\n"
        + $"synth pad at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + "midi-clip line at 3 for 2 {\n  notes \"1:0:1:69:100 2:1:0.5:72:100\"\n}\nsynth lead at 3 for 2 {\n  from line.notes -> notes\n}\n"
        + "delay echo {\n  sync 1/8\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  from pad.audio -> audio1\n  from echo.audio -> audio2\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    private async Task<PulseSession> OpenAsync(EngineRig rig, string song, PulseMode mode) => await PulseSession.OpenAsync(
        rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, output.WriteLine);

    private static async Task<(StereoBuffer Take, BuildReport Report)> BuiltAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer take, _) = ChannelAudio.Decode(rig.Master(report));
        return (take, report);
    }

    // the first frame of a stretch that is not the build's, or -1
    private static async Task<long> DifferAsync(PulseSession session, StereoBuffer take, long from, long to)
    {
        session.Input.Seek(from);
        short[] left = new short[512], right = new short[512];
        long at = from;
        Stopwatch patience = Stopwatch.StartNew();
        while (at < to)
        {
            // test-pattern-ok: a bound that only shows the ring did not hang; the whole pull takes a few seconds
            Assert.True(patience.Elapsed < TimeSpan.FromSeconds(120), $"no sound at frame {at}");
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(2);
            for (int i = 0; i < n && at + i < to; i++)
            {
                if (left[i] != take.Left[at + i] || right[i] != take.Right[at + i]) return at + i;
            }

            at += n;
        }

        return -1;
    }

    [Theory]
    [Trait("Tracker", "T-15")]
    [InlineData(SongMapBuildTests.TempoAt3, 5, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.Ramp, 5, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.MeterAt9, 11, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.TempoAt3, 5, PulseMode.Quick)]
    [InlineData(SongMapBuildTests.MeterAt9, 11, PulseMode.Dynamic)]
    [Trait("Speed", "Slow")]
    public async Task Every_frame_is_the_builds_also_after_a_seek_to_each_bar(string settings, int bars, PulseMode mode)
    {
        string song = Song(settings, bars);
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (StereoBuffer take, _) = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await OpenAsync(rig, song, mode);
        Assert.Equal(take.Left.LongLength, session.Length);
        Assert.Equal(take.Left.LongLength, session.Input.Length);
        Assert.True(take.Left.LongLength >= clock.BarStart(bars + 1));
        Assert.Equal(-1, await DifferAsync(session, take, 0, take.Left.LongLength));
        for (int bar = bars; bar >= 1; bar -= 2)
        {
            long start = clock.BarStart(bar);
            Assert.Equal(-1, await DifferAsync(session, take, Math.Max(0, start - 300), Math.Min(take.Left.LongLength, start + 3000)));
        }

        Assert.Null(session.Failure);
    }

    [Fact]
    [Trait("Tracker", "T-16")]
    [Trait("Speed", "Slow")]
    public async Task A_loop_over_a_bar_of_seven_eighths_and_one_of_four_quarters_is_as_long_as_both()
    {
        string song = Song("tempo 120  meter 4/4  meter 7/8 at 2  meter 4/4 at 3", 5);
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        long from = clock.BarStart(2), to = clock.BarStart(4);
        Assert.Equal(77175 + 88200, to - from);
        (StereoBuffer take, _) = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await OpenAsync(rig, song, PulseMode.Exact);
        for (int lap = 0; lap < 2; lap++) Assert.Equal(-1, await DifferAsync(session, take, from, to));
    }

    [Fact]
    [Trait("Tracker", "T-15")]
    public async Task Opening_again_after_a_change_builds_only_what_changed()
    {
        string song = Song(SongMapBuildTests.TempoAt3, 5);
        using EngineRig rig = await EngineRig.CreateAsync();
        using (PulseSession first = await OpenAsync(rig, song, PulseMode.Exact)) Assert.True(first.Length > 0);
        string louder = song.Replace("  from mix.audio -> audio\n", "  gain -3 dB\n  from mix.audio -> audio\n", StringComparison.Ordinal);
        BuildReport again = await rig.Engine.BuildAsync(EngineRig.Parse(louder));
        Assert.All(again.Blocks.Where(b => b.Block != "master"), b => Assert.Equal("cached", b.Status));
    }

    [Fact]
    public void A_song_with_one_tempo_is_not_mapped()
    {
        Assert.False(PulseSession.IsMapped(EngineRig.Parse(Song("tempo 120", 4))));
        Assert.True(PulseSession.IsMapped(EngineRig.Parse(Song(SongMapBuildTests.TempoAt3, 4))));
    }
}
