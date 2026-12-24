using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Measurements for the review of phase 2 (plan/pulse/segments-on-demand.md, 23): how large the step in the output is where a twin takes new values,
/// against the steps of the music before it and against a twin made again; and how many bytes a fresh twin costs (the fresh twin of <c>TryRetune</c> is
/// made off the audio thread and dropped). They print; the assertions only keep the measurement honest.
/// </summary>
public sealed class RetuneMeasureTests(ITestOutputHelper output)
{
    private const int Rate = 44100;

    private static IEnumerable<(string Type, string Before, string After)> Rows() =>
        RetuneTests.Changes.Select(r => ((string)r[0], (string)r[1], (string)r[2]))
            .Concat(RetuneTests.Stateless.Select(r => ((string)r[0], (string)r[1], (string)r[2])));

    // the largest step between two neighbouring samples in frames [from, to), both channels
    private static int Step(int[] x, int from, int to)
    {
        int most = 0;
        for (int f = Math.Max(1, from); f < to; f++)
        {
            most = Math.Max(most, Math.Max(Math.Abs(x[2 * f] - x[(2 * f) - 2]), Math.Abs(x[(2 * f) + 1] - x[(2 * f) - 1])));
        }

        return most;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_step_where_new_values_come_and_the_bytes_of_a_fresh_twin()
    {
        int cut = (2 * Rate) + 123, frames = cut + (Rate / 2);
        foreach ((string type, string before, string after) in Rows())
        {
            int[] input = RetuneTests.Signal(frames, 5), retuned = (int[])input.Clone(), remade = (int[])input.Clone();
            IStreamingEffect a = RetuneTests.Make(type, before), b = RetuneTests.Make(type, before);
            RetuneTests.Run(a, retuned, 0, cut);
            RetuneTests.Run(b, remade, 0, cut);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            IStreamingEffect fresh = StreamingEffects.Create(type, RetuneTests.Text(after), Rate, 2, valuesOnly: true)!;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Assert.True(((IRetunableEffect)a).TryRetune(fresh));
            RetuneTests.Run(a, retuned, cut, frames);
            RetuneTests.Run(RetuneTests.Make(type, after), remade, cut, frames);
            int music = Step(retuned, cut - (Rate / 5), cut);   // the largest step of the 200 ms before the change
            int atRetune = Step(retuned, cut, cut + 64), atRemake = Step(remade, cut, cut + 64);
            output.WriteLine($"{type,-11} [{before}] -> [{after}]: step at change {atRetune} (remade {atRemake}), music before {music}, "
                + $"ratio {(double)atRetune / Math.Max(1, music):0.00}; fresh twin {bytes / 1024.0:0.0} KiB");
            Assert.True(music > 0);
        }
    }
}
