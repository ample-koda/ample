using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>Silence in a block preview (J1.1): the windows and the heard parts are the web's (<c>web/lib/listen-segments.mjs</c>, compared by node).</summary>
public sealed class ListenSegmentsTests
{
    private const int Rate = 1000;

    // 10 s: sound from 1.0 to 2.0 s and from 6.0 to 6.5 s, silence elsewhere
    private static float[][] Take()
    {
        float[] x = new float[10 * Rate];
        for (int i = 1000; i < 2000; i++) x[i] = 0.5f;
        for (int i = 6000; i < 6500; i++) x[i] = 0.5f;
        return [x];
    }

    [Theory]
    [InlineData(ListenSilence.Original, "0-10")]
    [InlineData(ListenSilence.Edges, "0.85-6.65")]
    [InlineData(ListenSilence.Gaps, "0.85-2.15 5.85-6.65")]
    public void The_heard_parts_follow_the_mode(ListenSilence mode, string expected)
    {
        var cut = ListenSegments.Play(ListenSegments.SilentWindows(Take(), Rate), (0, 10), mode, barSeconds: 2);
        Assert.Equal(expected, string.Join(" ", cut.Segments.Select(s => FormattableString.Invariant($"{s.From:0.##}-{s.To:0.##}"))));
        using Stream joined = ListenSegments.Joined(Take(), Rate, cut.Segments);
        using NAudio.Wave.WaveFileReader r = new(joined);
        Assert.Equal((int)Math.Round(cut.Segments.Sum(s => s.To - s.From) * Rate), r.Length / r.WaveFormat.BlockAlign);
    }

    [Fact]
    public void A_part_that_starts_halfway_a_frame_starts_at_the_next_one()
    {
        using Stream joined = ListenSegments.Joined([[0, 1, 2, 3, 4, 5, 6]], 10, [(0.25, 0.45)]);
        using NAudio.Wave.WaveFileReader r = new(joined);
        Assert.Equal([3f], r.ReadNextSampleFrame());
        Assert.Equal([4f], r.ReadNextSampleFrame());
        Assert.Null(r.ReadNextSampleFrame());
    }

    [Fact]
    public void A_silent_take_keeps_its_length()
    {
        var cut = ListenSegments.Play(ListenSegments.SilentWindows([new float[3000]], Rate), (0, 3), ListenSilence.Gaps);
        Assert.True(cut.Silent);
        Assert.Equal([(0d, 3d)], cut.Segments);
    }

    [RepoFileFact("web/lib/listen-segments.mjs")]   // a packaged Studio has no web folder (#2523: Skipped there, not passed)
    public void The_parts_are_the_ones_the_web_hears()
    {
        string web = Path.Combine(StudioSession.FindAmpleRoot(), "web", "lib", "listen-segments.mjs");
        string script = $"import {{ silentWindows, playSegments }} from {System.Text.Json.JsonSerializer.Serialize(new Uri(web).AbsoluteUri)};\n"
            + "const x = new Float32Array(10000); for (let i = 1000; i < 2000; i++) x[i] = 0.5; for (let i = 6000; i < 6500; i++) x[i] = 0.5;\n"
            + "const w = silentWindows([x], 1000); const out = [];\n"
            + "for (const mode of ['original', 'edges', 'gaps']) out.push(playSegments(w, { start: 0, end: 10 }, { mode, barSec: 2 }).segments.map((s) => [s.from, s.to]));\n"
            + "console.log(JSON.stringify(out));";
        string file = Path.Combine(Path.GetTempPath(), "listen-seg-" + Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, script);
        try
        {
            double[][][] theirs = System.Text.Json.JsonSerializer.Deserialize<double[][][]>(NodeRun.Output(file))!;
            ListenSilence[] modes = [ListenSilence.Original, ListenSilence.Edges, ListenSilence.Gaps];
            for (int m = 0; m < modes.Length; m++)
            {
                var mine = ListenSegments.Play(ListenSegments.SilentWindows(Take(), Rate), (0, 10), modes[m], barSeconds: 2).Segments;
                Assert.Equal(theirs[m].Length, mine.Count);
                for (int i = 0; i < mine.Count; i++)
                {
                    Assert.Equal(theirs[m][i][0], mine[i].From, 9);
                    Assert.Equal(theirs[m][i][1], mine[i].To, 9);
                }
            }
        }
        finally
        {
            File.Delete(file);
        }
    }
}
