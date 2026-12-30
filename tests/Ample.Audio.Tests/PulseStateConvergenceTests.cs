using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 0 of plan/pulse/segments-on-demand.md: hypotheses H1 (two instances of a stateful twin that start from different states and then get the
/// same input end with the same samples) and H1b (a twin that gets silence for longer than its memory is in the state of a fresh twin). Both decide
/// whether a seek can become exact without a checkpoint (sections 9.4 and 9.6). The equality of all later output is the observable stand-in for the
/// equality of the state: the twins do not expose their state yet (that is phase 3).
/// </summary>
public sealed class PulseStateConvergenceTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Channels = 2;

    // tremolo is left out: its wave is a function of the song frame (it needs the timing), so it carries no state between frames
    /// <summary>The twins measured, with the values the song would write (anything not named falls back to the twin's own default).</summary>
    public static TheoryData<string, string> Twins => new()
    {
        { "delay", "time=250;feedback=35" },
        { "delay", "time=400;feedback=80" },
        { "reverb", "" },
        { "reverb", "size=90;decay=90" },
        { "filter", "cutoff=800;resonance=60" },
        { "filter", "model=ladder;cutoff=800;resonance=60" },
        { "eq", "low=6;mid=-4;high=3" },
        { "peq", "band1_gain=6;band1_hz=200;band2_gain=-5;band2_hz=3000" },
        { "compressor", "threshold=-24;ratio=4" },
        { "compressor", "mode=nectar;threshold=-24;ratio=4" },
        { "compressor", "reduction=db;threshold=-24;ratio=4" },
        { "gate", "threshold=-40" },
        { "chorus", "" },
        { "flanger", "feedback=50" },
        { "phaser", "" },
        { "limiter", "" },
    };

    private static Func<string, string> Text(string values)
    {
        Dictionary<string, string> map = values.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        return name => map.GetValueOrDefault(name) ?? string.Empty;
    }

    // a deterministic, music-like input: a tone with an envelope every half second plus a little noise, from a seed
    private static int[] Signal(int frames, ulong seed, double hz)
    {
        int[] x = new int[frames * Channels];
        ulong s = seed;
        for (int i = 0; i < frames; i++)
        {
            s = (s * 6364136223846793005UL) + 1442695040888963407UL;
            int noise = (int)((s >> 33) % 2001) - 1000;
            double env = Math.Exp(-(i % (Rate / 2)) / (Rate * 0.08));
            int v = (int)(12000 * env * Math.Sin(2 * Math.PI * hz * i / Rate)) + noise;
            x[2 * i] = v;
            x[(2 * i) + 1] = -v / 2;
        }

        return x;
    }

    private static int[] Run(IStreamingEffect fx, int[] input)
    {
        int[] buffer = (int[])input.Clone();
        const int Block = 441;   // a device-like buffer
        int frames = buffer.Length / Channels;
        for (int at = 0; at < frames; at += Block)
        {
            int n = Math.Min(Block, frames - at);
            fx.Process(buffer.AsSpan(at * Channels, n * Channels), n);
        }

        return buffer;
    }

    // the frame after which a and b are equal to the end, or -1 when they differ in the last frame
    private static long EqualFrom(int[] a, int[] b, int fromFrame)
    {
        int frames = a.Length / Channels;
        int last = -1;
        for (int i = fromFrame; i < frames; i++)
        {
            if (a[2 * i] != b[2 * i] || a[(2 * i) + 1] != b[(2 * i) + 1]) last = i;
        }

        return last == frames - 1 ? -1 : last + 1;
    }

    [MeasureTheory("how long two start states of a twin take to agree (prints, no limit)")]
    [Trait("Category", "Benchmark")]
    [MemberData(nameof(Twins))]
    public void H1_two_start_states_under_the_same_input(string type, string values)
    {
        int prefix = 3 * Rate, shared = 20 * Rate;
        int[] x = Signal(prefix + shared, 7, 220);
        int[] y = Signal(prefix, 99, 330);
        int[] other = [.. y, .. x.AsSpan(prefix * Channels).ToArray()];
        IStreamingEffect? a = StreamingEffects.Create(type, Text(values), Rate, Channels);
        IStreamingEffect? b = StreamingEffects.Create(type, Text(values), Rate, Channels);
        Assert.NotNull(a);
        Assert.NotNull(b);
        long from = EqualFrom(Run(a, x), Run(b!, other), prefix);
        int memory = StreamingEffects.MemoryOf(type, Text(values), Rate);
        string verdict = from < 0 ? "never within 20 s" : from <= prefix ? "equal at once" : $"equal after {(from - prefix) * 1000.0 / Rate:0.0} ms";
        output.WriteLine($"H1 {type} [{values}]: {verdict}; MemoryOf {memory * 1000.0 / Rate:0} ms");
    }

    [MeasureTheory("how long two start states of a twin take to agree (prints, no limit)")]
    [Trait("Category", "Benchmark")]
    [MemberData(nameof(Twins))]
    public void H1b_silence_brings_the_state_of_a_fresh_twin(string type, string values)
    {
        int loud = 2 * Rate, quiet = 30 * Rate, after = 2 * Rate;
        int[] x = Signal(loud, 11, 440);
        int[] z = Signal(after, 5, 165);
        IStreamingEffect? used = StreamingEffects.Create(type, Text(values), Rate, Channels);
        Assert.NotNull(used);
        Run(used!, x);
        // silence in steps; after each step a copy of the remaining test is not possible (no state copy yet), so the silence is fed once, in
        // growing amounts on separate instances, and each is compared with a fresh twin on the same new input
        int[] silenceSteps = [Rate / 10, Rate / 2, Rate, 2 * Rate, 5 * Rate, 10 * Rate, quiet];
        string found = "never within 30 s";
        foreach (int silence in silenceSteps)
        {
            IStreamingEffect warm = StreamingEffects.Create(type, Text(values), Rate, Channels)!;
            IStreamingEffect fresh = StreamingEffects.Create(type, Text(values), Rate, Channels)!;
            Run(warm, x);
            Run(warm, new int[silence * Channels]);
            if (EqualFrom(Run(warm, z), Run(fresh, z), 0) == 0)
            {
                found = $"fresh after {silence * 1000.0 / Rate:0} ms of silence";
                break;
            }
        }

        int memory = StreamingEffects.MemoryOf(type, Text(values), Rate);
        output.WriteLine($"H1b {type} [{values}]: {found}; MemoryOf {memory * 1000.0 / Rate:0} ms");
    }
}
