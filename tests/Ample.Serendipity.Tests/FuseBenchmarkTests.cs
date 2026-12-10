using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// W46: the Fuse load from a few blocks to a big song. Each generated song's voice tree is built with <see cref="FuseChainHost.SubVoiceAsync"/> and pulled for ten
/// seconds in buffers of 480; the load is the wall time of <c>Pull</c> divided by the audio time. The bounds are loose so a slow CI machine does not fail; the
/// numbers are printed and recorded in plan/pulse/testing.md.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class FuseBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-bench-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_small_song_of_four_blocks_loads_the_audio_thread_lightly()
    {
        double load = await Measure("small", Small(), "level");
        Assert.True(load < 0.5, $"small song: load {load:P1}");
    }

    [Fact]
    public async Task A_medium_song_with_a_mixer_and_a_sidechain_stays_under_real_time()
    {
        double load = await Measure("medium", Medium(), "master_mix");
        Assert.True(load < 0.75, $"medium song: load {load:P1}");
    }

    [Fact]
    public async Task A_large_song_of_sixty_blocks_stays_under_real_time()
    {
        double load = await Measure("large", Large(out _), "final");
        Assert.True(load < 1.0, $"large song: load {load:P1}");
    }

    private async Task<double> Measure(string label, string song, string target)
    {
        string songPath = session!.FirstSong;
        AmpleDocument parsed = session.Parse(song);
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        Assert.NotNull(plan);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, 48000, 2, opened))!;
        // W10 came after this benchmark: the heavy branches now run on the workers, and a pull that finds their ring empty gives silence by design (the audio
        // thread never waits). This loop pulls faster than real time, so without the wait it timed empty rings (the CLAUDE.md lesson on pulling a live tree);
        // with it a Pull also waits for the workers, so the load is the time to make the sound, not the audio thread's share (FuseRealSongBenchmarkTests paces).
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[480 * 2];
            long ticks = 0;
            long frames = 0;
            int loudest = 0;
            while (frames < 48000 * 10)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 10000), "the takes of the tree did not read ahead");   // the feeder fills them; the wait is not counted
                long start = Stopwatch.GetTimestamp();
                int n = voice.Pull(got, 480);
                ticks += Stopwatch.GetTimestamp() - start;
                Assert.True(n > 0, $"{label}: the voice ended after {frames} frames");
                for (int i = 0; i < n * 2; i++) loudest = Math.Max(loudest, Math.Abs(got[i]));
                frames += n;
            }

            Assert.True(loudest > 100, $"{label}: the tree was silent while it was timed (empty rings are cheap)");
            double load = (ticks / (double)Stopwatch.Frequency) / (frames / 48000.0);
            output.WriteLine($"FUSE-BENCH {label}: {parsed.Blocks.Count} blocks, load {load:P2} of real time");
            return load;
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private const string Header = "composition \"bench\" { ample 1  tempo 120  master-seed 7 }\n\n";

    private const string Clip = "midi-clip theme at 1 for 6 {\n  notes 1:0:1:48:110 1:1:1:55:100 1:2:1:60:100 1:3:1:64:90 2:0:2:41:120 2:2:1:67:100 "
        + "3:0:1:60:100 3:1:1:62:100 3:2:2:65:100 4:0:4:36:110 5:0:2:72:110 5:2:2:67:100\n}\n\n";

    private const string Beat = "pattern \"kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx\"\n  bars 6";

    // 1 clip + a synth + eq + compressor + volume = four blocks that matter, plus the master
    private static string Small() => Header + Clip
        + "synth lead {\n  from theme.notes -> notes\n}\n\n"
        + "eq tone {\n  low 4\n  from lead.audio -> audio\n}\n\n"
        + "volume level {\n  gain -2\n  from tone.audio -> audio\n}\n\n";

    private static string Medium()
    {
        StringBuilder s = new(Header + Clip);
        s.Append("drums kit {\n  " + Beat + "\n}\n\n");
        s.Append("synth lead {\n  from theme.notes -> notes\n}\n\neq leadeq {\n  low 4\n  from lead.audio -> audio\n}\n\n");
        s.Append("compressor leadduck {\n  threshold -30\n  ratio 8\n  from leadeq.audio -> audio\n  from kit.audio -> key\n}\n\n");
        s.Append("bass sub {\n  from theme.notes -> notes\n}\n\nfilter subfilter {\n  cutoff 600\n  from sub.audio -> audio\n}\n\n");
        s.Append("compressor subsquash {\n  threshold -20\n  ratio 4\n  from subfilter.audio -> audio\n}\n\n");
        s.Append("piano keys {\n  from theme.notes -> notes\n}\n\nchorus keyschorus {\n  from keys.audio -> audio\n}\n\nreverb keysroom {\n  mix 30\n  from keyschorus.audio -> audio\n}\n\n");
        s.Append("eq kiteq {\n  high 3\n  from kit.audio -> audio\n}\n\ncompressor kitsquash {\n  threshold -18\n  ratio 3\n  from kiteq.audio -> audio\n}\n\n");
        s.Append("mixer master_mix {\n  from leadduck.audio -> audio1\n  from subsquash.audio -> audio2\n  from keysroom.audio -> audio3\n  from kitsquash.audio -> audio4\n}\n\n");
        s.Append("limiter wall {\n  ceiling -3\n  from master_mix.audio -> audio\n}\n\n");
        return s.ToString();
    }

    private static string Large(out int count)
    {
        StringBuilder s = new(Header + Clip);
        int blocks = 1;
        string[] sources = ["synth", "bass", "drums"];
        string[] fx = ["eq", "compressor", "chorus", "delay", "filter", "reverb"];
        List<string> ends = [];
        for (int i = 0; i < 12; i++)
        {
            string kind = sources[i % 3];
            s.Append(kind == "drums" ? $"drums src{i} {{\n  {Beat}\n}}\n\n" : $"{kind} src{i} {{\n  from theme.notes -> notes\n}}\n\n");
            string last = "src" + i;
            blocks++;
            for (int k = 0; k < 3; k++)
            {
                string type = fx[(i + k) % fx.Length];
                string body = type == "filter" ? "  cutoff 2000\n" : type == "compressor" ? "  threshold -20\n  ratio 4\n" : type == "delay" ? "  time 120\n  mix 30\n" : string.Empty;
                s.Append(CultureInfo.InvariantCulture, $"{type} fx{i}_{k} {{\n{body}  from {last}.audio -> audio\n}}\n\n");
                last = $"fx{i}_{k}";
                blocks++;
            }

            ends.Add(last);
        }

        for (int g = 0; g < 3; g++)
        {
            s.Append(CultureInfo.InvariantCulture, $"mixer sub{g} {{\n");
            for (int l = 0; l < 4; l++) s.Append(CultureInfo.InvariantCulture, $"  from {ends[(g * 4) + l]}.audio -> audio{l + 1}\n");
            s.Append("}\n\n");
            blocks++;
        }

        s.Append("send split {\n  levels \"-6 0\"\n  from sub0.audio -> audio1\n  from sub1.audio -> audio2\n}\n\nreverb wet {\n  mix 100\n  from split.send -> audio\n}\n\n");
        s.Append("mixer final {\n  from split.through -> audio1\n  from wet.audio -> audio2\n  from sub2.audio -> audio3\n}\n\n");
        blocks += 4;
        count = blocks;
        return s.ToString();
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
