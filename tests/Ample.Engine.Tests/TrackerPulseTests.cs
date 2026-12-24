using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A tracker block in the segments of Pulse: exact is Build bar by bar, the key names the music and not its place, and a far jump is near at once and exact later.</summary>
public sealed class TrackerPulseTests
{
    private const int Bar = TrackerSongs.Bar;

    private static readonly Dictionary<string, byte[]> None = new(StringComparer.Ordinal);

    // 16-bit takes, so that the blocks play from their twins and the planner adds the steps that Build adds
    private static string Song(string name, string lines = "", string mixer = "", string place = "") =>
        TrackerSongs.Song(name, "  takes 16\n" + lines, place, more: mixer + "master m {\n  from " + (mixer.Length > 0 ? "mix" : "t") + ".audio -> audio\n}\n")
            .Replace("ample 4 ", "ample 4  takes 16 ", StringComparison.Ordinal);

    private const string Lanes = "  lanes lane1=1 lane2=2 lane3=3\n";
    private const string Mixer = "mixer mix {\n  inputs 3\n  from t.lane1 -> audio1\n  from t.lane2 -> audio2\n  from t.lane3 -> audio3\n}\n";

    private static Planner PlannerOf(TrackerRig rig, string song, int bars, SegmentStore? store = null, StateLedger? ledger = null) =>
        new(EngineRig.Spec, TrackerRig.Parse(song), None, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger ?? new StateLedger()) { ProjectRoot = rig.Root };

