using System.Diagnostics;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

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

    [Theory]
    [InlineData("exact", false, true)]
    [InlineData("exact", true, false)]   // with the plan pool nothing waits for the search
    [InlineData("quick", false, true)]
    [InlineData("quick", true, true)]
    [InlineData("dynamic", false, false)]   // it waited for its exact start already
    public async Task The_end_of_a_long_song_is_searched_after_the_start_and_that_of_a_short_one_at_once(string mode, bool pool, bool waits)
    {
        PulseMode played = Enum.Parse<PulseMode>(mode, ignoreCase: true);
        TaskCompletionSource started = new(), measured = new();
        Task Wait(bool shortSong, TimeSpan longest) => PulseSession.TailWait(shortSong, played, pool, started.Task, measured.Task, longest, CancellationToken.None);

        Assert.True(Wait(shortSong: true, Timeout.InfiniteTimeSpan).IsCompletedSuccessfully);
        await Wait(shortSong: false, TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(30));   // a host that never starts: the wait ends by itself
        Task wait = Wait(shortSong: false, Timeout.InfiniteTimeSpan);
        Assert.Equal(waits, !wait.IsCompleted);
        started.SetResult();
        if (played == PulseMode.Quick)
        {
            await Task.Yield();
            Assert.False(wait.IsCompleted, "the search began before the measures of quick were done");
        }

        measured.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData("exact")]
    [InlineData("quick")]
    [Trait("Speed", "Slow")]
    public async Task A_song_longer_than_the_limit_still_ends_where_the_build_cuts_it(string mode)
    {
        // 20 bars of two seconds
        string song = Song.Replace("at 1 for 2", "at 1 for 20", StringComparison.Ordinal)
            .Replace("chords Am F", "chords " + string.Join(' ', Enumerable.Repeat("Am F", 10)), StringComparison.Ordinal);
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer take, _) = ChannelAudio.Decode(built.Master(report));

        using EngineRig fresh = await EngineRig.CreateAsync();
        Stopwatch watch = Stopwatch.StartNew();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot,
            PulseOptions.Default with { Mode = Enum.Parse<PulseMode>(mode, ignoreCase: true) }, output.WriteLine);
        session.Input.Seek(0);
        while (session.TailEnd is null && watch.Elapsed < TimeSpan.FromSeconds(120)) await Task.Delay(50);

        // The search for the end waits for the start, so the start is there when the end is. Two exceptions: exact with the plan pool (8 cores or more) runs the
        // search beside the start, and after LongestHold (a slow machine) nobody waits any longer. The test above has the rule for every mode
        bool waits = mode == "quick" || PlanPool.ConfiguredWorkers() == 1;
        bool held = watch.Elapsed < PulseSession.LongestHold - TimeSpan.FromSeconds(1);
        if (waits && held) Assert.True(session.Input.FirstPrimed.IsCompleted, "the end was searched before the song had started");
        await session.Input.FirstPrimed.WaitAsync(TimeSpan.FromSeconds(120));
        Assert.Equal(take.Left.Length, session.TailEnd);
    }

    [Fact]
    public async Task A_planner_range_with_a_cancelled_token_stops_at_once()
    {
        using EngineRig built = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await built.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(built, report, "chords") };
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        Planner planner = new(EngineRig.Spec, AmpleVersions.ForBuild(doc), notes, 2, P.FromStart);
        Assert.ThrowsAny<OperationCanceledException>(() => planner.Range("master", 0, 4L * P.Bar, cancel.Token));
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

    // the build cuts a float take by its floats: the same tail read as 16-bit steps ends more than a thousand frames later
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_float_song_ends_where_the_build_cuts_its_float_master()
    {
        string song = Song.Replace("ample 2", "ample 3", StringComparison.Ordinal);
        Assert.Contains("ample 3", song, StringComparison.Ordinal);
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        byte[] master = built.Master(report);
        Assert.True(FloatTake.Is(master), "the master is not a float take");
        long want = FloatTake.Decode(master).Left.Length;

        using EngineRig fresh = await EngineRig.CreateAsync();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact }, output.WriteLine);
        Stopwatch watch = Stopwatch.StartNew();
        while (!session.EndSettled && watch.Elapsed < TimeSpan.FromSeconds(120)) await Task.Delay(50);
        Assert.Equal(want, session.TailEnd);
    }

    private static float[] Widen(short[] take, long from, long to) => [.. take[(int)from..(int)to].Select(v => v / 32768f)];

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Speed", "Slow")]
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
        long found = PulseSession.FindTailEnd((a, b) => { pieces++; return [Widen(take[0], a, b), Widen(take[1], a, b)]; }, songEnd, length, rate, CancellationToken.None);
        output.WriteLine($"{name}: {found} in {pieces} pieces");
        Assert.Equal(whole, found);
    }
}

/// <summary>A close of a Pulse session with the tail on: it measures time, so it runs alone.</summary>
[Trait("Category", "Engine")]
[Collection("Build resource measurements (process-wide gauge)")]
public sealed class PulseTailCloseTests(ITestOutputHelper output)
{
    // a long song with the tail on: finding the tail makes the master up to the song's end first. A close does not wait for that work (58 s on the
    // metrics workload in ample 2 before the fix, 0.01 s in ample 1)
    [Fact]
    public async Task A_close_does_not_wait_for_the_tail_search()
    {
        System.Text.StringBuilder song = new("composition \"long tail\" { ample 2  tempo 120  master-seed 7 }\n");
        song.Append("midi-clip chords at 1 for 64 {\n  chords Am F C G\n}\n");
        for (int c = 0; c < 6; c++)
        {
            song.Append(CultureInfo.InvariantCulture, $"piano keys{c} at 1 for 64 {{\n  from chords.notes -> notes\n}}\n");
            song.Append(CultureInfo.InvariantCulture, $"reverb fx{c} {{\n  from keys{c}.audio -> audio\n}}\n");
        }

        song.Append("mixer mix {\n");
        for (int c = 0; c < 6; c++) song.Append(CultureInfo.InvariantCulture, $"  from fx{c}.audio -> audio{c + 1}\n");
        song.Append("}\nmaster master {\n  from mix.audio -> audio\n}\n");
        using EngineRig fresh = await EngineRig.CreateAsync();
        PulseOptions exact = PulseOptions.Default with { Mode = PulseMode.Exact };
        PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song.ToString()), fresh.ProjectRoot, exact, output.WriteLine);
        Assert.NotNull(session.SongEnd);
        await Task.Delay(300);   // test-pattern-ok: a floor so the tail search is under way; it cannot fail by being slow (the search of this song takes about a minute)
        Assert.Null(session.TailEnd);
        Stopwatch watch = Stopwatch.StartNew();
        session.Dispose();
        output.WriteLine($"closed in {watch.Elapsed.TotalSeconds:0.000} s");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"the close took {watch.Elapsed.TotalSeconds:0.0} s");
    }
}
