using System.Diagnostics;
using Ample.Stairway.Performance;
using Xunit.Abstractions;

namespace Ample.Stairway.Tests;

/// <summary>Key lock of a deck (Z135): the pitch moves by the ratio, the duration and the level stay, a ratio of 1 is a pure delay, no allocation.</summary>
public sealed class KeyLockTests(ITestOutputHelper output)
{
    private const int Rate = 44100;

    private static int[] Tone(double hz, double seconds, int amplitude = 12000, double second = 0)
    {
        int frames = (int)(Rate * seconds);
        int[] buf = new int[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            double v = Math.Sin(2 * Math.PI * hz * i / Rate) + (second > 0 ? 0.5 * Math.Sin(2 * Math.PI * second * i / Rate) : 0);
            buf[i * 2] = buf[(i * 2) + 1] = (int)(amplitude * v);
        }

        return buf;
    }

    private static void Run(KeyLock k, int[] buf, int chunk = 512)
    {
        int frames = buf.Length / 2;
        for (int at = 0; at < frames; at += chunk)
        {
            int n = Math.Min(chunk, frames - at);
            k.Process(buf.AsSpan(at * 2, n * 2), n);
        }
    }

    private static double Frequency(int[] buf, int fromFrame)
    {
        int crossings = 0, first = -1, last = -1;
        for (int i = fromFrame + 1; i < buf.Length / 2; i++)
        {
            if (buf[(i - 1) * 2] < 0 && buf[i * 2] >= 0)
            {
                if (first < 0) first = i;
                last = i;
                crossings++;
            }
        }

        return (crossings - 1) / ((last - first) / (double)Rate);
    }

    [Fact]
    public void A_ratio_of_one_is_the_input_delayed_by_the_latency_sample_for_sample()
    {
        KeyLock k = new(Rate, 2);
        int[] input = Tone(220, 1, second: 1330);
        int[] buf = [.. input];
        Run(k, buf, 333);
        int d = k.LatencyFrames;
        Assert.InRange(d, Rate * 0.035, Rate * 0.045);
        for (int i = 0; i < d * 2; i++) Assert.Equal(0, buf[i]);
        for (int i = d * 2; i < buf.Length; i++) Assert.Equal(input[i - (d * 2)], buf[i]);
        Assert.Equal(0, k.Splices);
    }

    [Theory]
    [InlineData(1 / 1.08)]
    [InlineData(1.08)]
    [InlineData(1 / 1.02)]
    [InlineData(1.5)]
    public void The_pitch_moves_by_the_ratio_and_the_level_stays(double ratio)
    {
        KeyLock k = new(Rate, 2) { Ratio = ratio };
        int[] buf = Tone(440, 4);
        Run(k, buf);
        Assert.InRange(Frequency(buf, Rate), 440 * ratio * 0.995, 440 * ratio * 1.005);
        Assert.True(k.Splices >= 2, $"splices {k.Splices}");

        // no dips at the splices: every 5 ms window after the start is near the tone's level (rms 12000 / sqrt 2)
        int w = Rate / 200;
        for (int at = Rate; at + w < buf.Length / 2; at += w)
        {
            double sum = 0;
            for (int i = at; i < at + w; i++) sum += (double)buf[i * 2] * buf[i * 2];
            double rms = Math.Sqrt(sum / w);
            Assert.InRange(rms, 8485 * 0.85, 8485 * 1.15);
        }
    }

    [Fact]
    public void A_chord_keeps_its_two_notes_after_a_shift()
    {
        double ratio = 1 / 1.06;
        KeyLock k = new(Rate, 2) { Ratio = ratio };
        int[] buf = Tone(330, 3, 8000, second: 495);
        Run(k, buf);
        double Power(double hz)
        {
            double re = 0, im = 0;
            for (int i = Rate; i < buf.Length / 2; i++)
            {
                double a = 2 * Math.PI * hz * i / Rate;
                re += buf[i * 2] * Math.Cos(a);
                im += buf[i * 2] * Math.Sin(a);
            }

            return Math.Sqrt((re * re) + (im * im));
        }

        double lowNote = Power(330 * ratio), highNote = Power(495 * ratio), oldNote = Power(330);
        Assert.True(lowNote > 10 * oldNote, $"{lowNote} vs {oldNote}");
        Assert.InRange(highNote / lowNote, 0.35, 0.65);   // the second note was half as loud and stays so
    }

    [Fact]
    public void A_sudden_change_of_ratio_stays_in_range_and_finite()
    {
        KeyLock k = new(Rate, 2) { Ratio = 2 };
        int[] buf = Tone(300, 3);
        for (int at = 0, n = 0; at < buf.Length / 2; at += 256, n++)
        {
            k.Ratio = n % 20 < 10 ? 2 : 0.5;
            int count = Math.Min(256, (buf.Length / 2) - at);
            k.Process(buf.AsSpan(at * 2, count * 2), count);
        }

        Assert.All(buf, v => Assert.InRange(v, -40000, 40000));
    }

    [Fact]
    public void Processing_allocates_nothing_and_its_cost_per_deck_is_small()
    {
        KeyLock k = new(Rate, 2) { Ratio = 1 / 1.08 };
        int[] buf = Tone(440, 1);
        Run(k, buf);
        Stopwatch watch = new();   // made before the count starts: the stopwatch object itself is 40 bytes
        long before = GC.GetAllocatedBytesForCurrentThread();
        watch.Start();
        const int Seconds = 20;
        for (int s = 0; s < Seconds; s++)
        {
            k.Ratio = s % 2 == 0 ? 1 / 1.08 : 1.08;
            Run(k, buf);
        }

        watch.Stop();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        double share = watch.Elapsed.TotalSeconds / Seconds;
        output.WriteLine($"key lock: {share * 100:0.00} % of one core per stereo deck at {Rate} Hz, {k.Splices} splices");
        Assert.True(share < 0.05, $"key lock takes {share * 100:0.0} % of a core");
    }
}