    [Theory]
    [InlineData("two", false)]
    [InlineData("two", true)]
    [InlineData("nna", false)]
    [Trait("Tracker", "V-13")]
    public async Task Every_bar_and_every_jump_is_the_build(string name, bool lanes)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        string song = lanes ? Song(name, Lanes, Mixer) : Song(name), block = lanes ? "mix" : "t";
        BuildReport built = await rig.BuildAsync(song);
        short[][] want = P.Take(rig.Rig, built, block);
        SegmentStore store = new(1L << 30, Bar, maxSegmentBars: 1);
        Planner planner = PlannerOf(rig, song, 2, store);
        for (int bar = 0; bar < 2; bar++) Assert.Equal(0, P.Differ(planner.Range(block, (long)bar * Bar, (long)(bar + 1) * Bar), want, (long)bar * Bar, (long)(bar + 1) * Bar));
        Assert.Contains(want[0], v => v != 0);
        // a planner that begins in the second bar, and one that asks for a piece over the bar line
        Assert.Equal(0, P.Differ(PlannerOf(rig, song, 2).Range(block, Bar, 2L * Bar), want, Bar, 2L * Bar));
        Assert.Equal(0, P.Differ(PlannerOf(rig, song, 2).Range(block, Bar - 777, Bar + 5000), want, Bar - 777, Bar + 5000));
    }

    [Fact]
    [Trait("Tracker", "V-29")]
    public async Task With_the_ticks_of_OpenMPT_every_bar_is_the_build()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = Song("two", "  tempo 137\n  ticks openmpt\n");
        short[][] want = P.Take(rig.Rig, await rig.BuildAsync(song), "t");
        Planner planner = PlannerOf(rig, song, 2);
        for (int bar = 0; bar < 2; bar++) Assert.Equal(0, P.Differ(planner.Range("t", (long)bar * Bar, (long)(bar + 1) * Bar), want, (long)bar * Bar, (long)(bar + 1) * Bar));
        Assert.Equal(0, P.Differ(PlannerOf(rig, song, 2).Range("t", Bar - 777, Bar + 5000), want, Bar - 777, Bar + 5000));
    }

    [Fact]
    [Trait("Tracker", "V-13")]
    public async Task The_lanes_in_one_store_are_not_mixed_up()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = Song("two", Lanes, Mixer);
        Planner planner = PlannerOf(rig, song, 2, new SegmentStore(1L << 30, Bar, maxSegmentBars: 1));
        string[] keys = [.. Enumerable.Range(1, 3).Select(n => planner.SegKey($"t~lane{n}", 0, Bar, null))];
        Assert.Equal(3, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    [Trait("Tracker", "V-14")]
    public async Task The_key_names_the_music_and_not_the_file()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = Song("two"), trackers = Path.Combine(rig.Root, "trackers");
        string Key(string text) => PlannerOf(rig, text, 2).SegKey("t", Bar, 2L * Bar, null);
        string before = Key(song);
        Assert.Equal(before, Key(song));
        File.Copy(Path.Combine(trackers, "two.ampletracker"), Path.Combine(trackers, "other.ampletracker"));
        Assert.Equal(before, Key(song.Replace("two.ampletracker", "other.ampletracker", StringComparison.Ordinal)));

        string text = await File.ReadAllTextAsync(Path.Combine(trackers, "two.ampletracker"));
        int note = text.IndexOf("C-5 01", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(trackers, "other.ampletracker"), text[..note] + "D-5 01" + text[(note + 6)..]);
        Assert.NotEqual(before, Key(song.Replace("two.ampletracker", "other.ampletracker", StringComparison.Ordinal)));
        Assert.NotEqual(before, Key(Song("two", "  gain -3 dB\n")));
        Assert.NotEqual(before, Key(Song("two", "  mute 1\n")));
        Assert.NotEqual(before, Key(Song("two", "  ticks openmpt\n")));
    }

    [Fact]
    [Trait("Tracker", "V-15")]
    [Trait("Speed", "Slow")]
    public async Task A_jump_to_the_end_of_a_long_module_replays_few_bars_once_the_states_are_there()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        const int bars = 60;
        string song = Song("big", place: FormattableString.Invariant($"at 1 for {bars}"));
        StateLedger ledger = new();
        Planner planner = PlannerOf(rig, song, bars, new SegmentStore(1L << 30, Bar, maxSegmentBars: 1), ledger);
        _ = planner.SegKey("t", (bars - 1L) * Bar, (long)bars * Bar, null);   // the pass over the states
        planner.Range("t", 0, Bar);   // the place that is listened to goes back to the start
        long before = ledger.RecomputedBars;
        short[][] last = planner.Range("t", (bars - 1L) * Bar, (long)bars * Bar);
        Assert.InRange(ledger.RecomputedBars - before, 0, 8);
        Assert.Contains(last[0], v => v != 0);
    }

    [Fact]
    [Trait("Tracker", "V-16")]
    [Trait("Speed", "Slow")]
    public async Task The_states_stay_under_the_bound_of_the_ledger()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        const int bars = 40;
        string song = Song("big", place: FormattableString.Invariant($"at 1 for {bars}"));
        long one = 8L * new TrackerRun(TrackerRig.Prepared("big", bars)).StateWords;
        StateLedger ledger = new() { MaxStateBytes = 5 * one };
        Planner planner = PlannerOf(rig, song, bars, new SegmentStore(1L << 30, Bar, maxSegmentBars: 1), ledger);
        for (int bar = 0; bar < bars; bar++)
        {
            _ = planner.SegKey("t", (long)bar * Bar, (bar + 1L) * Bar, null);
            Assert.True(ledger.StateBytes <= ledger.MaxStateBytes + one, $"{ledger.StateBytes} bytes at bar {bar + 1}");
        }
    }

    [Fact]
    [Trait("Tracker", "V-17")]
    public async Task A_quick_start_begins_at_the_row_and_says_that_it_is_close()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        const int bars = 60;
        string song = Song("big", place: FormattableString.Invariant($"at 1 for {bars}"));
        Planner planner = PlannerOf(rig, song, bars);
        long start = 50L * Bar;
        ApproximateResult near = planner.ApproxRange("t", start, start + Bar, 0, 1, null, CancellationToken.None);
        Assert.True(near.ApproximateStarts > 0);
        Assert.Equal(Bar, near.RenderedFrames);   // nothing was played before the place
        Assert.Contains(near.Frames[0], v => v != 0);

        // the beginning is no approximation
        ApproximateResult first = planner.ApproxRange("t", 0, Bar, 0, 1, null, CancellationToken.None);
        Assert.Equal(0, first.ApproximateStarts);
        Assert.Equal(0, P.Differ(first.Frames, PlannerOf(rig, song, bars).Range("t", 0, 2L * Bar), 0, Bar));
    }

    [Fact]
    [Trait("Tracker", "V-17")]
    public void A_quick_start_plays_the_row_that_sounds_there_at_the_tempo_of_that_row()
    {
        // every row of `two` strikes what the module strikes, so at a row where nothing hangs over from before the two are the same
        TrackerPrepared whole = TrackerRig.Prepared("two", 2);
        TrackerPrepared near = TrackerNear.Of(whole, Bar + 100)!;
        Assert.Equal(1, near.Plan.Options.StartOrder + (near.Plan.Options.StartRow / 16));
        Assert.Equal((Bar, 2L * Bar), near.Places.Parts.Single());
        Assert.Equal(whole.Places.Frames, near.Places.Frames);
        Assert.Null(TrackerNear.Of(whole, 100));   // the first row: the start itself is as near
        Assert.Null(TrackerNear.Of(whole, 2L * Bar));
        TrackerRun run = new(near);
        float[] sound = new float[2 * Bar];
        run.WalkTo(Bar, CancellationToken.None);
        run.Render([sound], Bar);
        Assert.True(TrackerRig.Peak(sound) > 0.01f);
    }

    [Fact]
    [Trait("Tracker", "V-18")]
    [Trait("Speed", "Slow")]
    public async Task A_loop_of_two_bars_is_the_same_a_hundred_times()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = Song("two", Lanes, Mixer);
        // a small store: the rounds are made again, not only read again
        Planner planner = PlannerOf(rig, song, 2, new SegmentStore(4L * Bar, Bar, maxSegmentBars: 1));
        short[][] first = planner.Range("mix", 0, 2L * Bar);
        for (int round = 1; round < 100; round++)
        {
            for (int bar = 0; bar < 2; bar++) Assert.Equal(0, P.Differ(planner.Range("mix", (long)bar * Bar, (bar + 1L) * Bar), first, (long)bar * Bar, (bar + 1L) * Bar));
        }
    }

    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Quick)]
    [Trait("Tracker", "V-19")]
    public async Task A_song_with_nothing_but_a_file_plays_in_a_session(PulseMode mode)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", Lanes, more: string.Empty);
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Rig.Engine, rig.Rig.Bank, EngineRig.Spec, TrackerRig.Parse(song), rig.Root, PulseOptions.Default with { Mode = mode, Keep = false }, _ => { });
        short[] left = new short[4096], right = new short[4096];
        long got = 0;
        int peak = 0;
        for (Stopwatch watch = Stopwatch.StartNew(); got < Bar && watch.Elapsed < TimeSpan.FromSeconds(60);)
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(5);
            for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs((int)left[i]));
            got += n;
        }

        Assert.True(got >= Bar, $"{got} frames");
        Assert.True(peak > 300, $"peak {peak}");
    }

    [Fact]
    [Trait("Tracker", "V-19")]
    public async Task One_lane_in_a_float_song_plays_that_lane_and_not_the_mix()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerSongs.Song("two", Lanes, more: "master m {\n  from t.lane3 -> audio\n}\n");
        BuildReport built = await rig.BuildAsync(song);
        float[] master = rig.Master(built);   // a float take; the session hands out 16 bits
        Assert.Contains(master, s => s != 0);
        short[] want = [.. Enumerable.Range(0, Bar).Select(i => FloatTake.Round(master[2 * i]))];
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Rig.Engine, rig.Rig.Bank, EngineRig.Spec, TrackerRig.Parse(song), rig.Root, PulseOptions.Default with { Mode = PulseMode.Exact, Keep = false }, _ => { });
        short[] left = new short[4096], right = new short[4096];
        long got = 0;
        for (Stopwatch watch = Stopwatch.StartNew(); got < Bar && watch.Elapsed < TimeSpan.FromSeconds(60);)
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(5);
            for (int i = 0; i < n && got + i < Bar; i++) Assert.True(left[i] == want[got + i],
                $"frame {got + i}: {string.Join(' ', left.Skip(i).Take(8))} and {string.Join(' ', want.Skip((int)got + i).Take(8))}");
            got += n;
        }

        Assert.True(got >= Bar, $"{got} frames");
    }

    [Fact]
    [Trait("Tracker", "V-20")]
    public async Task A_walk_that_nobody_waits_for_ends()
    {
        TrackerRun run = new(TrackerRig.Prepared("big", 200));
        using CancellationTokenSource stop = new();
        TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task walk = Task.Factory.StartNew(
            () =>
            {
                begun.SetResult();
                run.WalkTo(199L * Bar, stop.Token);
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await begun.Task;
        await stop.CancelAsync();
        Exception? why = await Record.ExceptionAsync(() => walk.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(why is null or OperationCanceledException, why?.ToString());   // it ended: by the token, or because it was there already
        Assert.True(walk.IsCompleted);

        // a reader that lets go ends the walk of its player too
        TrackerTiles tiles = new(TrackerValues.Of(TrackerRig.Prepared("big", 200)), keepStates: false);
        TrackerTiles.Reader reader = tiles.Open(0);
        reader.Close();
        reader.WalkTo(199L * Bar);
        Assert.Equal(0, tiles.Walked);
    }

    [Fact]
    [Trait("Tracker", "V-05")]
    [Trait("Speed", "Slow")]
    public void Readers_that_were_dropped_do_not_pile_up_players()
    {
        TrackerTiles tiles = new(TrackerValues.Of(TrackerRig.Prepared("big", 20)), keepStates: false, mostPlayers: 3);
        float[] into = new float[2 * 100];
        for (int i = 0; i < 12; i++)
        {
            TrackerTiles.Reader reader = tiles.Open(0);
            reader.WalkTo(((i * 5) % 12) * (long)Bar);
            reader.Read(into, 100);
        }

        Assert.InRange(tiles.Players, 1, 3);
    }
}
