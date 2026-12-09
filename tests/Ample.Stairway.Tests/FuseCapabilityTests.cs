using System.Diagnostics;
using System.IO;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>The capability matrix (W3) stays what the code does, and a long chain of twins stays far under real time (W46).</summary>
public sealed class FuseCapabilityTests
{
    [Fact]
    public void The_capability_matrix_is_current()
    {
        string root = StudioSession.FindAmpleRoot();
        SpecData spec = SpecRoot.At(root).LoadSpecData();
        string path = Path.Combine(root, "plan", "pulse", "capabilities.md");
        string matrix = FuseCapabilities.Matrix(spec);
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_MATRIX") == "1") File.WriteAllText(path, matrix);
        // the committed matrix is a planning file that is not in every copy of the sources; the rows below are checked in every copy
        if (File.Exists(path)) Assert.Equal(matrix, File.ReadAllText(path).ReplaceLineEndings("\n"));
        Assert.Equal("live instrument", FuseCapabilities.Of(spec, "synth").Kind);
        Assert.Equal("live sum", FuseCapabilities.Of(spec, "mixer").Kind);
        Assert.Equal("live twin", FuseCapabilities.Of(spec, "reverb").Kind);
    }

    [Fact]
    public void A_chain_of_sixteen_twins_runs_far_under_real_time()
    {
        // W46: ten seconds of stereo through sixteen twins at 48 kHz in buffers of 480; a guard against a twin that became very slow, not a benchmark of the machine
        Dictionary<string, string> none = [];
        string T(string name) => none.GetValueOrDefault(name, string.Empty);
        StreamTiming timing = new(1, 96000, 48000, 48000);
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
