using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Audio.Tests;

/// <summary>
/// Z98: the live convolution off the audio thread. The exact one convolves its blocks on a worker (the build's samples, two blocks of look-ahead) and is
/// safe when the worker is late; the partitioned one is the approximation with a look-ahead of one partition, at most one step of 32768 from the build.
/// </summary>
[Collection("Wall-clock limits (measured alone)")]
public sealed class LiveConvolutionTests
{
    private const int Rate = 44100;

    private static ConvolutionImpulse Impulse(double seconds = 0.3, int predelay = 0, double mix = 0.4)
    {
        int n = (int)(Rate * seconds);
        double[] ir = new double[n];
        uint seed = 7;
        double energy = 0;
        for (int i = 0; i < n; i++)
        {
            seed = (seed * 1664525) + 1013904223;
            ir[i] = ((((seed >> 8) & 0xFFFF) / 32768.0) - 1) * Math.Exp(-6.0 * i / n);
            energy += ir[i] * ir[i];
        }

        for (int i = 0; i < n; i++) ir[i] /= Math.Sqrt(energy);
        return ConvolutionImpulse.Of(ir, mix, 1, predelay, SampleMath.Legacy);
    }

    private static short[][] Input(double seconds = 3)
    {
        int n = (int)(Rate * seconds);
        short[] left = new short[n], right = new short[n];
        uint seed = 3;
        for (int i = 0; i < n; i++)
        {
            seed = (seed * 22695477) + 1;
            double hit = (i % 11025) < 400 ? 9000 : 0;   // a click every quarter second, so the tails overlap the blocks
            left[i] = (short)((6000 * Math.Sin(2 * Math.PI * 220 * i / Rate)) + (hit * ((seed >> 20) / 2048.0 - 1)));
            right[i] = (short)((5000 * Math.Sin(2 * Math.PI * 331 * i / Rate)) + (hit * ((seed >> 21) / 1024.0 - 1)));
        }

        return [left, right];
    }

    private static short[][] Build(ConvolutionImpulse impulse, short[][] input) =>
        [
            ConvolutionRenderer.ConvolveAndBlend(input[0], impulse, CancellationToken.None),
            ConvolutionRenderer.ConvolveAndBlend(input[1], impulse, CancellationToken.None),
        ];

    // the block's parameters: nothing written, and the partition the budget sets when it picks the partitioned convolution
    private static Func<string, string> Text(int partition = 0)
    {
        string size = partition.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return name => name == StreamingEffects.ConvolutionPartition && partition > 0 ? size : string.Empty;
    }

    // the twin fed in odd buffers with their take frames, its look-ahead let out by silence after the input; pause: a wait after every buffer (real time)
    private static short[][] Run(IStreamingEffect twin, short[][] input, int chunk = 377, TimeSpan pause = default)
    {
        int frames = input[0].Length, latency = twin.LatencyFrames;
        int[] buffer = new int[2 * chunk];
        short[] left = new short[frames], right = new short[frames];
        for (int at = 0; at < frames + latency; at += chunk)
        {
            int n = Math.Min(chunk, frames + latency - at);
            for (int f = 0; f < n; f++)
            {
                bool inside = at + f < frames;
                buffer[2 * f] = inside ? input[0][at + f] : 0;
                buffer[(2 * f) + 1] = inside ? input[1][at + f] : 0;
            }

            twin.Process(buffer, n, at);
            for (int f = 0; f < n; f++)
            {
                int to = at + f - latency;
                if (to < 0 || to >= frames) continue;
                left[to] = (short)buffer[2 * f];
                right[to] = (short)buffer[(2 * f) + 1];
            }

            if (pause > TimeSpan.Zero) Thread.Sleep(pause);
        }

        return [left, right];
    }

    private static (int Most, int Count) Differences(short[][] a, short[][] b)
    {
        int most = 0, count = 0;
        for (int ch = 0; ch < 2; ch++)
        {
            for (int i = 0; i < a[ch].Length; i++)
            {
                int d = Math.Abs(a[ch][i] - b[ch][i]);
                most = Math.Max(most, d);
                if (d > 0) count++;
            }
        }

        return (most, count);
    }

