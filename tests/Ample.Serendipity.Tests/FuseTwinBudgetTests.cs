using System.Diagnostics;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A real-time budget of the live twins (issue 2530): a wall-clock limit that states a requirement, so it runs alone (MeasuredAlone) and is tagged Performance,
/// which the quick suite leaves out; a busy runner then cannot fail it through the tests beside it.
/// </summary>
[Collection(MeasuredAlone.Name)]
[Trait("Category", "Performance")]
public sealed class FuseTwinBudgetTests
{
    [Fact]
    public void A_chain_of_sixteen_twins_runs_far_under_real_time()
    {
        // W46: ten seconds of stereo through sixteen twins at 48 kHz in buffers of 480; a guard against a twin that became very slow, not a benchmark of the machine
        Dictionary<string, string> none = [];
        string T(string name) => none.GetValueOrDefault(name, string.Empty);
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, 96000, 48000, 48000);
        string[] types = ["eq", "compressor", "reverb", "delay", "chorus", "phaser", "filter", "distortion", "bitcrusher", "gate", "deesser", "width", "pan", "volume", "peq", "limiter"];
        IStreamingEffect[] chain = [.. types.Select(t => StreamingEffects.Create(t, T, 48000, 2, timing: timing) ?? throw new InvalidOperationException(t))];
        int[] buffer = new int[480 * 2];
        Random noise = new(7);
        Stopwatch clock = Stopwatch.StartNew();
        for (int b = 0; b < 1000; b++)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = noise.Next(-12000, 12000);
            foreach (IStreamingEffect e in chain) e.Process(buffer, 480, (long)b * 480);
        }

        clock.Stop();
        double realTime = clock.Elapsed.TotalSeconds / 10.0;
        Assert.True(realTime < 0.5, $"sixteen twins took {realTime:P0} of real time");
    }
}
