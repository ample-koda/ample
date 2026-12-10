using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The controllers of a clip as lanes: the shared corpus that web/lib/test/cc-lanes.test.mjs reads too (spec-tests/cc-lanes/cases.json).</summary>
public sealed class CcLanesTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "cc-lanes", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/cc-lanes/cases.json not found");
    }

    [Fact]
    public void Every_controller_of_the_corpus_has_the_same_value_at_every_frame_as_the_web_twin()
    {
        using JsonDocument doc = Read();
        JsonElement root = doc.RootElement;
        int rate = root.GetProperty("rate").GetInt32(), samplesPerBar = root.GetProperty("samplesPerBar").GetInt32(), length = root.GetProperty("length").GetInt32();
        int firstBar = root.GetProperty("firstBar").GetInt32();
        int[] at = [.. root.GetProperty("at").EnumerateArray().Select(e => e.GetInt32())];
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":" + c.GetProperty("controls").GetRawText() + "}");
            CcLanes? lanes = CcLanes.Read(notes, firstBar, samplesPerBar, rate, length);
            foreach (JsonProperty p in c.GetProperty("values").EnumerateObject())
            {
                int number = int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
                double[] expected = [.. p.Value.EnumerateArray().Select(e => e.GetDouble())];
                for (int i = 0; i < at.Length; i++)
                {
                    double actual = (lanes?.Value(number, at[i], -1) ?? -1) * 127;
                    Assert.True(Math.Abs(actual - expected[i]) < 1e-5, $"{id}: cc{number} at frame {at[i]}: {actual} against {expected[i]}");
                }
            }
        }
    }

    [Fact]
    public void A_smoothed_controller_lags_a_rising_one_by_a_one_pole_filter_like_the_web_twin()
    {
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":[{\"cc\":1,\"value\":\"auto(1:0, 2:127)\",\"unit\":\"raw\"}]}");
        CcLanes lanes = CcLanes.Read(notes, 1, 16000, 8000, 32000)!;
        Assert.Equal(63, lanes.Value(1, 8000, -1) * 127, 6);
        Assert.Equal(63, lanes.Smoothed(1, 8000, -1, 0, 8000) * 127, 6);
        Assert.Equal(50.248811642951445, lanes.Smoothed(1, 8000, -1, 200, 8000) * 127, 6);
        Assert.Equal(62.5431734308426, lanes.Smoothed(1, 8000, -1, 5, 8000) * 127, 6);
        Assert.Equal(0.25, lanes.Smoothed(2, 8000, 0.25, 200, 8000), 9);
    }

    [Fact]
    public void A_lane_keeps_its_events_not_a_value_per_frame()
    {
        // eight controllers on a take of 5 minutes at 44.1 kHz: one value per frame would be 8 x 13,230,000 bytes (106 MB)
        string controls = string.Join(",", Enumerable.Range(1, 8).Select(n => $"{{\"cc\":{n},\"value\":\"{n * 10}\",\"unit\":\"raw\"}}"));
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":[" + controls + "]}");
        long before = GC.GetAllocatedBytesForCurrentThread();
        CcLanes lanes = CcLanes.Read(notes, 1, 88200, 44100, 300 * 44100)!;
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(used < 1_000_000, $"{used} bytes for eight controllers");
        Assert.Equal(30, lanes.Value(3, 300 * 44100 - 1, -1) * 127, 9);
    }

    [Fact]
    public void A_lane_reads_the_same_value_in_any_order()
    {
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":[{\"cc\":7,\"value\":\"auto(1:0, 2:127, 3:5)\",\"unit\":\"raw\"}]}");
        CcLanes forward = CcLanes.Read(notes, 1, 16000, 8000, 48000)!, backward = CcLanes.Read(notes, 1, 16000, 8000, 48000)!;
        double[] a = [.. Enumerable.Range(0, 48010).Select(i => forward.Value(7, i, -1))];
        double[] b = new double[48010];
        for (int i = 48009; i >= 0; i--) b[i] = backward.Value(7, i, -1);
        Assert.Equal(a, b);
        System.Random random = new(5);
        for (int k = 0; k < 2000; k++)
        {
            int i = random.Next(-10, 48010);
            Assert.Equal(a[Math.Max(0, i)], backward.Value(7, i, -1));
        }
    }

    [Fact]
    public void A_controller_bound_to_a_control_follows_its_points_like_the_web_twin()
    {
        Dictionary<string, IReadOnlyList<(long Sample, int Value)>> points = new() { ["ctl:sweep"] = [(0, 0), (16000, 100)] };
        using IDisposable bound = ControlBinding.Use(points);
        IReadOnlyList<(int Sample, int Value)> events = ClipControls.Events("ctl:sweep", "raw", 1, 16000, 8000, 32000);
        Assert.Equal(0, events[0].Value);
        int at8000 = events.Last(e => e.Sample <= 8000).Value, at20000 = events.Last(e => e.Sample <= 20000).Value;
        Assert.InRange(at8000, 49, 50);
        Assert.Equal(100, at20000);
    }
}