    [Fact]
    public void The_exact_convolution_on_its_worker_is_the_build_with_two_blocks_of_look_ahead()
    {
        ConvolutionImpulse impulse = Impulse(predelay: 300);
        short[][] input = Input();
        IStreamingEffect twin = StreamingEffects.Convolution(Text(), impulse, 2)!;
        Assert.Equal(2 * impulse.Block, twin.LatencyFrames);
        Assert.True(twin.Exact);
        Assert.Equal((0, 0), Differences(Build(impulse, input), Run(twin, input)));   // fed faster than real time: many blocks are late, all exact
    }

    [Fact]
    public void When_the_worker_never_comes_every_block_is_made_on_the_audio_thread_and_counted()
    {
        ConvolutionImpulse impulse = Impulse();
        short[][] input = Input();
        IStreamingEffect twin = StreamingEffects.Convolution(Text(), impulse, 2, worker: false)!;
        Assert.Equal((0, 0), Differences(Build(impulse, input), Run(twin, input)));
        IOffThreadEffect counters = Assert.IsAssignableFrom<IOffThreadEffect>(twin);
        long blocks = ((input[0].Length + twin.LatencyFrames) / impulse.Block) - 2;
        Assert.InRange(counters.LateBlocks, blocks, blocks + 2);
        Assert.Equal(counters.LateBlocks, counters.InlineBlocks);
    }

    [Fact]
    public void At_real_time_the_worker_is_in_time_and_the_samples_are_the_same()
    {
        ConvolutionImpulse impulse = Impulse(0.09);   // a 4096 block: 93 ms each, a buffer of 441 frames every 10 ms
        short[][] input = Input(2);
        IStreamingEffect twin = StreamingEffects.Convolution(Text(), impulse, 2)!;
        Assert.Equal((0, 0), Differences(Build(impulse, input), Run(twin, input, 441, TimeSpan.FromMilliseconds(10))));
        IOffThreadEffect counters = (IOffThreadEffect)twin;
        // the shared PC may stall a worker once or twice; on a shared CI runner the thread pool, busy with the other tests, may start the worker late for every block: the samples are still the same
        long allowed = Environment.GetEnvironmentVariable("CI") is "true" ? long.MaxValue : 2;
        Assert.True(counters.LateBlocks <= allowed, $"late blocks: {counters.LateBlocks}");
    }

    [Fact]
    public void After_a_reset_the_exact_convolution_starts_again_and_is_the_build_again()
    {
        ConvolutionImpulse impulse = Impulse();
        short[][] input = Input(1.5);
        IStreamingEffect twin = StreamingEffects.Convolution(Text(), impulse, 2)!;
        Run(twin, Input(0.7));
        twin.Reset();
        Assert.Equal((0, 0), Differences(Build(impulse, input), Run(twin, input)));
    }

    [Theory]
    [InlineData(1024, 0)]
    [InlineData(512, 441)]
    public void The_partitioned_convolution_is_within_one_step_of_the_build_at_one_partition_of_look_ahead(int partition, int predelay)
    {
        ConvolutionImpulse impulse = Impulse(predelay: predelay);
        short[][] input = Input();
        IStreamingEffect twin = StreamingEffects.Convolution(Text(partition), impulse, 2)!;
        Assert.Equal(partition, twin.LatencyFrames);
        Assert.False(twin.Exact);
        (int most, int count) = Differences(Build(impulse, input), Run(twin, input));
        Assert.True(most <= 1, $"largest difference {most}");
        Assert.True(count < input[0].Length / 100, $"{count} samples differ");
    }

