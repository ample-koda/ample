using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// P0 of plan/pulse-live/PLAN.md: how long a knob takes from the control path to the first changed output sample. A live chain (a synth that holds its notes, then
/// one block fx test) is pulled paced at real time in buffers of 10 ms. At buffer <c>Turn</c> the knob is turned the way
/// <c>FuseChainHost.PreviewValues</c> does it (FuseParameters.Of on the block of the parsed song, then FuseChainVoice.Turn); the output is compared sample by sample with a
/// run in which nothing was turned. Reported: the time of the Turn call (the UI thread's share) and the audio time from the call to the first sample that differs
/// (ring, retune at the next buffer, the block's own response). Not in it: the device buffer, the first parse of the song text (Heard), the mouse and the window.
/// Opt-in with AMPLE_KNOB_LATENCY=1; AMPLE_KNOB_LATENCY_OUT is the file the table is appended to; AMPLE_KNOB_WORKERS=0 runs without the worker pool.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class KnobLatencyTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Trials = 5, TurnAt = 120, Buffers = 260;

    private const string Header = "composition \"knob\" { ample 1  tempo 120  master-seed 7 }\n\n";

    // one chord of four notes held for the six bars of the clip (12 s at 120 bpm): the sound is steady while the knob turns
    private static readonly string Clip = "midi-clip theme at 1 for 6 {" + NL + "  notes "
        + string.Join(" ", Enumerable.Range(1, 6).SelectMany(b => new[] { 48, 55, 60, 67 }.Select(p => $"{b}:0:4:{p}:100")))
        + NL + "}" + NL + NL;

    private const string NL = "\n";

    // block type, its text in the song, the parameter that is turned and the value it is turned to
    public static TheoryData<string, string, string, string, bool> Cases => new()
    {
        { "volume", "gain -2", "gain", "-20", false },
        { "eq", "low 4", "low", "-14", false },
        { "filter", "cutoff 3000", "cutoff", "300", false },
        { "delay", "time 120\n  mix 30", "mix", "90", false },
        { "reverb", "mix 20", "mix", "90", false },
        { "compressor", "threshold -10\n  ratio 4", "threshold", "-50", false },
        { "volume", "gain -2", "gain", "-20", true },
        { "filter", "cutoff 3000", "cutoff", "300", true },
        { "delay", "time 120\n  mix 30", "mix", "90", true },
        { "reverb", "mix 20", "mix", "90", true },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task First_changed_sample_after_a_knob_turn(string type, string body, string parameter, string value, bool branch)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_KNOB_LATENCY") != "1") return;
        bool workersWas = FuseWorkers.Enabled;
        FuseWorkers.Enabled = Environment.GetEnvironmentVariable("AMPLE_KNOB_WORKERS") != "0";
        string folder = Path.Combine(Path.GetTempPath(), "ample-knob-" + Guid.NewGuid().ToString("N"));
        try
        {
            string song = Header + Clip + "synth lead {\n  from theme.notes -> notes\n}\n\n"
                + $"{type} fx {{\n  {body}\n  from lead.audio -> audio\n}}\n"
                + (branch ? "\nmixer mix {\n  from fx.audio -> audio1\n}\n" : string.Empty);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Root());
            AmpleDocument parsed = session.Parse(song);
            FusePlan plan = FusePlan.For(parsed, session.Spec, branch ? "mix" : "fx")!;
            int rate = FuseChainHost.ChainRate(parsed), buffer = rate / 100;
            BlockNode node = parsed.Blocks.First(b => b.Name == "fx");
            IReadOnlyList<(string Name, string Value)> turned = [(parameter, value)];

            int[][] control = await Play(session, song, parsed, plan, rate, buffer, null);
            List<double> callMicro = [], changedMs = [];
            for (int t = 0; t < Trials; t++)
            {
                double call = 0;
                int[][] run = await Play(session, song, parsed, plan, rate, buffer, voice =>
                {
                    long start = Stopwatch.GetTimestamp();
                    Assert.True(voice.Turn(node, FuseParameters.Of(node, session.Spec, turned), Ample.Audio.Engine.ChannelMode.Of(node, parsed)), "the block did not take the knob live");
                    call = (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency;
                });
                callMicro.Add(call);
                long first = FirstDifference(control, run, buffer);
                changedMs.Add(first < 0 ? double.NaN : (first - (TurnAt * (long)buffer)) * 1000.0 / rate);
            }

            string line = string.Join(
                '\t', branch ? type + " in a mixer branch" : type, $"{parameter} -> {value}", rate.ToString(CultureInfo.InvariantCulture),
                FuseWorkers.Enabled ? "workers" : "one thread",
                Summary(callMicro, "0"), Summary(changedMs, "0.0"));
            output.WriteLine(line);
            if (Environment.GetEnvironmentVariable("AMPLE_KNOB_LATENCY_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
            Assert.DoesNotContain(changedMs, double.IsNaN);
        }
        finally
        {
            FuseWorkers.Enabled = workersWas;
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // a worker may still hold a file for a moment; the folder is in the temp folder
            }
        }
    }

    // median, then (min..max)
    private static string Summary(List<double> values, string format)
    {
        double[] sorted = [.. values.Where(v => !double.IsNaN(v)).Order()];
        if (sorted.Length == 0) return "never";
        string F(double v) => v.ToString(format, CultureInfo.InvariantCulture);
        return $"{F(sorted[sorted.Length / 2])} ({F(sorted[0])}..{F(sorted[^1])})";
    }

    // the first output frame that differs, or -1
    private static long FirstDifference(int[][] a, int[][] b, int buffer)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            for (int j = 0; j < buffer * 2; j++)
            {
                if (a[i][j] != b[i][j]) return ((long)i * buffer) + (j / 2);
            }
        }

        return -1;
    }

    private static async Task<int[][]> Play(StudioSession session, string song, AmpleDocument parsed, FusePlan plan, int rate, int buffer, Action<FuseChainVoice>? turn)
    {
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, rate, 2, opened))!;
        try
        {
            Assert.True(voice.Prime(0, 20000), "the rings did not fill");
            int[][] all = new int[Buffers][];
            long clock0 = Stopwatch.GetTimestamp();
            double tick = Stopwatch.Frequency * (double)buffer / rate;
            for (int b = 0; b < Buffers; b++)
            {
                long due = clock0 + (long)(b * tick);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                if (b == TurnAt) turn?.Invoke(voice);
                all[b] = new int[buffer * 2];
                Assert.True(voice.Pull(all[b], buffer) > 0);
            }

            return all;
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
