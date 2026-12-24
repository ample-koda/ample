using System.Text;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The one reader of the volume, expression and pan of a clip (issues 3136 and 3152): the build and what plays live read it frame by frame.</summary>
public sealed class ClipLevelCurveTests
{
    private const int Bar = 16000, Rate = 8000;

    private static byte[] Notes(string controls) => Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":[" + controls + "]}");

    private static string Entry(int cc, string value, string unit, string mark = "") => $"{{\"cc\":{cc},\"value\":\"{value}\",\"unit\":\"{unit}\"{mark}}}";

    private static ClipLevelCurve Read(string controls) => ClipLevelCurve.Read(Notes(controls), Bar, Rate)!;

    [Theory]
    [InlineData("auto(1:0, 2:-12.5, 4:-3)")]
    [InlineData("auto(1.5:-3 exp 40, 3:-20 hold, 4:0)")]
    [InlineData("lfo(2, -12, 0)")]
    [InlineData("env(1, 1, 1, 1, -30, -2)")]
    [InlineData("-3.5")]
    public void A_frame_has_the_number_of_the_curve_reader_in_any_order_of_reading(string value)
    {
        const int length = 5 * Bar;
        int[] expected = Automation.Is(value)
            ? Automation.CurveFrom(Automation.ParseSamples(value, Bar, Rate, 100), 0, length, v => Math.Clamp(v, -9600, 0))
            : [.. Enumerable.Repeat(-350, length)];
        ClipLevelCurve forward = Read(Entry(7, value, "db")), jumping = forward.Again();
        for (int i = 0; i < length; i++) Assert.Equal(expected[i], forward.LevelAt(i));
        for (int k = 0; k < 20000; k++)
        {
            int at = (int)(k * 7919L % length);
            Assert.Equal(expected[at], jumping.LevelAt(at));
        }
    }

    [Fact]
    public void Volume_and_expression_add_up_and_a_step_is_the_gain_and_the_pan()
    {
        // -4 and -2 dB are -6 dB: the factor 0.5012; pan -100 leaves the right side silent
        ClipLevelCurve curve = Read(Entry(7, "-4", "db") + "," + Entry(11, "-2", "db") + "," + Entry(10, "-100", "pan"));
        Assert.Equal(-600, curve.LevelAt(123));
        Assert.Equal(-10000, curve.PanAt(123));
        int left = 10000, right = 0;
        curve.Step(0, ref left, ref right, false);
        Assert.InRange(left, 5005, 5018);
        Assert.Equal(0, right);
        float l = 0.5f, r = 0.5f;
        curve.Step(0, ref l, ref r, true);
        Assert.InRange(l, 0.2503f, 0.2509f);
        Assert.Equal(0f, r);
    }

    [Fact]
    public void Random_and_walk_move_a_level_only_with_the_mark_of_the_clip()
    {
        const string random = "random(0.25, -12, -6, seed=3)";
        Assert.Equal(0, Read(Entry(7, random, "db")).LevelAt(5000));   // ample 3: as it was
        ClipLevelCurve curve = Read(Entry(7, random, "db", ",\"drawn\":true"));
        IReadOnlyList<(long Sample, int Value)> points = RandomCurves.Points(random, Bar, Rate);   // what a gm follows
        foreach ((long sample, int value) in points.Take(40)) Assert.Equal(value * 100, curve.LevelAt(sample));
        Assert.True(points.Take(40).Select(p => p.Value).Distinct().Count() > 2);
    }

    [Theory]
    [InlineData("random(0.3, -30, 0, seed=5)")]
    [InlineData("walk(0.7s, -30, 0, 6, seed=5)")]
    public void A_take_that_starts_later_has_the_samples_of_the_whole_one(string curve)
    {
        byte[] notes = Notes(Entry(7, curve, "db", ",\"drawn\":true") + "," + Entry(10, "auto(1:-100, 9:100)", "pan"));
        short[] Side(int firstBar, int bars, bool right)
        {
            Ample.Language.BlockNode block = new() { Type = "synth", Name = "lead" };
            RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, Bar, firstBar, bars, Enumerable.Range(firstBar, bars).ToHashSet(),
                new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["notes"] = notes }, 0, null!);
            byte[] sound = Wav.Encode([.. Enumerable.Repeat((short)20000, bars * Bar)], Rate, CancellationToken.None);
            StereoBuffer made = ChannelAudio.Decode(ClipControls.Apply([new RenderOutput("audio", sound)], request, CancellationToken.None)[0].Data).Buffer;
            return right ? made.Right : made.Left;
        }

        foreach (bool right in new[] { false, true })
        {
            short[] whole = Side(1, 8, right);
            Assert.True(whole.Distinct().Count() > 20);
            Assert.Equal(whole[(3 * Bar)..(5 * Bar)], Side(4, 2, right));
        }
    }

    [Fact]
    public void The_key_changes_with_every_level_and_the_place_counts_only_for_a_level_that_moves()
    {
        string[] keys =
        [
            Read(Entry(7, "-6", "db")).Key, Read(Entry(7, "-5", "db")).Key, Read(Entry(10, "-6", "pan")).Key, Read(Entry(7, "auto(1:-6, 2:0)", "db")).Key,
            Read(Entry(7, "random(1, -6, 0, seed=1)", "db")).Key, Read(Entry(7, "random(1, -6, 0, seed=1)", "db", ",\"drawn\":true")).Key,
            ClipLevelCurve.Read(Notes(Entry(7, "-6", "db")), Bar + 1, Rate)!.Key, ClipLevelCurve.Read(Notes(Entry(7, "-6", "db")), Bar, Rate + 1)!.Key,
        ];
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(Read(Entry(7, "-6", "db")).Key, Read(Entry(7, "-6", "db") + "," + Entry(74, "20", "raw")).Key);   // no level
        Assert.False(Read(Entry(7, "-6", "db")).Moves);
        Assert.True(Read(Entry(7, "auto(1:-6, 2:0)", "db")).Moves);
        Assert.True(Read(Entry(10, "lfo(2, -50, 50)", "pan")).Moves);
    }

    [Fact]
    public void Notes_without_levels_and_bytes_that_are_no_notes_have_none()
    {
        Assert.Null(ClipLevelCurve.Read(null, Bar, Rate));
        Assert.Null(ClipLevelCurve.Read([], Bar, Rate));
        Assert.Null(ClipLevelCurve.Read(Encoding.ASCII.GetBytes("MThd \"controls\""), Bar, Rate));
        Assert.Null(ClipLevelCurve.Read(Notes(string.Empty), Bar, Rate));
        Assert.Null(ClipLevelCurve.Read(Notes(Entry(74, "20", "raw")), Bar, Rate));
        Assert.Equal(["gm", "midi-render", "tracker"], EngineRig.Spec.Templates.Keys.Where(t => !ClipLevelCurve.AppliesTo(t)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Reading_a_frame_allocates_nothing()
    {
        ClipLevelCurve curve = Read(Entry(7, "auto(1:0, 2:-12, 4:-3)", "db") + "," + Entry(10, "lfo(2, -50, 50)", "pan"));
        int left = 1000, right = 1000;
        curve.Step(0, ref left, ref right, true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50000; i++) curve.Step(i, ref left, ref right, true);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
