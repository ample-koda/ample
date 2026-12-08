using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The segment shapes of auto(...) (plan ID13): what they read, the values they give and the checksums the browser twin must reproduce.</summary>
public sealed class AutomationShapesTests
{
    private const int Rate = 44100;
    private const int SamplesPerBar = 8820;

    /// <summary>The texts with the FNV-1a checksum of their curve over 6 bars; the browser twin pins the same table (web/lib/test/automation-shapes.test.mjs).</summary>
    public static readonly (string Text, int Scale, uint Checksum)[] Vectors =
    [
        ("auto(1:0 hold, 3:100)", 1, 637755493u),
        ("auto(1:0 exp 40, 3:100)", 1, 471423907u),
        ("auto(1:0 exp -60, 3:100)", 1, 2727742582u),
        ("auto(1:0 s, 3:100)", 1, 4054920583u),
        ("auto(1:0 s 50, 3:100)", 1, 2781164500u),
        ("auto(1:0 s -50, 3:100)", 1, 4035091917u),
        ("auto(1:0 sine 4, 3:100)", 1, 4010903498u),
        ("auto(1:0 saw 3, 3:100)", 1, 2567207512u),
        ("auto(1:0 square 4, 3:100)", 1, 2188254181u),
        ("auto(1:0 pulse 4 25, 3:100)", 1, 2140012517u),
        ("auto(1:0 stairs 5, 3:100)", 1, 2641398549u),
        ("auto(1:100 exp, 2:20 s, 3:60 hold, 4:0 sine 2, 6:50)", 1, 2952662261u),
        ("auto(1:-6.5 dB exp 30, 3:0)", 100, 2793191213u),
        ("auto(1:0 linear, 3:100)", 1, 2537985901u),
    ];

    private static int[] Curve(string text, int scale = 1) =>
        Automation.CurveAt(Automation.ParseSamples(text, SamplesPerBar, Rate, scale), 1, SamplesPerBar, 6 * SamplesPerBar, v => v);

    private static uint Checksum(int[] curve)
    {
        uint hash = 2166136261;
        foreach (int v in curve) hash = unchecked((hash ^ (uint)v) * 16777619);
        return hash;
    }

    [Fact]
    public void The_vectors_are_the_ones_the_browser_twin_pins()
    {
        string[] wrong = [.. Vectors.Where(v => Checksum(Curve(v.Text, v.Scale)) != v.Checksum).Select(v => $"[\"{v.Text}\", {v.Scale}, {Checksum(Curve(v.Text, v.Scale))}]")];
        Assert.True(wrong.Length == 0, string.Join(" | ", wrong));
    }

    [Fact]
    public void A_straight_line_written_out_is_the_straight_line_of_a_text_without_a_word()
    {
        Assert.Equal(Curve("auto(1:0, 3:100)"), Curve("auto(1:0 linear, 3:100)"));
    }

    [Fact]
    public void A_segment_starts_at_its_point_and_ends_at_the_next_one_whatever_the_shape()
    {
        foreach (string shape in new[] { "hold", "exp 40", "exp -60", "s", "s 70", "sine 3", "saw 3", "square 2", "pulse 3 40", "stairs 4" })
        {
            int[] curve = Curve($"auto(1:10 {shape}, 3:90)");
            Assert.Equal(10, curve[0]);
            Assert.Equal(90, curve[2 * SamplesPerBar]);
            Assert.Equal(90, curve[^1]);
        }
    }

    [Fact]
    public void Hold_keeps_the_value_to_the_sample_before_the_next_point()
    {
        int[] curve = Curve("auto(1:0 hold, 3:100)");
        Assert.Equal(0, curve[(2 * SamplesPerBar) - 2]);
        Assert.Equal(0, curve[SamplesPerBar]);
        Assert.Equal(100, curve[2 * SamplesPerBar]);
    }

    [Fact]
    public void Tension_bends_the_way_it_says_and_zero_is_straight()
    {
        int half = SamplesPerBar;   // the middle of a segment from bar 1 to bar 3
        int straight = Curve("auto(1:0, 3:1000)")[half];
        Assert.True(Curve("auto(1:0 exp 60, 3:1000)")[half] < straight, "a positive tension starts slowly");
        Assert.True(Curve("auto(1:0 exp -60, 3:1000)")[half] > straight, "a negative tension starts quickly");
        Assert.InRange(Math.Abs(Curve("auto(1:0 exp 0, 3:1000)")[half] - straight), 0, 2);
        int[] s = Curve("auto(1:0 s, 3:1000)");
        Assert.True(s[half / 2] < 250 && s[half + (half / 2)] > 750, "an S-curve is slow at both ends");
        Assert.InRange(s[half], 495, 505);
    }

