using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The tree at the song's rate (W62, Z88): at a device rate other than the song's, the chain still runs at the song's rate (takes, twins, instruments), so it
/// is Build bit for bit up to the one resampler before the output; after it the sound is measured against the build resampled offline, the board says LIVE,
/// and the resampler's look-ahead counts with the tree.
/// </summary>
public sealed class FuseSongRateTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int Device = 48000;

    private const string Song = """
        composition "song rate" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        midi-clip low at 1 for 4 {
          notes 1:0:2:36:110 2:0:2:43:100 3:0:2:41:120 4:0:2:38:100
        }

        synth lead {
          from melody.notes -> notes
        }

        synth bass {
          wave saw
          from low.notes -> notes
        }

        eq tone {
          low 6
          high -9
          from lead.audio -> audio
        }

        delay echo {
          time 130
          feedback 55
          mix 60
          from tone.audio -> audio
        }

        mixer blend {
          inputs 2
          gains "0 -3"
          from echo.audio -> audio1
          from bass.audio -> audio2
        }

        volume out {
          gain -2
          from blend.audio -> audio
        }

        limiter wall {
          ceiling -6
          lookahead 4
          from out.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-song-rate-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("echo")]   // an instrument (the synth from its notes) through an eq and a delay
    [InlineData("out")]   // a live mix of that chain and a second instrument, with a block after it
    public async Task At_another_device_rate_the_tree_is_the_build_up_to_the_resampler(string target)
    {
        AmpleDocument parsed = session!.Parse(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        Assert.Equal(44100, rate);
        FuseChainHost.Played how = new(rate, 0, null, FuseChainHost.OutFrames(rate, Device));
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, how, new FuseSettings())!.Plan;
        Assert.True(plan.AllLive().Any(), "something runs live");
        Assert.Empty(plan.AllApproximate());

        // Z88: at another device rate every block of the tree is LIVE, the sources and instruments too
        Dictionary<string, FuseKind> states = FuseChainHost.StatesOf(plan, new HashSet<string>(plan.AllApproximate()), new Dictionary<string, string>());
        Assert.All(states, s => Assert.True(s.Value == FuseKind.Realtime, $"{s.Key} is {s.Value}"));
        Assert.Equal(FuseKind.Realtime, states["lead"]);

        (short[][] expected, int takeRate) = await TakeOf(target);
        Assert.Equal(rate, takeRate);
        int frames = expected[0].Length;
        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened))!;
        FuseChainVoice heard = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened))!;
        bool waiting = FuseWorkers.BeginWait();   // W10: the heavy branches are on workers; this test is no audio thread, so it waits for their rings
        try
        {
            // up to the resampler: Build bit for bit, at the song's rate
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, pulled.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, $"{target} differs from the build first at frame {diff}");

            // after it: the device's rate, measured against the build resampled offline
            heard.SetOutputRate(Device);
            Assert.Equal(Device, heard.OutputRate);
            Assert.Equal(SongRateResampler.HalfTaps, heard.OutputLatencyFrames);
            Assert.Equal(heard.LatencyFrames + SongRateResampler.HalfTaps, heard.TreeLatencyFrames);
            int outFrames = (int)((long)(frames - SongRateResampler.HalfTaps - 1) * Device / rate);
            float[] device = new float[outFrames * 2];
            for (int at = 0; at < outFrames; at += 480)
            {
                Assert.True(SpinWait.SpinUntil(heard.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(480, outFrames - at);
                Assert.True(heard.Render(device.AsSpan(at * 2, n * 2), n));
            }

            (double same, double ideal) = (
                Residual(device, expected, rate, SongRateResampler.HalfTaps, SongRateResampler.KaiserBeta, SongRateResampler.Passband),
                Residual(device, expected, rate, 256, 12, 0.995));
            output.WriteLine($"{target}: song {rate} Hz, device {Device} Hz: after the resampler {same:0.0} dB against its own kernel in doubles offline,"
                + $" {ideal:0.0} dB against a full-band conversion");
            Assert.True(same < -80, $"{same:0.0} dB");
            Assert.True(ideal < -40, $"{ideal:0.0} dB");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            heard.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public void The_resamplers_look_ahead_counts_in_the_budget()
    {
        // a limiter with 4 ms of look-ahead (176 frames at 44.1 kHz) under a limit of 5 ms (220 frames): it fits at the song's rate, and not with the
        // resampler's 64 frames on top, so it steps down
        AmpleDocument parsed = session!.Parse(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        FuseSettings settings = new() { MaxLatencyMs = 5 };
        FuseFit same = FuseChainHost.PlayedPlan(parsed, session.Spec, "wall", new FuseChainHost.Played(rate, 0), settings)!;
        FuseFit other = FuseChainHost.PlayedPlan(parsed, session.Spec, "wall", new FuseChainHost.Played(rate, 0, null, FuseChainHost.OutFrames(rate, Device)), settings)!;
        Assert.Equal(0, FuseChainHost.OutFrames(rate, rate));
        Assert.Contains("wall", same.Plan.Live);
        Assert.Empty(same.Reasons);
        Assert.NotEmpty(other.Reasons);
        output.WriteLine(string.Join(" | ", other.Reasons));
    }

    [Fact]
    public void The_resampler_lines_up_its_output_with_the_input_and_counts_its_look_ahead()
    {
        // a 1 kHz sine at 44.1 kHz becomes a 1 kHz sine at 48 kHz with the same phase: output frame j sits at input frame j * 44100 / 48000
        SongRateResampler r = new(44100, Device, 1, 480);
        Assert.Equal(SongRateResampler.HalfTaps, r.LatencyFrames);
        Assert.Equal(SongRateResampler.HalfTaps + 1, r.Wanted(1));   // the first frame needs the kernel's reach after it
        int[] input = [.. Enumerable.Range(0, 44100).Select(i => (int)Math.Round(16000 * Math.Sin(2 * Math.PI * 1000 * i / 44100.0)))];
        float[] heard = new float[Device];
        int done = 0, fed = 0;
        while (done < 40000)
        {
            int want = r.Wanted(Math.Min(480, 40000 - done));
            r.Append(input.AsSpan(fed, want), want);
            fed += want;
            done += r.Render(heard.AsSpan(done), Math.Min(480, 40000 - done));
        }

        double worst = 0;
        for (int j = 100; j < 40000; j++) worst = Math.Max(worst, Math.Abs(heard[j] - (16000 / 32768.0 * Math.Sin(2 * Math.PI * 1000 * j / (double)Device))));
        output.WriteLine($"1 kHz sine: largest error {20 * Math.Log10(worst / (16000 / 32768.0)):0.0} dB of the sine");
        Assert.True(worst < 1e-4, $"largest error {worst}");
    }

    // the residual of the device's sound against the build's take resampled offline with a windowed sinc in doubles (a cutoff as a share of the song's Nyquist)
    private static double Residual(float[] device, short[][] take, int rate, int half, double beta, double share)
    {
        // two seconds from bar 2 on (the whole take would take minutes at 512 taps); the window from a fine table (a straight line between 2^16 points)
        int frames = device.Length / 2;
        const int Points = 1 << 16;
        int Half = half;
        double[] windows = new double[Points + 2];
        for (int i = 0; i <= Points + 1; i++)
        {
            double r = Math.Min(1, i / (double)Points);
            windows[i] = BesselI0(beta * Math.Sqrt(1 - (r * r))) / BesselI0(beta);
        }

        double cutoff = 0.5 * share, sum = 0, err = 0;
        double[] kernel = new double[2 * Half];
        for (int j = Device; j < Math.Min(frames - 64, 3 * Device); j++)
        {
            double at = (double)j * rate / Device;
            int centre = (int)Math.Floor(at);
            for (int k = 0; k < 2 * Half; k++)
            {
                double d = at - (centre - Half + 1 + k), r = Math.Abs(d) / Half * Points;
                int i = (int)r;
                double window = r >= Points ? 0 : windows[i] + ((windows[i + 1] - windows[i]) * (r - i));
                double sinc = Math.Abs(d) < 1e-12 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * d) / (Math.PI * d);
                kernel[k] = sinc * window;
            }

            for (int ch = 0; ch < 2; ch++)
            {
                short[] x = take[Math.Min(ch, take.Length - 1)];
                double y = 0;
                for (int k = 0; k < 2 * Half; k++)
                {
                    int n = centre - Half + 1 + k;
                    if (n >= 0 && n < x.Length) y += x[n] / 32768.0 * kernel[k];
                }

                sum += y * y;
                double e = device[(2 * j) + ch] - y;
                err += e * e;
            }
        }

        return 10 * Math.Log10(Math.Max(1e-24, err) / Math.Max(1e-24, sum));
    }

    private static double BesselI0(double x)
    {
        double sum = 1, term = 1;
        for (int k = 1; k < 64; k++)
        {
            term *= x / 2 / k;
            sum += term * term;
        }

        return sum;
    }

    private async Task<(short[][] Channels, int Rate)> TakeOf(string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, Song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return (result, reader.WaveFormat.SampleRate);
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
