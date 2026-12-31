using System.Collections.Concurrent;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Plugin blocks in quick and dynamic (S9): the plugin is asked for the sound and waited for, so nothing is built first and the first bars are those of Build. The plugins here are maths with a
/// memory: an instrument that keeps ringing and an echo with a delay of its own; Build and quick run the same maths, a piece at a time.
/// </summary>
[Collection("Plugin host (process-wide)")]
public sealed class PulsePluginLiveTests : IDisposable
{
    private const string Notes = "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n";
    private const string Tone = "plugin-instrument tone at 1 for 8 {\n  plugin \"maker.tone\"\n  from chords.notes -> notes\n}\n";
    // a clip and its plugin that begin at bar 3, with a level that moves and a pan
    private const string Later = "midi-clip late at 3 for 6 {\n  volume auto(1:-12, 4:0)\n  pan 30\n  chords Am F C G Am F\n}\nplugin-instrument tone at 3 for 6 {\n  plugin \"maker.tone\"\n"
        + "  from late.notes -> notes\n}\n";

    private const string Echo = "plugin-effect echo {\n  plugin \"maker.echo\"\n  from lead.audio -> audio\n}\n";
    private const string Piano = "piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n";

    private readonly ITestOutputHelper output;
    private readonly IPluginInstrumentHost? before = PluginInstrumentRenderer.Host;
    private readonly FakeHost host = new();
    private readonly Func<Func<string, string>, int, StreamTiming?, bool, EffectHost, IStreamingEffect?>? oldEffect = StreamingEffects.ExtendedTwin;
    private readonly IReadOnlyDictionary<string, string> oldEffects = StreamingEffects.ExtendedLabels, oldInstruments = StreamingInstruments.ExtendedLabels;
    private readonly Func<BlockNode, TemplateSpec, byte[]?, StreamTiming, int, ulong, string, IStreamingInstrument?>? oldInstrument = StreamingInstruments.ExtendedTwin;
    private string? asked;
    private int jam;   // how often the live form of Jam was asked for

    public PulsePluginLiveTests(ITestOutputHelper output)
    {
        this.output = output;
        PluginInstrumentRenderer.Host = host;
        StreamingEffects.Extend(new Dictionary<string, string> { ["plugin-effect"] = "a test twin" });
        StreamingInstruments.Extend(new Dictionary<string, string> { ["plugin-instrument"] = "a test twin" });
        StreamingEffects.ExtendedTwin = (_, _, _, _, _) =>
        {
            Interlocked.Increment(ref jam);
            asked = Environment.StackTrace;
            return null;
        };
        StreamingInstruments.ExtendedTwin = (_, _, _, _, _, _, _) =>
        {
            Interlocked.Increment(ref jam);
            asked = Environment.StackTrace;
            return null;
        };
    }

    public void Dispose()
    {
        PluginInstrumentRenderer.Host = before;
        StreamingEffects.Extend(oldEffects);
        StreamingInstruments.Extend(oldInstruments);
        StreamingEffects.ExtendedTwin = oldEffect;
        StreamingInstruments.ExtendedTwin = oldInstrument;
    }

    private static string Song(string head, string blocks, string last) =>
        $"composition \"plug\" {{ {head}  tempo 120  master-seed 7  features {{ plugins on }} }}\n{Notes}{blocks}master master {{\n  from {last}.audio -> audio\n}}\n";

