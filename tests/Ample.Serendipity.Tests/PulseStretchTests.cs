using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Item 4 of PULSE2: a stretch at another speed, or along a speed curve, runs live in Pulse as an approximation (Fuse keeps its take): it reads at the
/// block's speed, anchored to the song once per bar, never from the future, and keeps the pitch.
/// </summary>
public sealed class PulseStretchTests
{
    private const int Rate = 44100;
    private const int Bar = 88200;   // two seconds

    [Theory]
    [InlineData(50, 0.25, 0.5)]   // slower: an input at a quarter of the bar is heard at half of it (read from the bar's start)
    [InlineData(200, 0.5, 0.75)]   // faster: at half of the bar it is heard at three quarters (the reading ends on the bar's end)
    public void A_click_is_heard_where_the_speed_of_its_bar_puts_it(int speed, double at, double heard)
    {
        IStreamingEffect stretch = Stretch(speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        int[] input = new int[Bar * 2 * 2];
        long click = Bar + (long)(at * Bar);   // in the second bar
        for (int i = 0; i < 40; i++) input[(int)((click + i) * 2)] = input[(int)((click + i) * 2) + 1] = 20000;
        int[] output = Run(stretch, input);
        long peak = PeakFrame(output) - stretch.LatencyFrames;
        Assert.InRange(peak, Bar + (long)(heard * Bar) - 2400, Bar + (long)(heard * Bar) + 2400);
        Assert.False(stretch.Exact);
    }

    [Theory]
    [InlineData("50")]
    [InlineData("200")]
    [InlineData("auto(1:50, 3:200)")]
    public void It_keeps_the_pitch_and_the_level_and_never_reads_ahead(string speed)
    {
        IStreamingEffect stretch = Stretch(speed);
        int frames = Bar * 3;
        int[] input = new int[frames * 2];
        int start = Bar + 1000;   // silence before: nothing may be heard before it (plus the latency)
        for (int f = start; f < frames; f++) input[2 * f] = input[(2 * f) + 1] = (int)(10000 * Math.Sin(2 * Math.PI * 440 * f / Rate));
        int[] output = Run(stretch, input);
        for (int f = 0; f < start + stretch.LatencyFrames; f++) Assert.Equal(0, output[2 * f]);
        int from = (Bar * 2) + 4000, length = Rate / 2;   // a stretch of steady tone
        int crossings = 0;
        double energy = 0;
        for (int f = from + 1; f < from + length; f++)
        {
            if (Math.Sign(output[2 * f]) != Math.Sign(output[2 * (f - 1)]) && output[2 * f] != 0) crossings++;
            energy += (double)output[2 * f] * output[2 * f];
        }

        double hz = crossings / 2.0 / (length / (double)Rate);
        Assert.InRange(hz, 400, 480);   // the pitch stays
        double rms = Math.Sqrt(energy / length);
        Assert.InRange(rms, 10000 / Math.Sqrt(2) * 0.5, 10000 / Math.Sqrt(2) * 1.3);
    }

    [Fact]
    public async Task Pulse_runs_a_stretch_live_as_an_approximation_and_Fuse_plays_its_take()
    {
        const string song = """
            composition "stretched" { ample 1  tempo 120  master-seed 7 }

            midi-clip melody at 1 for 4 {
              notes 1:0:1:60:110 2:0:2:67:100 3:0:1:64:90
            }

            synth lead {
              from melody.notes -> notes
            }

            stretch slow {
              speed 50
              from lead.audio -> audio
            }

            master final {
              from slow.audio -> audio
            }
            """;
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-stretch-" + Guid.NewGuid().ToString("N"));
        StudioSession session = await StudioSession.OpenAsync(System.IO.Path.Combine(folder, "project"), RepoRoot());
        AmpleDocument parsed = session.Parse(song);
        FusePlan pulse = FusePlan.For(parsed, session.Spec, "final", policy: FusePolicy.Default with { Pulse = true })!;
        FusePlan fuse = FusePlan.For(parsed, session.Spec, "final")!;
        Assert.Contains("slow", pulse.Live);
        Assert.Contains("slow", pulse.Approximate ?? []);
        Assert.DoesNotContain("slow", fuse.Live);
        session.Dispose();
        System.IO.Directory.Delete(folder, recursive: true);
    }

    private static IStreamingEffect Stretch(string speed)
    {
        string Values(string name) => name switch { "speed" => speed, "enabled" => "on", _ => string.Empty };
        return StreamingEffects.PulseApproximation("stretch", Values, Rate, 2, new StreamTiming(1, Bar, Rate, Rate))!;
    }

    private static int[] Run(IStreamingEffect effect, int[] input)
    {
        int[] output = (int[])input.Clone();
        int frames = input.Length / 2;
        for (int at = 0; at < frames; at += 512)
        {
            int n = Math.Min(512, frames - at);
            effect.Process(output.AsSpan(at * 2, n * 2), n, at);
        }

        return output;
    }

    private static long PeakFrame(int[] x)
    {
        long best = 0;
        int most = 0;
        for (int f = 0; f < x.Length / 2; f++)
        {
            if (Math.Abs(x[2 * f]) > most)
            {
                most = Math.Abs(x[2 * f]);
                best = f;
            }
        }

        return best;
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "spec"))) dir = System.IO.Path.GetDirectoryName(dir);
        return dir ?? throw new System.IO.DirectoryNotFoundException("spec");
    }
}
