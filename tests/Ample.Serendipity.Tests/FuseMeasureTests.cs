using System.IO;
using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;
using Ample.Testing;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Z74 and Z75: the per-buffer time record of the live chain, and a soak of twenty minutes of audio through a tree with loops, seeks and hand-overs. Written on
/// the unpushed branch fuse/measure (f9873fc8) and carried over by the review of 2026-11-26; the trees are built without workers, so the test thread pumps them.
/// </summary>
[Collection(MeasuredAlone.Name)]
public sealed class FuseMeasureTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Rate = 48000;

    [Fact]
    public void A_slow_stage_gives_deadline_misses_and_the_record_does_not_allocate()
    {
        using TakeStream take = Take(Rate * 3);
        FuseChainVoice voice = new(take, [("slow", new SlowEffect(TimeSpan.FromMilliseconds(4)), new BlockMeter())]);
        float[] buffer = new float[96 * 2];   // 96 frames are 2 ms of audio: a 4 ms stage misses every buffer
        for (int i = 0; i < 30; i++)
        {
            take.Pump();
            voice.Render(buffer, 96);
        }

        (int buffers, double p50, double p95, double p99, double worst, long misses) = voice.BufferStats();
        Assert.True(buffers >= 20);
        Assert.True(misses >= 20, "misses: " + misses);
        Assert.True(p50 > 1.0 && p95 >= p50 && p99 >= p95 && worst >= p99, $"{p50} {p95} {p99} {worst}");

        // the record itself: a fast chain (the volume twin), no allocation on this thread per buffer
        using TakeStream quick = Take(Rate * 3);
        FuseChainVoice light = new(quick, [("v", StreamingEffects.Create("volume", n => n == "gain" ? "-2" : string.Empty, Rate, 2)!, new BlockMeter())]);
        float[] b2 = new float[480 * 2];
        long ownMisses = 0;   // misses of buffers without a garbage collection while they were made
        for (int i = 0; i < 60; i++)
        {
            quick.Pump();
            Array.Clear(b2);
            ownMisses += Missed(light, b2);
        }

        string?[] windows = new string?[5];
        for (int w = 0; w < windows.Length; w++)
        {
            windows[w] = AudioThreadBytes.Steady(100, _ =>
            {
                Array.Clear(b2);
                ownMisses += Missed(light, b2);
            });
        }

        // the least of five windows, as before: one window that allocated nothing is enough
        Assert.True(windows.Any(x => x is null), "allocated per window: " + string.Join(", ", windows));

        // a light stage takes about 0.5 % of its 10 ms (measured). A blocking garbage collection of another thread stops this one for 10 to 40 ms (a probe
        // with collections on another thread: 161 of 163 misses fell in a collection), so those buffers are left out; a rare preemption at full CPU is allowed
        (int count, double lightP50, _, _, _, long all) = light.BufferStats();
        output.WriteLine($"light stage: p50 {lightP50:0.0000} of the deadline, {all} misses, {ownMisses} without a collection, in {count} buffers");
        Assert.True(lightP50 < 0.25, $"p50 {lightP50}");
        Assert.True(ownMisses <= 5, $"{ownMisses} buffers over the deadline without a collection ({all} in all)");
    }

    // renders a buffer of 480 frames; 1 when it missed its deadline while no garbage collection ran (no allocation)
    private static long Missed(FuseChainVoice voice, float[] buffer)
    {
        int collections = GC.CollectionCount(0);
        long misses = voice.DeadlineMisses;
        voice.Render(buffer, 480);
        return voice.DeadlineMisses > misses && GC.CollectionCount(0) == collections ? 1 : 0;
    }

    [Fact]
    public void The_diagnostics_line_names_the_tail()
    {
        Assert.Equal("Fuse buffers: p99 42 % of the deadline, worst 120 %, 3 over the deadline.", FuseDiagnostics.BufferLine(0.42, 1.2, 3));
    }

    [Fact]
    [Trait("Category", "Performance")]   // twenty minutes of audio: the quick suite (check-all) leaves Performance out, it does not know a Soak category
    public void Twenty_minutes_of_audio_with_seeks_and_hand_overs_keep_memory_flat_and_retire_every_take()
    {
        TakeStream[] takes = [Take(Rate * 3), Take(Rate * 5), Take(Rate * 4), Take(Rate * 2)];
        string T(string name) => name == "gains" ? "0 -3" : string.Empty;
        FuseChainVoice key = new(takes[1], []);
        IStreamingEffect keyed = StreamingEffects.Create("compressor", T, Rate, 2, keyed: true)!;
        FuseChainVoice ducked = new(takes[0], [("duck", keyed, new BlockMeter())], keys: new Dictionary<string, FuseChainVoice> { ["duck"] = key });
        Ample.Language.BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Ample.Language.Parameter("gains", "0 -3", 0));
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = ducked, ["in2"] = new(takes[2], []), ["in3"] = new(takes[3], []) });
        FuseChainVoice top = new(mix, [("loud", StreamingEffects.Create("volume", n => n == "gain" ? "-2" : string.Empty, Rate, 2)!, new BlockMeter())]);

        float[] buffer = new float[480 * 2];
        const int buffers = 20 * 60 * Rate / 480;   // twenty minutes of audio
        const int seekEvery = 30 * Rate / 480;
        const int handOverEvery = 10 * Rate / 480;
        long baseline = 0;
        long peak = 0;
        for (int i = 1; i <= buffers; i++)
        {
            foreach (TakeStream t in takes) t.Pump();
            Array.Clear(buffer);
            top.Render(buffer, 480);
            if (i % seekEvery == 0) top.SeekTo((i * 480L) % (Rate * 7));   // a rebuild-like seek
            if (i % handOverEvery == 0)
            {
                string gain = (-2 - (i / handOverEvery % 5)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(top.Replace("loud", StreamingEffects.Create("volume", n => n == "gain" ? gain : string.Empty, Rate, 2)!));
            }

            if (i == buffers / 10) baseline = Settled();
            if (i > buffers / 10 && i % (buffers / 20) == 0) peak = Math.Max(peak, Settled());
        }

        output.WriteLine($"managed memory: {baseline} bytes after the first tenth, {peak} bytes at most after it");
        Assert.True(peak - baseline < 8 * 1024 * 1024, $"memory grew from {baseline} to {peak} bytes");
        top.RetireAll();
        foreach (TakeStream t in takes)
        {
            Assert.True(t.IsRetired, "a take was not retired: " + t.Name);
            t.Dispose();
        }
    }

    private static long Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(true);
    }

    private static TakeStream Take(int frames)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[frames * 2];
            for (int f = 0; f < frames; f++) pcm[2 * f] = pcm[(2 * f) + 1] = (short)(12000 * Math.Sin(2 * Math.PI * 220 * f / Rate));
            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        TakeStream take = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    private sealed class SlowEffect(TimeSpan cost) : IStreamingEffect
    {
        public string BlockType => "slow";

        public bool Exact => false;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(cost.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
            while (System.Diagnostics.Stopwatch.GetTimestamp() < until)
            {
            }
        }

        public void Reset()
        {
        }
    }
}
