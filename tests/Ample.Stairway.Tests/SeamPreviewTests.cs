using System.Diagnostics;
using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>Listening to the joins of a loop (J3.1): the joins are found as the web finds them, a slice is the join alone or with 1.5 s around, and the source of a region is found.</summary>
public sealed class SeamPreviewTests
{
    private const int Rate = 1000;

    private static float[][] Region(params (int From, int To)[] loud)
    {
        float[] x = new float[5000];
        foreach ((int from, int to) in loud) for (int i = from; i < to; i++) x[i] = 0.5f;
        return [x];
    }

    [Fact]
    public void The_joins_are_found_as_the_web_finds_them()
    {
        float[][] r = Region((100, 300), (350, 400), (1000, 1005), (2000, 2600));   // a gap of 50 ms is bridged, 5 ms is dropped
        IReadOnlyList<(int From, int To)> mine = SeamPreview.Find(r, Rate);
        Assert.Equal([(100, 400), (2000, 2600)], mine);
        string web = Path.Combine(StudioSession.FindAmpleRoot(), "web", "lib", "seam-windows.mjs");
        if (!File.Exists(web)) return;
        string script = $"import {{ seamWindows }} from {System.Text.Json.JsonSerializer.Serialize(new Uri(web).AbsoluteUri)};\n"
            + "const x = new Float32Array(5000); for (const [a, b] of [[100,300],[350,400],[1000,1005],[2000,2600]]) for (let i = a; i < b; i++) x[i] = 0.5;\n"
            + "console.log(JSON.stringify(seamWindows([x], 1000).map((w) => [w.from, w.to])));";
        string file = Path.Combine(Path.GetTempPath(), "seam-parity-" + Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, script);
        try
        {
            ProcessStartInfo start = new("node") { RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add(file);
            using Process node = Process.Start(start)!;
            int[][] theirs = System.Text.Json.JsonSerializer.Deserialize<int[][]>(node.StandardOutput.ReadToEnd())!;
            node.WaitForExit(30000);
            Assert.Equal(theirs.Select(w => (w[0], w[1])), mine);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_slice_is_the_join_alone_or_with_the_sound_around_it_held_to_the_ends()
    {
        float[][] own = Region((100, 400), (3000, 3100));
        float[][] body = [new float[5000]];
        SeamPreview seams = new(own, SeamPreview.Sum(body, own), Rate);
        Assert.Equal((100, 400), (seams.Slice(0, false).From, seams.Slice(0, false).To));
        Assert.Equal((0, 1900), (seams.Slice(0, true).From, seams.Slice(0, true).To));   // 1.5 s before is held at the start
        Assert.Equal((1500, 4600), (seams.Slice(1, true).From, seams.Slice(1, true).To));
        Assert.Equal((3000, 3100), (seams.Slice(9, false).From, seams.Slice(9, false).To));   // past the last join: the last
        using NAudio.Wave.WaveStream wav = seams.Open(1, false);
        Assert.Equal(100, wav.Length / wav.WaveFormat.BlockAlign);
        Assert.False(new SeamPreview(own, null, Rate).HasAround);
    }

    [Fact]
    public void The_sum_pads_the_shorter_set_and_keeps_the_most_channels()
    {
        float[][] s = SeamPreview.Sum([[1f, 1f, 1f]], [[0.5f], [0.25f, 0.25f]]);
        Assert.Equal(2, s.Length);
        Assert.Equal([1.5f, 1f, 1f], s[0]);
        Assert.Equal([1.25f, 1.25f, 1f], s[1]);
    }

    [Fact]
    public void The_source_of_a_region_is_found_down_its_chain_and_a_loop_gives_none()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument song = Parser.Parse(
            string.Join(Environment.NewLine, "composition \"t\" { ample 1 tempo 92 }", "drums beats at 1 for 4 {", "}", "rewind pullup {", "  from beats.audio -> audio", "}",
                "delay echo {", "  from pullup.region -> region_in", "}", "reverb room {", "  from echo.region -> region_in", "}", string.Empty),
            spec);   // the chain of spec-tests/parity/rewind-region-chain.spec.ts
        Assert.Equal("pullup", SeamPreview.RegionSource(song, "room"));
        Assert.Equal("pullup", SeamPreview.RegionSource(song, "pullup"));
        Assert.Null(SeamPreview.RegionSource(song, "nope"));
    }
}
