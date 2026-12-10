using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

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
    public void Every_template_is_in_every_capability_list()
    {
        // four lists name the block types (plan/findings.md, 2026-12-09): the native table, the browser's live classes, the generated matrix of
        // tools/pulse-matrix.mjs and capabilities.md (the test above); a new template must reach all of them
        string root = StudioSession.FindAmpleRoot();
        SpecData spec = SpecRoot.At(root).LoadSpecData();
        string[] types = [.. spec.Templates.Keys.Order(StringComparer.Ordinal)];
        // the native table is a public file too: a template that the release rules keep private is not named there (its type gets the default)
        Assert.Equal(string.Empty, string.Join(" ", types.Where(t => !PlaybackCapabilities.Types.Contains(t)
            && ShippedFiles.IsShipped(SpecRoot.At(root), "spec/templates/" + t + ".json"))));

        string web = Path.Combine(root, "web", "lib", "live-class.mjs");
        if (File.Exists(web))
        {
            // the browser's table is a public file: it names the shipped templates, no more and no less (a private block is
            // marked in release-paths.txt and stays out; web/lib/test/live-class.test.mjs holds the same rule)
            SpecRoot at = SpecRoot.At(root);
            string[] shipped = [.. types.Where(t => ShippedFiles.IsShipped(at, "spec/templates/" + t + ".json"))];
            HashSet<string> ids = LiveClassIds(File.ReadAllText(web));
            Assert.Equal(string.Empty, string.Join(" ", shipped.Where(t => !ids.Contains(t))));
            Assert.Equal(string.Empty, string.Join(" ", ids.Where(t => !shipped.Contains(t)).Order(StringComparer.Ordinal)));
        }

        // a planning file that is not in every copy of the sources
        string matrix = Path.Combine(root, "plan", "pulse", "compatibility-matrix.md");
        if (File.Exists(matrix))
        {
            string text = File.ReadAllText(matrix);
            Assert.Equal(string.Empty, string.Join(" ", types.Where(t => !text.Contains("\n### " + t + " (", StringComparison.Ordinal))));
        }
    }

    // the ids of web/lib/live-class.mjs: the live array, the third argument of every add(class, reason, 'ids') and every T['id'] = ...
    private static HashSet<string> LiveClassIds(string text)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        Match live = Regex.Match(text, @"const live = \[([^\]]*)\]");
        foreach (Match id in Regex.Matches(live.Groups[1].Value, "'([a-z0-9-]+)'")) ids.Add(id.Groups[1].Value);
        foreach (Match add in Regex.Matches(text, @"add\('[a-z]+', '(?:[^'\\]|\\.)*', '([^']*)'\)"))
        {
            foreach (string id in add.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)) ids.Add(id);
        }

        foreach (Match one in Regex.Matches(text, @"T\['([a-z0-9-]+)'\] =")) ids.Add(one.Groups[1].Value);
        return ids;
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