    private static Task<PulseSession> OpenAsync(EngineRig rig, string song, TrackerLiveRacks? racks, ConcurrentQueue<string> log, PulseMode mode = PulseMode.Quick) =>
        PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, null, log.Enqueue, CancellationToken.None, racks);

    private static async Task<short[][]> BuiltAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.True(report.MasterTakeId is not null, string.Join("; ", report.Blocks.Select(b => b.ToString())));
        byte[] take = rig.Master(report);
        if (!FloatTake.Is(take)) return ChannelAudio.Decode(take).Buffer is { } steps ? [steps.Left, steps.Right] : [];
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(take);
        return [[.. left.Select(v => FloatTake.Round(v))], [.. right.Select(v => FloatTake.Round(v))]];
    }

    private static async Task<string[]> TakesAsync(EngineRig rig, string song) =>
        [.. (await rig.Engine.BuildAsync(EngineRig.Parse(song), new BuildOptions("bake") { PlanOnly = true })).Blocks
            .Where(b => b.Status == "cached" && b.Block is not ("chords" or "late")).Select(b => b.Block)];

    // the largest difference with Build over these bars, on the scale of 16 bits
    private int Worst(PulseSession session, short[][] want, long place, long frames)
    {
        session.Input.Seek(place);
        short[] left = new short[512], right = new short[512];
        int worst = 0, loudest = 0;
        for (long got = 0; got < frames;)
        {
            int n = 0;
            Assert.True(SpinWait.SpinUntil(() => (n = session.Input.Pull(left, right)) > 0, TimeSpan.FromSeconds(60)), session.Failure ?? $"no sound after {got} frames of {frames}");
            n = (int)Math.Min(n, frames - got);
            for (int i = 0; i < n; i++)
            {
                worst = Math.Max(worst, Math.Max(Math.Abs(left[i] - want[0][place + got + i]), Math.Abs(right[i] - want[1][place + got + i])));
                loudest = Math.Max(loudest, Math.Abs((int)want[0][place + got + i]));
            }

            got += n;
        }

        output.WriteLine($"at {place}: largest difference {worst} of 32768, loudest sample {loudest}");
        Assert.True(loudest > 1000);
        return worst;
    }

    [Theory]
    [InlineData("ample 4", Tone, "tone")]
    [InlineData("ample 3", Tone, "tone")]
    [InlineData("ample 1", Tone, "tone")]
    [InlineData("ample 4", Piano + Echo, "echo")]
    [InlineData("ample 1", Piano + Echo, "echo")]
    [InlineData("ample 4", Tone + "plugin-effect echo {\n  plugin \"maker.echo\"\n  from tone.audio -> audio\n}\nchorus wide {\n  from echo.audio -> audio\n}\n", "wide")]
    [InlineData("ample 4", Piano + "bass low at 1 for 8 {\n  from chords.notes -> notes\n}\nplugin-effect echo {\n  plugin \"maker.echo\"\n  from lead.audio -> audio\n"
        + "  from low.audio -> key\n}\n", "echo")]
    [InlineData("ample 4", Piano + Echo + "delay later {\n  from echo.audio -> audio\n}\nmixer mix {\n  from echo.audio -> audio1\n  from later.audio -> audio2\n}\n", "mix")]
    [InlineData("ample 4", Later, "tone")]
    [InlineData("ample 1", Later, "tone")]
    public async Task Quick_plays_a_plugin_live_and_from_the_first_bar_it_is_Build(string head, string blocks, string last)
    {
        string song = Song(head, blocks, last);
        short[][] want = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        host.Rendered = 0;
        using (PulseSession session = await OpenAsync(rig, song, racks, log))
        {
            foreach (string line in log) output.WriteLine(line);
            Assert.Equal(0, host.Rendered);   // no take was made of a plugin block
            if (head != "ample 1") Assert.Empty(await TakesAsync(rig, song));
            Assert.InRange(Worst(session, want, 0, 4L * P.Bar), 0, 32);

            // the plugin rings on over the units: it began once, not once per unit
            Assert.All(host.Runs, r => Assert.Equal(1, r.Begins));

            // a jump: the plugins begin again, some bars before the place
            Assert.InRange(Worst(session, want, (6L * P.Bar) + 4321, P.Bar), 0, 400);
            Assert.All(host.Runs, r => Assert.InRange(r.Begins, 1, 2));   // one that was already made as far as the lead goes on
        }

        if (jam > 0) output.WriteLine(asked);
        Assert.Equal(0, Volatile.Read(ref jam));
        Assert.All(host.Runs, r => Assert.False(r.Closed));   // given back, for the next session of this play
        racks.Dispose();
        Assert.True(SpinWait.SpinUntil(() => host.Runs.All(r => r.Closed), TimeSpan.FromSeconds(20)), "a plugin stayed open");
    }

    // Pins PLA-23: dynamic waits for a plugin too. It used the live form of Jam, which runs in real time and never waits, so its sound had gaps
    [Theory]
    [InlineData("ample 1", Tone, "tone")]
    [InlineData("ample 2", Tone, "tone")]
    [InlineData("ample 1", Piano + Echo, "echo")]
    [InlineData("ample 2", Piano + Echo, "echo")]
    [InlineData("ample 1", Later, "tone")]
    public async Task Dynamic_waits_for_a_plugin_and_never_asks_the_live_form_of_jam(string head, string blocks, string last)
    {
        string song = Song(head, blocks, last);
        short[][] want = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        host.Rendered = 0;
        using (PulseSession session = await OpenAsync(rig, song, racks, log, PulseMode.Dynamic))
        {
            Assert.Equal(0, host.Rendered);   // no take was made of a plugin block
            Assert.InRange(Worst(session, want, 0, 4L * P.Bar), 0, 32);
            Assert.InRange(Worst(session, want, (6L * P.Bar) + 4321, P.Bar), 0, 400);
        }

        foreach (string line in log) output.WriteLine(line);
        Assert.True(Volatile.Read(ref jam) == 0, asked);
    }

    // Pins: in dynamic too a plugin that cannot play live plays its take, and so does every plugin when none may run
    [Theory]
    [InlineData("  enabled off\n", true, "it is switched off")]
    [InlineData("", false, "no plugin runs in this play")]
    public async Task Dynamic_plays_the_take_of_a_plugin_that_cannot_play_live(string line, bool given, string why)
    {
        string song = Song("ample 1", Piano + Echo.Replace("  from", line + "  from", StringComparison.Ordinal), "echo");
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        using PulseSession session = await OpenAsync(rig, song, given ? racks : null, log, PulseMode.Dynamic);
        Assert.Empty(host.Runs);
        Assert.Contains(log, l => l.Contains(why, StringComparison.Ordinal));
        Assert.InRange(Worst(session, await BuiltAsync(song), 0, P.Bar), 0, 32);
        Assert.True(Volatile.Read(ref jam) == 0, asked);
    }

    // Pins: Stop is on the UI thread of the Studio and closes the plugins that wait for the next session: it never waits for one that does not end
    [Fact]
    public async Task Stop_does_not_wait_for_a_plugin_that_does_not_end()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        TrackerLiveRacks racks = new();
        using ManualResetEventSlim ends = new(false);
        host.Ends = ends;
        using (await OpenAsync(rig, Song("ample 4", Tone, "tone"), racks, new ConcurrentQueue<string>()))
        {
        }

        Task stopped = Task.Run(racks.Dispose);
        bool waited = await Task.WhenAny(stopped, Task.Delay(TimeSpan.FromSeconds(10))) != stopped;
        Assert.False(Assert.Single(host.Runs).Closed);
        ends.Set();
        await stopped;
        Assert.False(waited, "Stop waited for the plugin");
        Assert.True(SpinWait.SpinUntil(() => host.Runs.All(r => r.Closed), TimeSpan.FromSeconds(20)), "the plugin stayed open");
    }

    [Fact]
    public async Task An_edit_goes_on_with_the_same_plugin_and_two_sessions_at_once_never_share_one()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        string one = Song("ample 4", Piano + Echo, "echo"), two = one.Replace("Am F C G Am", "Dm F C G Am", StringComparison.Ordinal);
        using (await OpenAsync(rig, one, racks, log))
        {
        }

        using (PulseSession second = await OpenAsync(rig, two, racks, log))
        {
            Assert.Single(host.Runs);
            using PulseSession third = await OpenAsync(rig, one, racks, log);
            Assert.Equal(2, host.Runs.Count);
            Assert.InRange(Worst(third, await BuiltAsync(one), 0, P.Bar), 0, 32);
            Assert.InRange(Worst(second, await BuiltAsync(two), 0, P.Bar), 0, 32);
        }

        Assert.Equal(1, host.Runs.Count(r => !r.Closed));   // one waits for the next session
    }

    // Pins: the call that tells which blocks the song has stood after a return and never ran, while the test of the programs themselves was green
    [Fact]
    public async Task A_block_that_is_renamed_again_and_again_does_not_keep_a_plugin_for_every_name()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        const int Names = ContinuousRuns.MostGone + 3;
        for (int n = 0; n < Names; n++)
        {
            string name = "echo" + n;
            using PulseSession session = await OpenAsync(rig, Song("ample 4", Piano + Echo.Replace("plugin-effect echo", "plugin-effect " + name, StringComparison.Ordinal), name), racks, log);
        }

        Assert.Equal(Names, host.Runs.Count);
        const int Left = ContinuousRuns.MostGone + 1;   // those that wait, and the one of the song
        Assert.True(SpinWait.SpinUntil(() => host.Runs.Count(r => !r.Closed) == Left, 5000), $"{host.Runs.Count(r => !r.Closed)} plugins run");
    }

    [Theory]
    [InlineData(Tone, "tone")]
    [InlineData(Piano + Echo, "echo")]
    public async Task A_plugin_that_stops_is_said_and_the_block_plays_its_take_at_the_next_start(string blocks, string last)
    {
        string song = Song("ample 4", blocks, last);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        host.StopsAfter = 60;
        using (PulseSession session = await OpenAsync(rig, song, racks, log))
        {
            session.Input.Seek(0);
            short[] left = new short[512], right = new short[512];
            for (long got = 0, n = 0; got < 4L * P.Bar; got += n)
            {
                Assert.True(SpinWait.SpinUntil(() => (n = session.Input.Pull(left, right)) > 0, TimeSpan.FromSeconds(60)), $"no sound after {got} frames");
            }

            Assert.Single(log, l => l.Contains($"{last}: its plugin stopped", StringComparison.Ordinal));
        }

        Assert.All(host.Runs, r => Assert.True(r.Closed));
        host.StopsAfter = int.MaxValue;
        using PulseSession next = await OpenAsync(rig, song, racks, log);
        Assert.Single(host.Runs);   // not started again
        Assert.Equal(1, host.Rendered);
        Assert.InRange(Worst(next, await BuiltAsync(song), 0, P.Bar), 0, 32);
    }

    [Theory]
    [InlineData("  enabled off\n", "", "it is switched off")]
    [InlineData("  channels mono\n", "", "its channels are changed")]
    [InlineData("  tail 1\n", "volume up {\n  gain -3 dB\n  from echo.out2 -> audio\n}\n", "it reads echo.out2, which plays from its take")]
    [InlineData("", "normalize up {\n  from echo.audio -> audio\n}\n", "needs all of its sound first")]
    public async Task A_block_that_cannot_play_live_plays_its_take(string line, string after, string why)
    {
        string song = Song("ample 4", Piano + Echo.Replace("  from", line + "  from", StringComparison.Ordinal) + after, after.Length > 0 ? "up" : "echo");
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        using PulseSession session = await OpenAsync(rig, song, racks, log);
        output.WriteLine(string.Join("\n", log));
        Assert.Empty(host.Runs);
        Assert.Contains(log, l => l.Contains(why, StringComparison.Ordinal));
        Assert.InRange(Worst(session, await BuiltAsync(song), 0, P.Bar), 0, 32);
        Assert.Equal(0, Volatile.Read(ref jam));
    }

    // Pins: a bar of a slow song with the bars its echo rings is more than a minute; the plugin keeps what that asks for, and the sound goes on
    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(40)]
    public async Task A_slow_song_with_a_long_echo_plays_on_after_the_first_bar(int tempo)
    {
        const string LongEcho = "delay later {\n  sync 1/4\n  feedback 90\n  from tone.audio -> audio\n}\n";
        string song = Song("ample 4", Tone + LongEcho, "later").Replace("tempo 120", $"tempo {tempo}", StringComparison.Ordinal);
        Assert.Contains($"tempo {tempo}", song, StringComparison.Ordinal);
        short[][] want = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        using PulseSession session = await OpenAsync(rig, song, racks, new ConcurrentQueue<string>());
        long bar = 44100L * 240 / tempo;
        _ = Worst(session, want, 5 * bar, 2 * bar);   // it waits a minute for each piece of sound and then fails
        Assert.Single(host.Runs);
    }

    // Pins: a start in the middle begins the plugin some bars before it; the place before that needs the plugin once more, and is Build again
    [Fact]
    public async Task A_jump_back_to_what_was_not_made_begins_the_plugin_again()
    {
        string song = Song("ample 4", Tone, "tone");
        short[][] want = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        using PulseSession session = await OpenAsync(rig, song, racks, new ConcurrentQueue<string>());
        Assert.InRange(Worst(session, want, (6L * P.Bar) + 4321, P.Bar), 0, 32);
        Assert.Equal(1, Assert.Single(host.Runs).Begins);
        Assert.InRange(Worst(session, want, 0, 2L * P.Bar), 0, 32);
        Assert.Equal(2, Assert.Single(host.Runs).Begins);
    }

    [Fact]
    public async Task A_bent_clip_and_a_plugin_under_a_made_take_start_no_plugin()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        ConcurrentQueue<string> log = new();
        string bent = Song("ample 4", Tone, "tone").Replace("chords Am F C G Am F C G", "notes \"1:0:4:60:100;bend=300\"", StringComparison.Ordinal);
        using (PulseSession session = await OpenAsync(rig, bent, racks, log)) Assert.InRange(Worst(session, await BuiltAsync(bent), 0, P.Bar), 0, 32);
        Assert.Empty(host.Runs);

        // everything is built: the takes play, the exact sound for nothing
        string made = Song("ample 4", Piano + Echo + "volume down {\n  gain -3 dB\n  from echo.audio -> audio\n}\n", "down");
        await rig.Engine.BuildAsync(EngineRig.Parse(made));
        using (PulseSession session = await OpenAsync(rig, made, racks, log)) Assert.InRange(Worst(session, await BuiltAsync(made), 0, P.Bar), 0, 1);
        Assert.Empty(host.Runs);
    }

    [Fact]
    public async Task A_plugin_that_does_not_start_or_a_play_without_running_plugins_plays_the_take()
    {
        const string Bright = "eq bright {\n  high 3\n  from tone.audio -> audio\n}\n", Wide = "width wide {\n  from echo.audio -> audio\n}\n";
        string song = Song("ample 4", Tone + Bright + Echo.Replace("lead", "bright", StringComparison.Ordinal) + Wide, "wide");
        short[][] want = await BuiltAsync(song);
        foreach (bool given in new[] { true, false })
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            using TrackerLiveRacks racks = new();
            ConcurrentQueue<string> log = new();
            host.Refuses = true;
            using PulseSession session = await OpenAsync(rig, song, given ? racks : null, log);
            string[] takes = await TakesAsync(rig, song);
            Assert.True(takes.Contains("echo") && takes.Contains("tone"), string.Join(", ", takes));
            Assert.InRange(Worst(session, want, 0, P.Bar), 0, 32);
        }

        Assert.True(jam == 0, asked);   // the live form of Jam is not even asked what kind of sound it gives: that starts its plugin
    }

    // Pins: a plugin that neither plays nor renders is said when the song opens, with the reason of the build. A song that opened without it stayed silent and said nothing
    [Theory]
    [InlineData("ample 4")]
    [InlineData("ample 1")]
    public async Task A_plugin_that_gives_no_sound_at_all_is_said_at_the_open_with_the_reason_of_the_build(string head)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        (host.Refuses, host.RendersNothing) = (true, true);
        AmpleException said = await Assert.ThrowsAsync<AmpleException>(() => OpenAsync(rig, Song(head, Tone, "tone"), racks, new ConcurrentQueue<string>()));
        Assert.Contains("tone: ", said.Message, StringComparison.Ordinal);
        Assert.Contains("the plugin is gone", said.Message, StringComparison.Ordinal);
    }

    // Pins: Stop while a song opens ends the plugin that runs already, also when another one is still starting: nobody else knows of it
    [Theory]
    [InlineData("ample 4")]
    [InlineData("ample 1")]
    public async Task A_stop_while_one_of_two_plugins_starts_ends_the_other(string head)
    {
        using CancellationTokenSource stop = new();
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Starting = (type, token) =>
        {
            if (type != "plugin-effect") return Task.CompletedTask;
            waits.SetResult();
            return Task.Delay(Timeout.Infinite, token);
        };
        await OpensNotAndEndsItsPluginsAsync(head, typeof(TaskCanceledException), 1, null, async () =>
        {
            await waits.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(SpinWait.SpinUntil(() => host.Runs.Count == 1, TimeSpan.FromSeconds(30)));
            await stop.CancelAsync();
        }, stop.Token);
    }

    // Pins: a fault nobody thought of in the start of one plugin ends the open, and the plugin that did start with it
    [Theory]
    [InlineData("ample 4")]
    [InlineData("ample 1")]
    public Task A_fault_in_the_start_of_one_plugin_ends_the_other(string head)
    {
        host.Starting = (type, _) => type == "plugin-instrument" ? throw new InvalidCastException("a fault") : Task.CompletedTask;
        return OpensNotAndEndsItsPluginsAsync(head, typeof(InvalidCastException), 1, null, null, CancellationToken.None);
    }

    // Pins: an open that fails when the plugins run already (here in the last step, where the threads are counted) ends them
    [Theory]
    [InlineData("ample 4")]
    [InlineData("ample 1")]
    public Task An_open_that_fails_in_its_last_step_ends_the_plugins(string head)
    {
        return OpensNotAndEndsItsPluginsAsync(head, typeof(InvalidCastException), 2, Told, null, CancellationToken.None);

        static void Told(string line)
        {
            if (line.Contains("is above the maximum", StringComparison.Ordinal)) throw new InvalidCastException("a fault");
        }
    }

    private async Task OpensNotAndEndsItsPluginsAsync(string head, Type fault, int runs, Action<string>? told, Func<Task>? meanwhile, CancellationToken token)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = Song(head, Tone + Echo.Replace("lead", "tone", StringComparison.Ordinal), "echo");
        using (TrackerLiveRacks racks = new())
        {
            Task<PulseSession> opening = PulseSession.OpenAsync(
                rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot,
                PulseOptions.Default with { Mode = PulseMode.Quick, Asked = 100_000 }, null, told, token, racks);
            if (meanwhile is not null) await meanwhile();
            await Assert.ThrowsAsync(fault, () => opening);
        }

        Assert.Equal(runs, host.Runs.Count);
        Assert.True(SpinWait.SpinUntil(() => host.Runs.All(r => r.Closed), TimeSpan.FromSeconds(10)), "a plugin runs on and nobody knows of it");
    }

    // Pins: the end of the song is Build's although nothing is worked out ahead: found in the frames that play, before they are heard
    [Fact]
    public async Task What_rings_on_after_the_last_bar_ends_where_Build_cuts_it()
    {
        string song = Song("ample 4", Piano + Echo + "delay later {\n  time 300 ms\n  feedback 40 %\n  from echo.audio -> audio\n}\n", "later");
        short[][] want = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using TrackerLiveRacks racks = new();
        using PulseSession session = await OpenAsync(rig, song, racks, new ConcurrentQueue<string>());
        session.Input.Seek(7L * P.Bar);
        short[] left = new short[512], right = new short[512];
        long heard = 7L * P.Bar;
        for (int n; session.TailEnd is not { } end || heard < end; heard += n)
        {
            n = 0;
            Assert.True(SpinWait.SpinUntil(() => (n = session.Input.Pull(left, right)) > 0, TimeSpan.FromSeconds(60)), $"no sound after {heard}");
        }

        Assert.Equal(0, session.Input.Pull(left, right));
        Assert.InRange(want[0].Length, (8L * P.Bar) + 1000, 14L * P.Bar);
        Assert.InRange(heard, want[0].Length - 441, want[0].Length + 441);
        Assert.All(host.Runs, r => Assert.Equal(1, r.Begins));
    }

    // the maths of the two plugins; a render plays a run from frame 0
    private sealed class FakeHost : IPluginInstrumentHost
    {
        public ConcurrentBag<FakeRun> Runs { get; } = [];

        public int Rendered { get; set; }

        public int StopsAfter { get; set; } = int.MaxValue;

        public bool Refuses { get; set; }

        public bool RendersNothing { get; set; }

        // what happens in the start of a plugin of this block type, before it runs
        public Func<string, CancellationToken, Task>? Starting { get; set; }

        public ManualResetEventSlim? Ends { get; set; }

        public IReadOnlyCollection<string> Installed => ["maker.tone", "maker.echo"];

        public PluginSchema? Schema(string id, string requirement) => null;

        public IBlockRenderer RendererFor(BlockNode block) => new Renderer(this, block.Type);
    }

    private sealed class Renderer(FakeHost host, string type) : IBlockRenderer, IContinuousRenderer
    {
        public string BlockType => type;

        public string Id => "plugin.fake." + type;

        public string Version => "1";

        public string Determinism => "exact";

        public string ToolprintJson => "{}";

        public string RunKey(RenderRequest request) => type;

        public async Task<IContinuousRun> StartRunAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            if (host.Starting is { } starting) await starting(type, cancellationToken);
            if (host.Refuses) throw new AmpleException("AMP5270", "it does not start");
            FakeRun run = new(type == "plugin-effect", host);
            host.Runs.Add(run);
            return run;
        }

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            if (host.RendersNothing) throw new AmpleException("AMP5270", "the plugin is gone");
            host.Rendered++;
            int length = request.BarCount * request.SamplesPerBar;
            using FakeRun run = new(type == "plugin-effect", null);
            run.Begin(request, length, 0);
            float[]? input = Read("in"), key = Read("key");
            float[] left = new float[length], right = new float[length];
            for (int at = 0; at < length + run.LatencyFrames; at += run.BlockFrames)
            {
                float[] made = run.Play(Piece(input, at), Piece(key, at));
                for (int f = 0; f < run.BlockFrames; f++)
                {
                    int frame = at + f - run.LatencyFrames;
                    if (frame >= 0 && frame < length) (left[frame], right[frame]) = (made[2 * f], made[(2 * f) + 1]);
                }
            }

            if (request.FloatAll) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", FloatTake.Encode(left, right, request.SampleRate))]);
            short[][] steps = [.. new[] { left, right }.Select(c => c.Select(v => (short)Math.Clamp(Math.Round((double)v * 32767), -32768, 32767)).ToArray())];
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(steps[0], steps[1]), request.SampleRate))]);

            float[]? Read(string name)
            {
                if (!request.Inputs.TryGetValue(name, out byte[]? wav) && !request.Inputs.TryGetValue(name == "in" ? "audio" : name, out wav)) return null;
                (float[] l, float[] r, _, _) = FloatTake.Decode(wav);
                float[] both = new float[2 * length];
                for (int i = 0; i < Math.Min(length, l.Length); i++) (both[2 * i], both[(2 * i) + 1]) = (l[i], r.Length > i ? r[i] : l[i]);
                return both;
            }

            float[]? Piece(float[]? from, int at)
            {
                if (from is null) return null;
                float[] piece = new float[2 * run.BlockFrames];
                for (int i = 0; i < piece.Length && (2 * at) + i < from.Length; i++) piece[i] = from[(2 * at) + i];
                return piece;
            }
        }
    }

    private sealed class FakeRun(bool effect, FakeHost? host) : IContinuousRun
    {
        private const int Delay = 7001;
        private readonly float[] line = new float[2 * Delay];
        private readonly Queue<float> late = new();
        private List<(int At, bool On, int Note, int Velocity)> events = [];
        private readonly Dictionary<int, double> level = [];
        private long at;
        private int spot, pieces, busy;

        public int Begins { get; private set; }

        public bool Closed { get; private set; }

        public int BlockFrames => 2048;

        public int LatencyFrames => effect ? 300 : 0;

        public void Begin(RenderRequest request, int length, long frame)
        {
            Assert.Equal(0, frame % BlockFrames);
            Begins++;
            at = frame;
            events = NoteEvents.Of(request, length);
            Array.Clear(line);
            level.Clear();
            late.Clear();
            for (int i = 0; i < 2 * LatencyFrames; i++) late.Enqueue(0);
            foreach ((int when, bool on, int note, _) in events.Where(e => e.At < frame).OrderBy(e => e.At)) Step(on, note);
        }

        public float[] Play(float[]? input, float[]? key)
        {
            Assert.Equal(1, Interlocked.Increment(ref busy));   // one caller at a time
            if (host is not null && ++pieces > host.StopsAfter) throw new AmpleException("AMP5270", "the plugin has gone");
            float[] made = new float[2 * BlockFrames];
            if (!effect) Sing(made);
            else
            {
                for (int i = 0; i < made.Length; i++)
                {
                    float x = input![i] + (0.25f * (key?[i] ?? 0));
                    float y = x + (0.4f * line[spot]);
                    line[spot] = y;
                    spot = (spot + 1) % line.Length;
                    late.Enqueue(y * 0.7f);
                    made[i] = late.Dequeue();
                }
            }

            at += BlockFrames;
            Interlocked.Decrement(ref busy);
            return made;
        }

        public void Dispose()
        {
            host?.Ends?.Wait(TimeSpan.FromSeconds(60));
            Closed = true;
        }

        private void Step(bool on, int note)
        {
            if (on) level[note] = 0.1;
            else level.Remove(note);
        }

        private void Sing(float[] made)
        {
            for (int f = 0; f < BlockFrames; f++)
            {
                long now = at + f;
                foreach ((int _, bool on, int note, int _) in events.Where(e => e.At == now)) Step(on, note);
                double sum = level.Sum(n => n.Value * Math.Sin(now * 2 * Math.PI * 440 * Math.Pow(2, (n.Key - 69) / 12.0) / 44100));
                (made[2 * f], made[(2 * f) + 1]) = ((float)sum, (float)(sum * 0.5));
            }
        }
    }
}

/// <summary>The tests that set the plugin host and the live forms of Jam, which the whole process reads.</summary>
[CollectionDefinition("Plugin host (process-wide)", DisableParallelization = true)]
public sealed class PluginHostAlone;