    [Fact]
    public void A_curve_with_a_shape_never_leaves_the_range_of_its_two_values()
    {
        foreach (string shape in new[] { "exp 100", "exp -100", "s 100", "s -100", "sine 5", "saw 5", "square 5", "pulse 5 99", "stairs 9" })
        {
            int[] curve = Curve($"auto(1:-20 {shape}, 3:60)");
            Assert.True(curve.Min() >= -20 && curve.Max() <= 60, shape);
        }
    }

    [Fact]
    public void Repeating_shapes_repeat_the_number_of_times_they_say()
    {
        int[] saw = Curve("auto(1:0 saw 3, 3:100)");
        int jumps = 0;
        for (int i = 1; i < 2 * SamplesPerBar; i++) if (saw[i] < saw[i - 1] - 50) jumps++;
        Assert.Equal(2, jumps);   // three ramps, a jump back between them
        int[] square = Curve("auto(1:0 square 4, 3:100)");
        int highs = 0;
        for (int i = 1; i < 2 * SamplesPerBar; i++) if (square[i] == 100 && square[i - 1] == 0) highs++;
        Assert.Equal(4, highs);
        int[] stairs = Curve("auto(1:0 stairs 5, 3:100)");
        Assert.Equal([0, 25, 50, 75, 100], stairs.Take(2 * SamplesPerBar).Distinct().ToArray());
    }

    [Theory]
    [InlineData("auto(1:0 wobble, 3:100)")]
    [InlineData("auto(1:0 exp 500, 3:100)")]
    [InlineData("auto(1:0 sine 0, 3:100)")]
    [InlineData("auto(1:0 pulse 2 100, 3:100)")]
    [InlineData("auto(1:0 stairs 1, 3:100)")]
    [InlineData("auto(1:0 hold 3, 3:100)")]
    [InlineData("auto(1:0 exp 1 2, 3:100)")]
    public void A_shape_that_is_not_one_is_refused(string text)
    {
        Ample.Core.Abstractions.AmpleException ex = Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Automation.ParseSamples(text, SamplesPerBar, Rate));
        Assert.Equal("AMP5371", ex.DiagnosticCode);
    }

    [Fact]
    public void The_whole_bar_reader_takes_the_points_and_the_text_says_it_has_shapes()
    {
        Assert.Equal([(1, 0), (3, 100)], Automation.Parse("auto(1:0 exp 40, 3:100)"));
        Assert.True(Automation.HasShapes("auto(1:0 exp 40, 3:100)"));
        Assert.False(Automation.HasShapes("auto(1:0 linear, 3:100)"));
        Assert.False(Automation.HasShapes("auto(1:0, 3:100)"));
        Assert.False(Automation.HasShapes("lfo(4, 0, 1)"));
    }
}

/// <summary>The editor side of the segment shapes: completion after the value of a point and the hover of a shape word.</summary>
public sealed class AutomationShapeEditorTests
{
    private const string Song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n\nvolume v at 1 for 4 {\n  gain auto(1:-12 ex, 3:0)\n}\n";

    [Fact]
    public void After_the_value_of_a_point_the_shape_words_are_offered_and_filtered_by_what_is_typed()
    {
        Ample.Language.AmpleDocument doc = Ample.Language.Parser.Parse(Song, EngineRig.Spec);
        string[] lines = Song.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("gain", StringComparison.Ordinal)) + 1;
        int col = lines[line - 1].IndexOf("ex", StringComparison.Ordinal) + 3;
        string[] labels = [.. Ample.Language.Queries.CompletionAt(doc, EngineRig.Spec, line, col).Select(c => c.Label)];
        Assert.Equal(["exp"], labels);
        Assert.Contains("hold", Ample.Language.AutomationShapeHelp.Completions("  gain auto(1:-12 ")!.Select(w => w.Word));
        Assert.Null(Ample.Language.AutomationShapeHelp.Completions("  gain auto(1:"));
        Assert.Null(Ample.Language.AutomationShapeHelp.Completions("  cutoff 800 "));
    }

    [Fact]
    public void A_shape_word_inside_auto_has_a_hover_and_the_same_word_elsewhere_has_none()
    {
        Assert.Contains("Exponential", Ample.Language.AutomationShapeHelp.Hover("  gain auto(1:-12 exp 40, 3:0)", "exp")!, StringComparison.Ordinal);
        Assert.Null(Ample.Language.AutomationShapeHelp.Hover("  gain exp", "exp"));
        Assert.Equal(["linear", "hold", "exp", "s", "sine", "square", "saw", "pulse", "stairs"], Ample.Language.AutomationShapeHelp.Words.Select(w => w.Word));
    }
}