    [Fact]
    public void Neither_convolution_allocates_on_the_audio_thread()
    {
        ConvolutionImpulse impulse = Impulse(0.09);
        foreach (IStreamingEffect twin in new[] { StreamingEffects.Convolution(Text(), impulse, 2, worker: false)!, StreamingEffects.Convolution(Text(1024), impulse, 2)! })
        {
            int[] buffer = new int[960];
            for (int i = 0; i < 960; i++) buffer[i] = (i * 37 % 2000) - 1000;
            long take = 0;
            for (int k = 0; k < 400; k++, take += 480) twin.Process(buffer, 480, take);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 400; k++, take += 480)
            {
                twin.Process(buffer, 480, k == 200 ? take + 9999 : take);   // a jump inside the window too
                if (k == 200) take += 9999;
            }

            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }

    [Theory]
    [InlineData(200)]
    [InlineData(1000)]
    [InlineData(5000)]
    public void A_preview_rate_response_gives_the_wet_level_of_the_build(int hz)
    {
        // a preview build (22050) reads the response at the build's rate, makes it unit energy there and resamples it band-limited: an impulse read at
        // 22050 without a filter folded its highs onto the band (+1.8 dB at 200 Hz, -0.8 dB at 1 kHz, -1.5 dB at 5 kHz for this one)
        string folder = Directory.CreateTempSubdirectory("ample-conv-rate-").FullName;
        try
        {
            short[] response = new short[Rate / 4];
            uint seed = 4242;
            for (int i = 0; i < response.Length; i++)
            {
                seed = (seed * 1664525) + 1013904223;
                response[i] = (short)(((seed / 4294967296.0 * 2) - 1) * 20000 * Math.Exp(-6.0 * i / response.Length));
            }

            File.WriteAllBytes(Path.Combine(folder, "ir.wav"), Wav.Encode(response, Rate));
            BlockNode block = new() { Type = "convolution", Name = "room" };
            block.Parameters.Add(new Parameter("file", "ir.wav", 0));
            // the wet power of 32 tones in a band above hz: one tone alone meets a peak or a dip of the random response, a band gives its level
            double Wet(int rate)
            {
                ConvolutionImpulse impulse = ConvolutionImpulse.Load(folder, block, null, name => name switch { "file" => "ir.wav", "mix" => "100", _ => string.Empty }, rate, SampleMath.Legacy);
                double power = 0;
                for (int k = 0; k < 32; k++)
                {
                    double f = hz * (1 + (k / 64.0));
                    short[] tone = [.. Enumerable.Range(0, rate).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * f * i / rate)))];
                    short[] wet = ConvolutionRenderer.ConvolveAndBlend(tone, impulse, CancellationToken.None);
                    power += wet[(rate / 2)..].Average(v => (double)v * v);
                }

                return power;
            }

            double db = 10 * Math.Log10(Wet(22050) / Wet(Rate));
            Assert.InRange(db, -0.25, 0.25);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static double[] Decaying(int length)
    {
        double[] ir = new double[length];
        uint seed = 99;
        for (int i = 0; i < length; i++)
        {
            seed = (seed * 1664525) + 1013904223;
            ir[i] = ((seed / 4294967296.0 * 2) - 1) * Math.Exp(-6.0 * i / length);
        }

        return ir;
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(48000)]
    [InlineData(16000)]
    public void The_polyphase_resampler_gives_the_taps_worked_out_per_sample(int to)
    {
        double[] ir = Decaying(Rate / 10);
        double[] table = ConvolutionImpulse.AtRate(ir, Rate, to), direct = ConvolutionImpulse.AtRateDirect(ir, Rate, to);
        Assert.Equal(direct.Length, table.Length);
        Assert.All(Enumerable.Range(0, table.Length), i => Assert.InRange(table[i] - direct[i], -1e-9, 1e-9));
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(48000)]
    public void A_20_second_response_is_resampled_in_well_under_a_second(int to)
    {
        // every preview build at another rate pays this: the direct sinc took 11 to 12 s for 20 s (Debug, review of #2048)
        double[] ir = Decaying(Rate * 20);
        ConvolutionImpulse.AtRate(ir[..1000], Rate, to);   // the JIT
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double[] output = ConvolutionImpulse.AtRate(ir, Rate, to);
        clock.Stop();
        Assert.Equal((int)((long)ir.Length * to / Rate), output.Length);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5), $"{clock.Elapsed.TotalMilliseconds:F0} ms");
    }
}
