using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A control that steers a mixer, a bus, a send or an effect is heard live as Build renders it, in both forms a song writes it: in the value
/// (<c>fader 20 + 70 * sweep.level</c>) and connected (<c>from sweep.level -> fader</c>); from the start, after a jump and in the next lap.
/// </summary>
public sealed class SteeredLiveTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-steered-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        // the module and its samples
        string from = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "tracker-block", "fixtures"), trackers = Path.Combine(session.ProjectRoot, "trackers");
        Directory.CreateDirectory(Path.Combine(trackers, "samples"));
        File.Copy(Path.Combine(from, "two.ampletracker"), Path.Combine(trackers, "two.ampletracker"));
        foreach (string wav in Directory.GetFiles(Path.Combine(from, "samples"))) File.Copy(wav, Path.Combine(trackers, "samples", Path.GetFileName(wav)));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        TestFolders.DeleteWhenFree(folder);
        return Task.CompletedTask;
    }

    private const string Inputs = "  from low.audio -> audio1\n  from high.audio -> audio2\n";
    private const string Low = "  from low.audio -> audio\n";

    [Theory]
    [InlineData("4", "mixer x {\n  fader 20 + 70 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  from sweep.level -> fader\n" + Inputs + "}\n")]
    [InlineData("1", "mixer x {\n  from sweep.level -> fader\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  gain2 -20 + 18 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  from sweep.level -> gain2\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  gain2 -3 dB\n  from sweep.level -> gain2\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  pan1 -30 + 60 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  from sweep.level -> pan1\n" + Inputs + "}\n")]
    [InlineData("1", "mixer x {\n  from sweep.level -> pan1\n  gain2 -20 + 18 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("4", "mixer x {\n  inputs 17\n  gain17 -20 + 18 * sweep.level\n  from low.audio -> audio1\n  from high.audio -> audio17\n}\n")]
    [InlineData("3", "mixer x {\n  inputs 17\n  from sweep.level -> gain17\n  from low.audio -> audio1\n  from high.audio -> audio17\n}\n")]
    [InlineData("4", "bus x {\n  fader-curve nectar\n  gain auto(1:0, 3:-9)\n  from sweep.level -> fader\n" + Inputs + "}\n")]
    [InlineData("1", "bus x {\n  fader 20 + 70 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("4", "send x {\n  level1 -30 + 30 * sweep.level\n" + Inputs + "}\n", "send")]
    [InlineData("4", "send x {\n  from sweep.level -> level2\n" + Inputs + "}\n", "send")]
    [InlineData("1", "send x {\n  from sweep.level -> level2\n" + Inputs + "}\n", "send")]
    [InlineData("4", "filter x {\n  type lowpass\n  slope 24\n  from hz.level -> cutoff\n" + Low + "}\n")]
    [InlineData("1", "filter x {\n  type lowpass\n  slope 24\n  from hz.level -> cutoff\n" + Low + "}\n")]
    [InlineData("4", "volume x {\n  from sweep.level -> fader\n" + Low + "}\n")]
    [InlineData("4", "pan x {\n  from sweep.level -> pan\n" + Low + "}\n")]
    [InlineData("4", "pan side {\n  pan 20\n" + Low + "}\nwidth x {\n  from sweep.level -> width\n  from side.audio -> audio\n}\n")]
    [InlineData("4", "delay x {\n  from sweep.level -> mix\n" + Low + "}\n")]
    [InlineData("4", "delay-llama x {\n  vowel 10 + 80 * sweep.level\n  from a.notes -> notes\n}\n")]
    [InlineData("4", "delay-llama x {\n  from sweep.level -> mouth\n  from sweep.level -> voice\n  from a.notes -> notes\n}\n")]
    [InlineData("1", "delay-llama x {\n  from sweep.level -> vowel\n  from a.notes -> notes\n}\n")]
    [InlineData("4", "tracker x {\n  file trackers/two.ampletracker\n  gain -20 + 18 * sweep.level\n}\n")]
    [InlineData("4", "tracker x {\n  file trackers/two.ampletracker\n  from sweep.level -> gain\n}\n")]
    [InlineData("4", "tracker x {\n  file trackers/two.ampletracker\n  pitch 3 * sweep.level\n}\n")]
    public async Task A_control_is_heard_live_as_the_build_renders_it(string version, string block, string? output = null)
    {
        string song = Song(version, block, output);
        string target = output is null ? "x" : "tap";
        AmpleDocument parsed = session!.Parse(song);
        Assert.True(parsed.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(" ", parsed.Diagnostics));
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] expected, bool isFloat) = await TakeOf(song, target);
        // the control is heard in the take: without it the take is another one
        (int[][] still, _) = await TakeOf(song.Replace("lfo(2, 0, 1000)", "auto(1:500)", StringComparison.Ordinal).Replace("auto(1:300, 3:4000)", "auto(1:900)", StringComparison.Ordinal), target);
        Assert.Contains(Enumerable.Range(0, expected[0].Length), i => expected[0][i] != still[0][i] || expected[^1][i] != still[^1][i]);

        List<Stream> opened = [];
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice? live = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened, toTake);
        Assert.NotNull(live);
        Assert.True(toTake.Count == 0 && !live.Tree().Any(v => v.Input is TakeInput), "a take plays: " + plan.Why + string.Join(' ', toTake.Values));
        Assert.Equal(isFloat, live.GiveFloat());
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int bar = 2 * rate, frames = expected[0].Length;
            Same(live, expected, 0, frames, "from the start");
            // what rings in a filter or a delay goes on into the next lap, which the take does not have
            bool rings = block.StartsWith("filter ", StringComparison.Ordinal) || block.StartsWith("delay ", StringComparison.Ordinal);
            if (!rings)
            {
                Same(live, expected, 0, bar, "in the next lap");
                live.SeekTo(bar);
                Same(live, expected, bar, bar / 2, "after a jump to bar 2");
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            live.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    /// <summary>A block that needs what a host does not give plays its take there: a plan that learns to play more live switches nothing on by itself.</summary>
    /// <param name="need">What the block needs.</param>
    /// <param name="block">The block.</param>
    /// <param name="output">Its output, when that is not audio.</param>
    [Theory]
    [InlineData(HostGives.Controls, "mixer x {\n  from sweep.level -> gain2\n" + Inputs + "}\n")]
    [InlineData(HostGives.Controls, "filter x {\n  type lowpass\n  cutoff 300 + 2 * sweep.level\n" + Low + "}\n")]
    [InlineData(HostGives.Controls, "delay-llama x {\n  from sweep.level -> vowel\n  from a.notes -> notes\n}\n")]
    [InlineData(HostGives.HeldNotes, "ringmod x {\n  follow notes\n  from a.notes -> notes\n" + Low + "}\n")]
    [InlineData(HostGives.Joins, "join x {\n  from low.audio -> audio1\n  from high.audio -> audio2\n}\n")]
    [InlineData(HostGives.PlacedSends, "synth late at 2 for 1 {\n  from a.notes -> notes\n}\nsend x {\n  from low.audio -> audio1\n  from late.audio -> audio2\n}\n", "through")]
    public void A_host_that_does_not_give_it_plays_the_take(HostGives need, string block, string? output = null)
    {
        AmpleDocument parsed = session!.Parse(Song("4", block, output));
        Assert.True(parsed.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(" ", parsed.Diagnostics));
        bool Live(HostGives gives) => FusePlan.For(parsed, session.Spec, "x", policy: new FusePolicy(Pulse: true) { Gives = gives })! is var plan
            && (plan.Live.Contains("x") || plan.Inputs is { Count: > 0 } || plan.NotesFrom is not null || plan.PlaysOwn);
        Assert.True(Live(HostGives.All));
        Assert.False(Live(HostGives.All & ~need));
    }

    /// <summary>
    /// The older way lays a late sound on bar 1 of the send. In a song with later tempos or meters its own bars are not as long there, so the send plays from its take, and the plan says so.
    /// </summary>
    /// <param name="later">The later tempo or meter of the song.</param>
    [Theory]
    [InlineData("  tempo 90 at 2")]
    [InlineData("  meter 3/4 at 2")]
    [InlineData("")]
    public void The_older_way_of_a_send_plays_live_only_in_a_song_with_one_tempo(string later)
    {
        string song = Song("4", "synth late at 2 for 1 {\n  from a.notes -> notes\n}\nsend x {\n  input-place ample-legacy-v0.3.2\n  from low.audio -> audio1\n"
            + "  from late.audio -> audio2\n}\n", "through").Replace("tempo 120", "tempo 120" + later, StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        Assert.True(parsed.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(" ", parsed.Diagnostics));

        FusePlan plan = FusePlan.For(parsed, session.Spec, "x", policy: new FusePolicy(Pulse: true))!;

        Assert.Equal(later.Length == 0, plan.Inputs is { Count: 2 });
        if (later.Length > 0) Assert.Contains("later tempos or meters: it plays from its take", plan.Why, StringComparison.Ordinal);
    }

    private static string Song(string version, string block, string? output) =>
        "composition \"steered\" { ample " + version + "  tempo 120  master-seed 7 }\n"
        + "midi-clip a at 1 for 2 {\n  notes 1:0:3.5:40:110 2:0:3.5:43:110\n}\nmidi-clip b at 1 for 2 {\n  notes 1:0:3.5:64:100 2:0:3.5:67:100\n}\n"
        + "synth low {\n  wave saw\n  from a.notes -> notes\n}\nsynth high {\n  wave saw\n  from b.notes -> notes\n}\n"
        + "curve sweep {\n  value lfo(2, 0, 1000)\n}\ncurve hz {\n  unit Hz\n  value auto(1:300, 3:4000)\n}\n"
        + block + (output is null ? string.Empty : "volume tap {\n  from x." + output + " -> audio\n}\n")
        + "master final {\n  from " + (output is null ? "x" : "tap") + ".audio -> audio\n}\n";

    /// <summary>A value is the same however it is written: 250, 250 ms and 0.25 s are one time, live as in the build.</summary>
    /// <param name="block">The effect, with {0} for the value.</param>
    /// <param name="plain">The value as a bare number of the declared unit.</param>
    /// <param name="written">The same value in other words.</param>
    [Theory]
    [InlineData("delay x {{\n  time {0}\n  feedback 40 %\n", "250", "250 ms|0.25s|0.25 s")]
    [InlineData("delay x {{\n  time {0}\n", "auto(1:200, 3:400)", "auto(1:0.2 s, 3:0.4 s)")]
    [InlineData("filter x {{\n  type lowpass\n  cutoff {0}\n", "1500", "1500 Hz|1.5 kHz|1.5kHz")]
    [InlineData("chorus x {{\n  depth {0}\n", "5", "5 ms|0.005 s")]
    [InlineData("compressor x {{\n  threshold -30 dB\n  release {0}\n", "300", "300 ms|0.3 s")]
    [InlineData("ringmod x {{\n  frequency {0}\n", "1200", "1200 Hz|1.2 kHz")]
    [InlineData("deesser x {{\n  frequency {0}\n", "3000", "3000 Hz|3 kHz")]
    public async Task A_value_with_its_unit_is_live_what_it_is_in_the_build(string block, string plain, string written)
    {
        string SongOf(string value) => Song("4", string.Format(System.Globalization.CultureInfo.InvariantCulture, block, value) + Low + "}\n", null);
        (int[][] bare, _) = await TakeOf(SongOf(plain), "x");
        foreach (string value in written.Split('|').Prepend(plain))
        {
            string song = SongOf(value);
            AmpleDocument parsed = session!.Parse(song);
            Assert.True(parsed.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(" ", parsed.Diagnostics));
            int rate = FuseChainHost.ChainRate(parsed);
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "x", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
            Assert.True(plan.Live.Contains("x"), value + ": " + plan.Why);
            (int[][] expected, _) = await TakeOf(song, "x");
            Assert.Equal(bare[0], expected[0]);
            List<Stream> opened = [];
            FuseChainVoice live = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
            live.GiveFloat();
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                Same(live, expected, 0, 4 * rate, value + " from the start");
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
                live.RetireAll();
                foreach (Stream s in opened) s.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("mixer x {\n  gains \"0 -9\"\n  from sweep.level -> fader\n" + Inputs + "}\n", "0 -9", "-6 -2")]
    [InlineData("volume x {\n  fader 20 + 70 * sweep.level\n  gain -3 dB\n" + Low + "}\n", "-3 dB", "-8 dB")]
    [InlineData("delay-llama x {\n  from sweep.level -> vowel\n  gain -3\n  from a.notes -> notes\n}\n", "gain -3", "gain -8")]
    public async Task Another_value_is_turned_while_the_control_goes_on(string block, string was, string now)
    {
        string song = Song("4", block, null), turned = song.Replace(was, now, StringComparison.Ordinal);
        (AmpleDocument parsed, AmpleDocument after) = (session!.Parse(song), session.Parse(turned));
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "x", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] before, _) = await TakeOf(song, "x");
        (int[][] expected, _) = await TakeOf(turned, "x");
        List<Stream> opened = [];
        FuseChainVoice live = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        live.GiveFloat();
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int bar = 2 * rate;
            Same(live, before, 0, 441 * 10, "before the turn");
            BlockNode node = after.Blocks.Single(b => b.Name == "x");
            Func<string, string> values = FuseParameters.Of(node, session.Spec, songVersion: AmpleVersions.Of(after));
            bool taken = node.Type == "delay-llama"
                ? live.RetuneInstrument("x", (place, playing) => FuseChainHost.Retuned(
                    session.Spec, session.ProjectRoot, after, node, place, playing, session.Measures))
                : live.Turn(node, values, "auto");
            Assert.True(taken);
            int[] pulled = new int[441 * 2];
            for (int at = 441 * 10; at < bar; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(live.Ready, 5000), "the sound was not ready");
                live.Pull(pulled, 441);
            }

            if (node.Type == "delay-llama") live.SeekTo(bar);   // its notes ring on over a turn
            Same(live, expected, bar, bar, "after the turn");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            live.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData("mixer x {\n  fader 20 + 70 * sweep.level\n" + Inputs + "}\n")]
    [InlineData("volume x {\n  fader 20 + 70 * sweep.level\n" + Low + "}\n")]
    [InlineData("tracker x {\n  file trackers/two.ampletracker\n  gain 20 + 70 * sweep.level\n}\n")]
    public void Another_expression_makes_the_tree_again(string block)
    {
        string song = Song("4", block, null);
        string Print(string text)
        {
            AmpleDocument parsed = session!.Parse(text);
            return FuseChainHost.UpstreamOf(parsed, FusePlan.For(parsed, session.Spec, "final")!, new HashSet<string> { "low", "high", "x" });
        }

        Assert.NotEqual(Print(song), Print(song.Replace("20 + 70", "10 + 50", StringComparison.Ordinal)));
        Assert.NotEqual(Print(song), Print(song.Replace("lfo(2,", "lfo(4,", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_song_whose_tempo_changes_plays_the_take_of_what_a_control_steers()
    {
        string song = Song("4", "volume x {\n  from sweep.level -> fader\n" + Low + "}\n", null).Replace("  tempo 120  ", "  tempo 120  tempo 90 at 2  ", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        Assert.NotNull(FusePlan.TimingOf(parsed, 44100).Song);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "x")!;
        Assert.DoesNotContain("x", plan.Live);
        Assert.Contains("reads a control", plan.Why, StringComparison.Ordinal);
    }

    private static void Same(FuseChainVoice live, int[][] expected, int from, int frames, string where)
    {
        string differs = Differs(live, expected, from, frames, where);
        Assert.True(differs.Length == 0, differs);
    }

    private static string Differs(FuseChainVoice live, int[][] expected, int from, int frames, string where)
    {
        int[] got = new int[441 * 2];
        for (int at = 0; at < frames; at += 441)
        {
            Assert.True(SpinWait.SpinUntil(live.Ready, 5000), "the sound was not ready");
            int n = Math.Min(441, frames - at);
            Assert.Equal(n, live.Pull(got.AsSpan(0, n * 2), n));
            for (int i = 0; i < n; i++)
            {
                int f = from + at + i;
                if (got[2 * i] != expected[0][f] || got[(2 * i) + 1] != expected[^1][f])
                    return $"{where}: frame {f} of {expected[0].Length}, lap {live.LoopFrames}, live {got[2 * i]} {got[(2 * i) + 1]}, build {expected[0][f]} {expected[^1][f]}";
            }
        }

        return string.Empty;
    }

    private async Task<(int[][] Channels, bool Float)> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        int width = isFloat ? 4 : 2;
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (width * channels);
        int Read(int f, int c) => isFloat ? BitConverter.ToInt32(bytes, ((f * channels) + c) * width) : BitConverter.ToInt16(bytes, ((f * channels) + c) * width);
        return ([.. Enumerable.Range(0, channels).Select(c => Enumerable.Range(0, frames).Select(f => Read(f, c)).ToArray())], isFloat);
    }
}
