using System.Diagnostics;
using Ample.Audio.Engine;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The threshold curve of a follow's quick-start estimate (<see cref="Planner.ThresholdCurve"/>) is read at the frames of the range only: the same values as those
/// frames of the whole take's curve (auto, lfo, env, at odd boundaries and past int.MaxValue frames), without building the frames before the range.
/// </summary>
public sealed class FollowThresholdRangeTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Bar = 88200;   // 120 BPM

    public static TheoryData<string> Curves => new()
    {
        "auto(1:20, 3:80)",
        "auto(1:10, 2.37:90, 9.5s:35, 6:60)",
        "auto(2:15 exp 40, 4:85 sine 3, 5:30 stairs 4, 7:70 pulse 2 30, 9:20 s -30, 11:60 hold, 12:40)",
        "auto(1:-5, 3:150)",   // clamped to 1 .. 100
        "lfo(4, 10, 90)",
        "env(2, 1, 1, 2, 15, 85)",
    };

    [Theory]
    [MemberData(nameof(Curves))]
    public void The_range_has_the_values_of_the_same_frames_of_the_whole_take(string text)
    {
        int total = (12 * Bar) + 777;
        double[] whole = CurveReader.PerSample(text, Bar, Rate, 1, total, 1, 100)!;
        long point = (long)Math.Round(1.37 * Bar);   // the point at bar 2.37
        (long A, long B)[] ranges =
        [
            (0, total), (0, 1), (1, 2), (Bar - 1, Bar + 1), (Bar, Bar + 1), ((2 * Bar) + 12345, (5 * Bar) - 7), (point - 1, point + 1), (point, point + 63),
            ((3 * Bar) - 1, (9 * Bar) + 1), (total - 3, total), (total - 1, total),
        ];
        foreach ((long a, long b) in ranges)
        {
            double[] part = Planner.ThresholdCurve(text, Bar, Rate, a, b)!;
            Assert.Equal(whole[(int)a..(int)b], part);
        }
    }

    [Fact]
    public void A_fixed_threshold_has_no_curve() => Assert.Null(Planner.ThresholdCurve("30", Bar, Rate, 5 * Bar, 6 * Bar));

    [Theory]
    [InlineData("auto(1:10, 20000s:90, 90000s:30)")]
    [InlineData("lfo(4, 10, 90)")]
    [InlineData("env(2, 1, 1, 2, 15, 85)")]
    public void A_range_past_int_MaxValue_frames_is_read_at_its_own_frames(string text)
    {
        // 3 000 000 123 frames is 18.9 hours at 44.1 kHz: the bar that holds the range, read from its own start, gives the same frames
        const long From = 3_000_000_123L;
        const int Count = 5000;
        int offset = (int)(From % Bar);
        double[] bar = CurveReader.PerSample(text, Bar, Rate, (int)(From / Bar) + 1, offset + Count, 1, 100)!;
        Assert.Equal(bar[offset..], Planner.ThresholdCurve(text, Bar, Rate, From, From + Count));
    }

    [Fact]
    public void A_late_range_of_a_long_take_reads_only_its_own_frames()
    {
        // a seek to minute 9 of a 10-minute song: 4 bars of pre-roll and the first unit of 1 bar, as a quick start asks
        const string Text = "auto(1:20, 150:80, 300:30)";
        long seek = 9L * 60 * Rate, from = seek - (4L * Bar), to = seek + Bar;
        long[] bytes = new long[5];
        double[] ms = new double[5];
        for (int run = 0; run < bytes.Length; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch watch = Stopwatch.StartNew();
            double[]? curve = Planner.ThresholdCurve(Text, Bar, Rate, from, to);
            ms[run] = watch.Elapsed.TotalMilliseconds;
            bytes[run] = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(to - from, curve!.Length);
        }

        Array.Sort(ms);
        output.WriteLine($"range {to - from} frames ending at frame {to}: allocated {bytes.Max() / 1e6:0.0} MB (most of 5 runs), median {ms[2]:0.0} ms");
        Assert.True(bytes.Max() <= (12 * (to - from)) + (1 << 20), $"allocated {bytes.Max()} bytes for a range of {to - from} frames");
    }
}
